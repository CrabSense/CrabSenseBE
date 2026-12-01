using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

// 2026-12-01 13:26 (+07): quản trị viên trại chọn controller khung ray từ danh sách; chọn là duyệt.
public class RailBoardPickTests
{
    [Fact]
    public async Task List_has_only_free_rail_boards_of_own_areas_that_came_through_a_kiosk()
    {
        var site = await Site.CreateAsync();
        var free = site.Board("RailCam-Free");
        var taken = site.Board("RailCam-Taken", "Approved");
        site.Board("RailCam-Rejected", "Rejected");
        site.Board("RailCam-Revoked", "Revoked");
        site.Board("ESP32-RAS-01");
        site.Board("RailCam-Foreign", areaId: site.ForeignAreaId, kioskId: site.ForeignKioskId);
        site.Db.Add(new Device { DeviceCode = "RailCam-NoKiosk", FarmingAreaId = site.AreaId });
        await site.Db.SaveChangesAsync();
        await site.Desk(site.OwnerId).RegisterAsync(site.AreaId, taken.Id, "RAY-1");
        (await site.Desk(site.OwnerId).LayoutsAsync()).Should().ContainSingle()
            .Which.ControllerCode.Should().Be("RailCam-Taken");

        var list = await site.Desk(site.OwnerId).BoardsAsync();

        list.Should().ContainSingle().Which.Should().Match<RailBoardView>(x =>
            x.DeviceId == free.Id && x.DeviceCode == "RailCam-Free" && x.KioskCode == "K-1" && x.FarmingAreaName == "Nha 1");
        await site.Desk(site.AdminId).Awaiting(d => d.BoardsAsync()).Should().ThrowAsync<AppException>();
        await site.Desk(site.ManagerId).Awaiting(d => d.BoardsAsync()).Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task Picking_a_pending_board_approves_it_pairs_its_kiosk_and_links_the_only_ai_service()
    {
        var site = await Site.CreateAsync();
        var board = site.Board("RailCam-A");
        var ai = new AiManagedService { Name = "AI", ModelName = "molt", Version = "1", IsEnabled = true };
        site.Db.AddRange(ai, new AiManagedService { Name = "Tắt", ModelName = "molt", Version = "1", IsEnabled = false });
        await site.Db.SaveChangesAsync();

        var railId = await site.Desk(site.OwnerId).RegisterAsync(site.AreaId, board.Id, "RAY-A");

        (await site.Db.Devices.SingleAsync(x => x.Id == board.Id)).EdgeState.Should().Be("Approved");
        (await site.Db.CameraRails.SingleAsync(x => x.Id == railId)).KioskId.Should().Be(site.KioskId);
        (await site.Db.AiCameraAssignments.SingleAsync()).Should().Match<AiCameraAssignment>(
            x => x.AiServiceId == ai.Id && x.DeviceId == board.Id);
    }

    [Fact]
    public async Task Two_enabled_ai_services_are_left_for_the_system_administrator_to_choose()
    {
        var site = await Site.CreateAsync();
        var board = site.Board("RailCam-B");
        site.Db.AddRange(
            new AiManagedService { Name = "Một", ModelName = "molt", Version = "1", IsEnabled = true },
            new AiManagedService { Name = "Hai", ModelName = "molt", Version = "1", IsEnabled = true });
        await site.Db.SaveChangesAsync();

        await site.Desk(site.OwnerId).RegisterAsync(site.AreaId, board.Id, "RAY-B");

        (await site.Db.AiCameraAssignments.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("Rejected")]
    [InlineData("Revoked")]
    public async Task A_refused_board_cannot_be_picked(string state)
    {
        var site = await Site.CreateAsync();
        var board = site.Board("RailCam-C", state);
        await site.Db.SaveChangesAsync();

        await site.Desk(site.OwnerId).Awaiting(d => d.RegisterAsync(site.AreaId, board.Id, "RAY-C"))
            .Should().ThrowAsync<AppException>();

        (await site.Db.CameraRails.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Only_the_farm_administrator_of_the_area_adds_a_rail_and_only_with_a_rail_board()
    {
        var site = await Site.CreateAsync();
        var board = site.Board("RailCam-D");
        var other = site.Board("ESP32-RAS-02");
        await site.Db.SaveChangesAsync();

        await site.Desk(site.AdminId).Awaiting(d => d.RegisterAsync(site.AreaId, board.Id, "RAY-D"))
            .Should().ThrowAsync<AppException>();
        await site.Desk(site.ManagerId).Awaiting(d => d.RegisterAsync(site.AreaId, board.Id, "RAY-D"))
            .Should().ThrowAsync<AppException>();
        await site.Desk(site.OwnerId).Awaiting(d => d.RegisterAsync(site.AreaId, other.Id, "RAY-D"))
            .Should().ThrowAsync<AppException>().WithMessage("Mã controller khung ray*");

        (await site.Db.CameraRails.CountAsync()).Should().Be(0);
        (await site.Db.Devices.SingleAsync(x => x.Id == board.Id)).EdgeState.Should().Be("Pending");
    }

    [Fact]
    public async Task A_board_already_on_a_rail_is_ready_as_soon_as_it_reports_through_the_kiosk()
    {
        var site = await Site.CreateAsync();
        var railId = await site.Desk(site.OwnerId).RegisterAsync(site.AreaId, null, "RAY-E", controllerCode: "RailCam-E");

        var reply = await site.Provisioning().RegisterControllerAsync(
            Site.Secret, new RegisterControllerRequest("RailCam-E", null, "1.0", null, "10.0.0.7"));

        reply.Data!.EdgeState.Should().Be("Approved");
        (await site.Db.CameraRails.SingleAsync(x => x.Id == railId)).KioskId.Should().Be(site.KioskId);
    }

    [Fact]
    public async Task A_board_without_a_rail_still_waits_to_be_picked()
    {
        var site = await Site.CreateAsync();

        var reply = await site.Provisioning().RegisterControllerAsync(
            Site.Secret, new RegisterControllerRequest("RailCam-F", null, "1.0", null, "10.0.0.8"));

        reply.Data!.EdgeState.Should().Be("Pending");
        (await site.Desk(site.OwnerId).BoardsAsync()).Should().ContainSingle(x => x.DeviceCode == "RailCam-F");
    }

    // 2026-12-01 13:57 (+07): khung chuyển khu thì controller nối được Kiosk khu mới mà không phải duyệt.
    [Fact]
    public async Task A_moved_rail_lets_its_board_join_the_kiosk_of_the_new_area()
    {
        var site = await Site.CreateAsync();
        var board = site.Board("RailCam-G");
        var second = new FarmingArea { Code = "AREA-3", Name = "Nha 3" };
        second.Administrators.Add(await site.Db.AppUsers.SingleAsync(x => x.Id == site.OwnerId));
        var kiosk = new FarmKiosk { Code = "K-3", FarmingAreaId = second.Id, Status = "Online" };
        var credential = new KioskCredential
        {
            KioskId = kiosk.Id,
            SecretHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("second-kiosk-secret")))
        };
        site.Db.AddRange(second, kiosk, credential);
        await site.Db.SaveChangesAsync();
        var railId = await site.Desk(site.OwnerId).RegisterAsync(site.AreaId, board.Id, "RAY-G");

        await site.Desk(site.OwnerId).SetAreaAsync(railId, second.Id);
        var reply = await site.Provisioning().RegisterControllerAsync(
            "second-kiosk-secret", new RegisterControllerRequest("RailCam-G", null, "1.0", null, "10.0.1.7"));

        reply.Data!.EdgeState.Should().Be("Approved");
        (await site.Db.Devices.SingleAsync(x => x.Id == board.Id)).KioskId.Should().Be(kiosk.Id);
        await site.Desk(site.OwnerId).UpdateRailAsync(railId, board.Id, "RAY-G2", kiosk.Id, null);
        (await site.Db.CameraRails.SingleAsync(x => x.Id == railId)).Code.Should().Be("RAY-G2");
    }

    private sealed class Site
    {
        public const string Secret = "kiosk-secret-for-test";
        public required AppDbContext Db { get; init; }
        public Guid AreaId { get; init; }
        public Guid ForeignAreaId { get; init; }
        public Guid KioskId { get; init; }
        public Guid ForeignKioskId { get; init; }
        public Guid AdminId { get; init; }
        public Guid OwnerId { get; init; }
        public Guid ManagerId { get; init; }

        public RailDesk Desk(Guid userId) => new(new UnitOfWork(Db), new FixedUser(userId));

        public KioskProvisioningService Provisioning() => new(new UnitOfWork(Db), Mock.Of<ICurrentUserService>());

        public Device Board(string code, string state = "Pending", Guid? areaId = null, Guid? kioskId = null)
        {
            var device = new Device
            {
                DeviceCode = code,
                DeviceType = "esp32",
                FarmingAreaId = areaId ?? AreaId,
                KioskId = kioskId ?? KioskId,
                EdgeState = state
            };
            Db.Add(device);
            return device;
        }

        public static async Task<Site> CreateAsync()
        {
            var db = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var area = new FarmingArea { Code = "AREA-1", Name = "Nha 1" };
            var foreign = new FarmingArea { Code = "AREA-2", Name = "Nha 2" };
            var kiosk = new FarmKiosk { Code = "K-1", FarmingAreaId = area.Id, Status = "Online" };
            var foreignKiosk = new FarmKiosk { Code = "K-2", FarmingAreaId = foreign.Id, Status = "Online" };
            var credential = new KioskCredential
            {
                KioskId = kiosk.Id,
                SecretHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Secret)))
            };
            var admin = Person(UserRole.SystemAdministrator, "qtht");
            var owner = Person(UserRole.FarmAdministrator, "qtvt");
            var manager = Person(UserRole.FarmManager, "qlt");
            area.Administrators.Add(owner);
            db.AddRange(area, foreign, kiosk, foreignKiosk, credential, admin, owner, manager);
            db.FarmManagerAssignments.Add(new FarmManagerAssignment
            {
                ManagerUserId = manager.Id,
                FarmingAreaId = area.Id,
                AssignedByUserId = owner.Id
            });
            await db.SaveChangesAsync();
            return new Site
            {
                Db = db, AreaId = area.Id, ForeignAreaId = foreign.Id, KioskId = kiosk.Id,
                ForeignKioskId = foreignKiosk.Id, AdminId = admin.Id, OwnerId = owner.Id, ManagerId = manager.Id
            };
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
    }

    private sealed class FixedUser(Guid userId) : ICurrentUserService
    {
        public Guid UserId => userId;
        public bool IsAuthenticated => true;
    }
}
