using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CrabSenseBE.UnitTests.Api;

// 2026-11-29 19:48 (+07): gọi qua HTTP thật của máy chủ thử để kiểm đường dẫn, quyền và dữ liệu trả về.
public sealed class RailApiTests
{
    private const string EdgeKey = "test-edge-key";

    [Fact]
    public async Task Rail_endpoints_check_roles_and_carry_the_request_id_and_picture()
    {
        var database = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(database).Options;
        var seed = await SeedAsync(options);

        await using var api = PermissionApiFactory.Create(services =>
        {
            services.AddScoped(_ => new AppDbContext(options));
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddScoped<RailDesk>();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["EdgeSync:ApiKey"] = EdgeKey })
                .Build());
        });

        Task<HttpResponseMessage> Get(string? role, Guid? user, string path)
            => api.SendAsync(role, user, HttpMethod.Get, path);

        var slotsPath = $"/api/rails/{seed.RailId}/slots";
        var manager = nameof(UserRole.FarmManager);
        var farmAdmin = nameof(UserRole.FarmAdministrator);
        var staff = nameof(UserRole.FarmStaff);

        Assert.Equal(HttpStatusCode.OK, (await Get(manager, seed.ManagerId, "/api/rails")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(farmAdmin, seed.FarmAdminId, "/api/rails")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get(farmAdmin, seed.FarmAdminId, "/api/rails/layouts")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get(farmAdmin, seed.FarmAdminId, slotsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(staff, seed.StaffId, "/api/rails/layouts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(staff, seed.StaffId, slotsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(null, null, slotsPath)).StatusCode);

        var slots = await DataAsync(await Get(manager, seed.ManagerId, slotsPath));
        Assert.Equal("H-01", slots[0].GetProperty("boxCode").GetString());

        var accepted = await api.SendAsync(manager, seed.ManagerId, HttpMethod.Post,
            $"/api/rails/{seed.RailId}/capture-requests", JsonContent.Create(new { boxId = seed.BoxId }));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var requestId = (await DataAsync(accepted)).GetGuid();
        Assert.NotEqual(Guid.Empty, requestId);

        await using (var db = new AppDbContext(options))
            await new RailDesk(new UnitOfWork(db), new FixedUser(seed.AdminId)).StartNextAsync(seed.RailId);

        api.Client.DefaultRequestHeaders.Add("X-Edge-Key", EdgeKey);
        foreach (var body in new object[]
        {
            new { deviceCode = seed.DeviceCode, @event = "stopped", boxId = seed.BoxId },
            new { deviceCode = seed.DeviceCode, @event = "image", boxId = seed.BoxId, mediaAssetId = seed.MediaId }
        })
        {
            var reported = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/report", JsonContent.Create(body));
            Assert.Equal(HttpStatusCode.OK, reported.StatusCode);
        }

        var view = await DataAsync(await Get(manager, seed.ManagerId,
            $"/api/rails/{seed.RailId}/capture-requests/{requestId}"));
        Assert.Equal("done", view.GetProperty("status").GetString());
        Assert.Equal(seed.MediaId, view.GetProperty("mediaAssetId").GetGuid());
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("data").Clone();
    }

    private static async Task<Seed> SeedAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        var area = new FarmingArea { Code = "AREA-H", Name = "H" };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-H", Name = "H" };
        var box = new Box { FarmingRowId = row.Id, Code = "H-01" };
        var device = new Device { DeviceCode = "RailCam-H", FarmingAreaId = area.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht-h");
        var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt-h");
        area.Administrators.Add(farmAdmin);
        var manager = Person(UserRole.FarmManager, "qlt-h");
        var staff = Person(UserRole.FarmStaff, "nv-h");
        var media = new MediaAsset { Category = "image", BoxId = box.Id, FileName = "rail.jpg", StorageKey = "rail.jpg" };
        db.AddRange(area, row, box, device, admin, farmAdmin, manager, staff, media);
        db.FarmManagerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });
        await db.SaveChangesAsync();

        RailDesk Desk(Guid userId) => new(new UnitOfWork(db), new FixedUser(userId));
        var railId = await Desk(admin.Id).RegisterAsync(area.Id, device.Id, "RAY-H", null, null);
        await Desk(admin.Id).SetLimitsAsync(railId, 800, 600);
        await Desk(farmAdmin.Id).AssignSlotAsync(railId, box.Id, 0, 0);
        await Desk(admin.Id).ConfirmStopAsync(railId, box.Id, 100, 100);
        await Desk(admin.Id).HomeAsync(railId);
        await Desk(admin.Id).ResumeAsync(railId);
        return new Seed(admin.Id, farmAdmin.Id, manager.Id, staff.Id, railId, box.Id, media.Id, device.DeviceCode);
    }

    private static AppUser Person(UserRole role, string name) => new()
    {
        Username = name,
        Email = name + "@trang.local",
        PasswordHash = "x",
        FullName = name,
        Role = role,
        IsActive = true
    };

    private sealed record Seed(
        Guid AdminId, Guid FarmAdminId, Guid ManagerId, Guid StaffId,
        Guid RailId, Guid BoxId, Guid MediaId, string DeviceCode);

    private sealed class FixedUser(Guid userId) : CrabSenseBE.Application.Interfaces.ICurrentUserService
    {
        public Guid UserId => userId;
        public bool IsAuthenticated => true;
    }
}
