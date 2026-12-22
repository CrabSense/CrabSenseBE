using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace CrabSenseBE.UnitTests.Api;

// 2026-11-29 19:48 (+07): gọi qua HTTP thật của máy chủ thử để kiểm đường dẫn, quyền và dữ liệu trả về.
public sealed class RailApiTests
{
    private const string EdgeKey = "test-edge-key";

    [Fact]
    public async Task Rail_jobs_accept_only_the_kiosk_bound_to_the_controller()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var seed = await SeedAsync(options);
        var owningKiosk = Guid.NewGuid();
        var otherKiosk = Guid.NewGuid();
        await using (var db = new AppDbContext(options))
        {
            var device = await db.Devices.SingleAsync(x => x.DeviceCode == seed.DeviceCode);
            var rail = await db.CameraRails.SingleAsync(x => x.Id == seed.RailId);
            device.KioskId = owningKiosk;
            device.EdgeState = "Approved";
            device.Status = DeviceStatus.Online;
            rail.KioskId = owningKiosk;
            await db.SaveChangesAsync();
        }

        var sessions = new Mock<IKioskProvisioningService>();
        sessions.Setup(x => x.GetSessionAsync("owning-secret", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResponse<KioskSessionDto>.Ok(new(owningKiosk, "KIOSK-A", "AREA-H", "Online")));
        sessions.Setup(x => x.GetSessionAsync("other-secret", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResponse<KioskSessionDto>.Ok(new(otherKiosk, "KIOSK-B", "AREA-H", "Online")));
        await using var api = PermissionApiFactory.Create(services =>
        {
            services.AddScoped(_ => new AppDbContext(options));
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddScoped<RailDesk>();
            services.AddSingleton(sessions.Object);
            services.AddSingleton<RailCornerStore>();
            services.AddSingleton<RailPreviewStore>();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["EdgeSync:ApiKey"] = EdgeKey })
                .Build());
        });

        var jobs = "/api/rails/jobs?deviceCode=" + seed.DeviceCode;
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await api.SendAsync(null, null, HttpMethod.Get, jobs)).StatusCode);
        api.Client.DefaultRequestHeaders.Add("X-Kiosk-Key", "owning-secret");
        Assert.Equal(HttpStatusCode.OK,
            (await api.SendAsync(null, null, HttpMethod.Get, jobs)).StatusCode);
        MultipartFormDataContent Preview()
        {
            var file = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 0xFF, 0xD9]);
            file.Headers.ContentType = new("image/jpeg");
            return new MultipartFormDataContent
            {
                { new StringContent(seed.DeviceCode), "deviceCode" },
                { file, "file", "preview.jpg" }
            };
        }
        Assert.Equal(HttpStatusCode.OK,
            (await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/preview", Preview())).StatusCode);
        api.Client.DefaultRequestHeaders.Remove("X-Kiosk-Key");
        api.Client.DefaultRequestHeaders.Add("X-Kiosk-Key", "other-secret");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.SendAsync(null, null, HttpMethod.Get, jobs)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/preview", Preview())).StatusCode);
    }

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
            services.AddSingleton<RailCornerStore>();
            services.AddSingleton<RailPreviewStore>();
            services.AddScoped<CrabSenseBE.Api.Services.RailAiQueue>();
            services.AddLogging();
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
        // 2026-11-30 23:45 (+07): quản trị viên trại dùng khung; quản trị hệ thống chỉ thấy danh sách thiết bị.
        var platform = nameof(UserRole.SystemAdministrator);
        Assert.Equal(HttpStatusCode.OK, (await Get(farmAdmin, seed.FarmAdminId, "/api/rails")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(platform, seed.AdminId, "/api/rails")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(platform, seed.AdminId, slotsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get(platform, seed.AdminId, "/api/rails/platform")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Get(farmAdmin, seed.FarmAdminId, "/api/rails/platform")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(platform, seed.AdminId, HttpMethod.Post,
            $"/api/rails/{seed.RailId}/home")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(manager, seed.ManagerId, HttpMethod.Post,
            $"/api/rails/{seed.RailId}/home")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Get(farmAdmin, seed.FarmAdminId, $"/api/rails/{seed.RailId}/capture-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(farmAdmin, seed.FarmAdminId, HttpMethod.Put,
            $"/api/rails/{seed.RailId}/enabled", JsonContent.Create(new { enabled = false }))).StatusCode);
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
            await new RailDesk(new UnitOfWork(db), new FixedUser(seed.FarmAdminId)).StartNextAsync(seed.RailId);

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

    // 2026-11-30 23:00 (+07): xem camera trực tiếp qua kiosk, và danh sách ô kèm mã cua.
    [Fact]
    public async Task Preview_goes_through_the_kiosk_and_slots_list_the_crab_in_each_box()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var seed = await SeedAsync(options);
        var now = DateTime.UtcNow;
        var store = new RailPreviewStore(() => now);
        await using (var db = new AppDbContext(options))
        {
            db.Crabs.Add(new Crab { BoxId = seed.BoxId, Code = "CRAB-0007" });
            await db.SaveChangesAsync();
        }
        await using var api = PermissionApiFactory.Create(services =>
        {
            services.AddScoped(_ => new AppDbContext(options));
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddScoped<RailDesk>();
            services.AddSingleton<RailCornerStore>();
            services.AddSingleton<RailPreviewStore>();
            services.AddScoped<CrabSenseBE.Api.Services.RailAiQueue>();
            services.AddSingleton(store);
            services.AddLogging();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["EdgeSync:ApiKey"] = EdgeKey })
                .Build());
        });
        var manager = nameof(UserRole.FarmManager);
        var previewPath = $"/api/rails/{seed.RailId}/preview";
        var jobsPath = "/api/rails/jobs?deviceCode=" + seed.DeviceCode;
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 0xFF, 0xD9];

        MultipartFormDataContent Form(byte[] bytes)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new("image/jpeg");
            return new MultipartFormDataContent
            {
                { new StringContent(seed.DeviceCode), "deviceCode" },
                { file, "file", "preview.jpg" }
            };
        }
        var owner = nameof(UserRole.FarmAdministrator);
        Task<HttpResponseMessage> View() => api.SendAsync(owner, seed.FarmAdminId, HttpMethod.Get, previewPath);

        var slots = await DataAsync(await api.SendAsync(
            manager, seed.ManagerId, HttpMethod.Get, $"/api/rails/{seed.RailId}/slots"));
        Assert.Equal("CRAB-0007", slots[0].GetProperty("crabCodes")[0].GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(
            nameof(UserRole.FarmStaff), seed.StaffId, HttpMethod.Get, previewPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.SendAsync(manager, seed.ManagerId, HttpMethod.Get, previewPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.SendAsync(
            nameof(UserRole.SystemAdministrator), seed.AdminId, HttpMethod.Get, previewPath)).StatusCode);
        var noKey = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/preview", Form(jpeg));
        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);

        api.Client.DefaultRequestHeaders.Add("X-Edge-Key", EdgeKey);
        var idle = await api.SendAsync(null, null, HttpMethod.Get, jobsPath);
        Assert.False(idle.Headers.Contains(RailPreviewStore.WantedHeader));

        var first = await View();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.DoesNotContain("jpegBase64", await first.Content.ReadAsStringAsync());
        var asked = await api.SendAsync(null, null, HttpMethod.Get, jobsPath);
        Assert.True(asked.Headers.Contains(RailPreviewStore.WantedHeader));

        var bad = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/preview", Form([1, 2, 3, 4, 5]));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var sent = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/preview", Form(jpeg));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var frame = await DataAsync(await View());
        Assert.Equal(jpeg, Convert.FromBase64String(frame.GetProperty("jpegBase64").GetString()!));

        // Không còn ai xem thì hình bị bỏ và kiosk không bị nhắc nữa.
        now += RailPreviewStore.WantedFor + TimeSpan.FromSeconds(1);
        var later = await api.SendAsync(null, null, HttpMethod.Get, jobsPath);
        Assert.False(later.Headers.Contains(RailPreviewStore.WantedHeader));
        Assert.Null(store.Latest(seed.RailId));
        await using var check = new AppDbContext(options);
        Assert.Empty(await check.MediaAssets.Where(x => x.Notes != null && x.Notes.StartsWith("rail-run:")).ToListAsync());
    }

    // 2026-11-29 20:15 (+07): kiosk gửi ảnh qua HTTP, ảnh gắn vào lượt chụp và vào hàng AI.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Kiosk_upload_stores_picture_once_and_only_queues_it_if_occupied(bool occupied)
    {
        var database = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(database).Options;
        var seed = await SeedAsync(options);
        var storage = new MemoryStorage();
        await using (var db = new AppDbContext(options))
        {
            var controller = await db.Devices.SingleAsync(x => x.DeviceCode == seed.DeviceCode);
            var camera = new Device { DeviceCode = "CAM-H", FarmingAreaId = controller.FarmingAreaId, DeviceType = "camera" };
            var service = new AiManagedService
            {
                Name = "molt", ModelName = "molt", Version = "1", IsEnabled = true, Status = "Running",
                ReportedState = "Running", ReportedVersion = "1", StartedAt = DateTime.UtcNow,
                LastHeartbeatAt = DateTime.UtcNow
            };
            db.AddRange(camera, service);
            if (occupied)
                db.Crabs.Add(new Crab { BoxId = seed.BoxId, Code = "CRAB-H", Status = CrabStatus.Alive });
            db.AiModelVersions.Add(new AiModelVersion { AiServiceId = service.Id, Version = "1" });
            db.AiCameraAssignments.Add(new AiCameraAssignment { AiServiceId = service.Id, DeviceId = camera.Id });
            (await db.CameraRails.SingleAsync()).CameraDeviceId = camera.Id;
            await db.SaveChangesAsync();
        }

        await using var api = PermissionApiFactory.Create(services =>
        {
            services.AddScoped(_ => new AppDbContext(options));
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddScoped<RailDesk>();
            services.AddSingleton<RailCornerStore>();
            services.AddSingleton<RailPreviewStore>();
            services.AddScoped<CrabSenseBE.Api.Services.RailAiQueue>();
            services.AddSingleton<IMediaStorageService>(storage);
            services.AddLogging();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["EdgeSync:ApiKey"] = EdgeKey })
                .Build());
        });

        var asked = await api.SendAsync(nameof(UserRole.FarmManager), seed.ManagerId, HttpMethod.Post,
            $"/api/rails/{seed.RailId}/capture-requests", JsonContent.Create(new { boxId = seed.BoxId }));
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        await using (var db = new AppDbContext(options))
            await new RailDesk(new UnitOfWork(db), new FixedUser(seed.FarmAdminId)).StartNextAsync(seed.RailId);

        MultipartFormDataContent Form(Guid runId)
        {
            var file = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0xFF, 0xD9]);
            file.Headers.ContentType = new("image/jpeg");
            return new MultipartFormDataContent
            {
                { new StringContent(seed.DeviceCode), "deviceCode" },
                { new StringContent(seed.BoxId.ToString()), "boxId" },
                { new StringContent(runId.ToString()), "runId" },
                { new StringContent(DateTime.UtcNow.ToString("O")), "capturedAtUtc" },
                { file, "file", "shot.jpg" }
            };
        }

        // Chưa có khóa trại thì bị chặn.
        var noKey = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/image", Form(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);

        api.Client.DefaultRequestHeaders.Add("X-Edge-Key", EdgeKey);
        var jobResponse = await api.SendAsync(null, null, HttpMethod.Get, "/api/rails/jobs?deviceCode=" + seed.DeviceCode);
        var runId = (await DataAsync(jobResponse)).GetProperty("runId").GetGuid();

        var early = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/image", Form(runId));
        Assert.False(early.IsSuccessStatusCode);
        Assert.Empty(storage.Files);

        var stopped = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/report",
            JsonContent.Create(new { deviceCode = seed.DeviceCode, @event = "stopped", boxId = seed.BoxId, runId, x = 100, z = 100 }));
        Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);

        var first = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/image", Form(runId));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var mediaId = (await DataAsync(first)).GetGuid();
        var second = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/image", Form(runId));
        Assert.Equal(mediaId, (await DataAsync(second)).GetGuid());
        Assert.Single(storage.Files);

        await using var check = new AppDbContext(options);
        var run = await check.RailCaptureRuns.SingleAsync(x => x.Id == runId);
        Assert.Equal("done", run.Phase);
        Assert.Equal(mediaId, run.MediaAssetId);
        var media = await check.MediaAssets.SingleAsync(x => x.Id == mediaId);
        Assert.Equal(seed.BoxId, media.BoxId);
        var stored = Assert.Single(storage.Files.Keys);
        Assert.Contains("02_NuoiCua/AREA-H/DAY-H/H-01/", stored, StringComparison.Ordinal);
        Assert.Contains($"/KhungRay/RAY-H/{runId:N}/", stored, StringComparison.Ordinal);
        Assert.Empty(await check.AiInferenceJobs.ToListAsync());
    }

    // 2026-11-29 23:06 (+07): kho ảnh trục trặc không được làm kiosk bỏ ảnh; gửi lại không tải trùng.
    [Fact]
    public async Task Storage_trouble_answers_retry_later_and_a_saved_picture_is_attached_not_uploaded_again()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var seed = await SeedAsync(options);
        var storage = new MemoryStorage { Broken = true };
        await using var api = Api(options, storage);
        var runId = await OpenStoppedRunAsync(api, options, seed);

        var broken = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/image", Picture(seed, runId));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, broken.StatusCode);
        await using (var db = new AppDbContext(options))
        {
            Assert.Null((await db.RailCaptureRuns.SingleAsync(x => x.Id == runId)).FinishedAt);
            // Lần trước đã lưu ảnh nhưng chưa kịp gắn vào lượt.
            db.MediaAssets.Add(new MediaAsset
            {
                Category = "image", BoxId = seed.BoxId, FileName = "a.jpg", StorageKey = "a.jpg",
                Notes = RailDesk.RunMark(runId)
            });
            await db.SaveChangesAsync();
        }

        var again = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/image", Picture(seed, runId));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var mediaId = (await DataAsync(again)).GetGuid();
        Assert.Empty(storage.Files);
        await using var check = new AppDbContext(options);
        Assert.Equal(mediaId, (await check.RailCaptureRuns.SingleAsync(x => x.Id == runId)).MediaAssetId);
        Assert.Equal(1, await check.MediaAssets.CountAsync(x => x.Notes == RailDesk.RunMark(runId)));
    }

    // 2026-11-29 23:06 (+07): đối soát ảnh có trong kho nhưng chưa có bản ghi.
    [Fact]
    public async Task Reconcile_lists_files_without_a_record_and_attaches_only_the_missing_picture()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var seed = await SeedAsync(options);
        var storage = new MemoryStorage();
        await using var api = Api(options, storage);
        var runId = await OpenStoppedRunAsync(api, options, seed);
        var older = storage.Put($"x/1_rail-{runId:N}.jpg", Jpeg, TimeSpan.FromHours(2));
        var newest = storage.Put($"x/2_rail-{runId:N}.jpg", Jpeg, TimeSpan.FromHours(1));
        var stranger = storage.Put($"x/3_rail-{Guid.NewGuid():N}.jpg", Jpeg, TimeSpan.FromHours(1));
        storage.Put("x/4_crab.jpg", Jpeg, TimeSpan.FromHours(1));
        var admin = nameof(UserRole.SystemAdministrator);
        const string path = "/api/rails/images/reconcile";

        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.SendAsync(nameof(UserRole.FarmManager), seed.ManagerId, HttpMethod.Get, path)).StatusCode);

        async Task<Dictionary<string, string>> States(HttpMethod method)
        {
            var response = await api.SendAsync(admin, seed.AdminId, method, path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await DataAsync(response)).GetProperty("items").EnumerateArray().ToDictionary(
                x => x.GetProperty("storageKey").GetString()!, x => x.GetProperty("state").GetString()!);
        }

        // Lượt còn mở: kiosk sẽ gửi lại, chưa gắn.
        Assert.Equal("waiting", (await States(HttpMethod.Post))[newest]);

        var lost = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/report",
            JsonContent.Create(new { deviceCode = seed.DeviceCode, @event = "lost", boxId = seed.BoxId, runId }));
        Assert.Equal(HttpStatusCode.OK, lost.StatusCode);

        var raw = await DataAsync(await api.SendAsync(admin, seed.AdminId, HttpMethod.Get, path));
        Assert.All(raw.GetProperty("items").EnumerateArray(), item =>
        {
            Assert.Equal(JsonValueKind.Null, item.GetProperty("boxId").ValueKind);
            Assert.Equal(JsonValueKind.Null, item.GetProperty("mediaAssetId").ValueKind);
        });
        var listed = await States(HttpMethod.Get);
        Assert.Equal("recoverable", listed[newest]);
        Assert.Equal("duplicate", listed[older]);
        Assert.Equal("unknown_run", listed[stranger]);
        Assert.Equal(3, listed.Count);
        await using (var db = new AppDbContext(options))
            Assert.Null((await db.RailCaptureRuns.SingleAsync(x => x.Id == runId)).MediaAssetId);

        Assert.Equal("recovered", (await States(HttpMethod.Post))[newest]);

        await using var check = new AppDbContext(options);
        var run = await check.RailCaptureRuns.SingleAsync(x => x.Id == runId);
        Assert.Equal("done", run.Phase);
        var media = await check.MediaAssets.SingleAsync(x => x.Id == run.MediaAssetId);
        Assert.Equal(newest, media.StorageKey);
        Assert.Equal(seed.BoxId, media.BoxId);
        var after = await States(HttpMethod.Post);
        Assert.Equal("duplicate", after[older]);
        Assert.DoesNotContain(newest, after.Keys);
        Assert.Equal(4, storage.Files.Count);
        // Kiosk gửi lại ảnh của lượt đã khôi phục thì nhận mã ảnh cũ.
        var resend = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/image", Picture(seed, runId));
        Assert.Equal(media.Id, (await DataAsync(resend)).GetGuid());
        Assert.Equal(4, storage.Files.Count);
    }

    [Fact]
    public async Task Reconcile_leaves_broken_and_very_new_files_alone()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var seed = await SeedAsync(options);
        var storage = new MemoryStorage();
        await using var api = Api(options, storage);
        var runId = await OpenStoppedRunAsync(api, options, seed);
        await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/report",
            JsonContent.Create(new { deviceCode = seed.DeviceCode, @event = "lost", boxId = seed.BoxId, runId }));
        var broken = storage.Put($"x/1_rail-{runId:N}.jpg", [0xFF, 0xD8, 0xFF, 1], TimeSpan.FromHours(1));
        var fresh = storage.Put($"x/2_rail-{runId:N}.jpg", Jpeg, TimeSpan.FromMinutes(1));

        await using var db = new AppDbContext(options);
        var report = await new RailImageReconciler(
            new UnitOfWork(db), storage, new RailDesk(new UnitOfWork(db))).RunAsync(true);

        Assert.Equal("broken", report.Items.Single(x => x.StorageKey == broken).State);
        Assert.Equal("too_new", report.Items.Single(x => x.StorageKey == fresh).State);
        Assert.Equal(0, report.Recovered);
        Assert.Null((await db.RailCaptureRuns.SingleAsync(x => x.Id == runId)).MediaAssetId);
    }

    [Fact]
    public async Task Local_storage_lists_the_file_under_the_same_key_it_was_saved_with()
    {
        var folder = Path.Combine(Path.GetTempPath(), "media-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new CrabSenseBE.Infrastructure.Services.LocalMediaStorageService(
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?> { ["MediaStorage:LocalRoot"] = folder })
                    .Build(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<
                    CrabSenseBE.Infrastructure.Services.LocalMediaStorageService>.Instance);
            var saved = await storage.UploadAsync(
                new MemoryStream(Jpeg), "rail-abc.jpg", "image/jpeg", "02_NuoiCua/A/B");

            var file = Assert.Single(await storage.ListFilesAsync(name => name.Contains("rail-")));

            Assert.Equal(saved.StorageKey, file.StorageKey);
            Assert.Equal(Jpeg.Length, file.SizeBytes);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }

    // 2026-11-30 23:47 (+07): bộ điều khiển khung (không khai camera riêng) gán được cho dịch vụ AI; thiết bị thường thì không.
    [Fact]
    public async Task A_rail_controller_can_be_assigned_to_the_ai_service_as_its_camera()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var seed = await SeedAsync(options);
        var service = new AiManagedService { Name = "molt", ModelName = "molt", Version = "1" };
        var plain = new Device { DeviceCode = "ESP-PLAIN", DeviceType = "esp32" };
        Guid controllerId;
        await using (var db = new AppDbContext(options))
        {
            controllerId = (await db.Devices.SingleAsync(x => x.DeviceCode == seed.DeviceCode)).Id;
            db.AddRange(service, plain);
            await db.SaveChangesAsync();
        }
        await using var api = Api(options, new MemoryStorage());
        Task<HttpResponseMessage> Assign(Guid deviceId) => api.SendAsync(
            nameof(UserRole.SystemAdministrator), seed.AdminId, HttpMethod.Put,
            $"/api/ai/services/{service.Id}/cameras/{deviceId}");

        Assert.Equal(HttpStatusCode.OK, (await Assign(controllerId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Assign(plain.Id)).StatusCode);

        await using var check = new AppDbContext(options);
        Assert.Equal(controllerId, (await check.AiCameraAssignments.SingleAsync()).DeviceId);
    }

    private static readonly byte[] Jpeg =
        [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0xFF, 0xD9];

    private static PermissionApiFactory Api(DbContextOptions<AppDbContext> options, MemoryStorage storage)
        => PermissionApiFactory.Create(services =>
        {
            services.AddScoped(_ => new AppDbContext(options));
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddScoped<RailDesk>();
            services.AddSingleton<RailCornerStore>();
            services.AddSingleton<RailPreviewStore>();
            services.AddScoped<RailImageReconciler>();
            services.AddScoped<CrabSenseBE.Api.Services.RailAiQueue>();
            services.AddSingleton<IMediaStorageService>(storage);
            services.AddLogging();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["EdgeSync:ApiKey"] = EdgeKey })
                .Build());
        });

    // 2026-12-01 22:00 (+07): bốn góc đi từ controller lên web và từ web xuống controller.
    [Fact]
    public async Task Corners_travel_between_the_web_and_the_controller()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var seed = await SeedAsync(options);
        await using var api = Api(options, new MemoryStorage());
        var owner = nameof(UserRole.FarmAdministrator);
        var jobsPath = "/api/rails/jobs?deviceCode=" + seed.DeviceCode + "&corners=";
        const string wanted = "0,0;0,450;;";
        Task<HttpResponseMessage> Write(string role, Guid user, string corners) => api.SendAsync(
            role, user, HttpMethod.Put, $"/api/rails/{seed.RailId}/corners", JsonContent.Create(new { corners }));

        api.Client.DefaultRequestHeaders.Add("X-Edge-Key", EdgeKey);
        var first = await api.SendAsync(null, null, HttpMethod.Get, jobsPath + Uri.EscapeDataString(";;;"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.False(first.Headers.Contains(RailCornerStore.Header));

        Assert.Equal(HttpStatusCode.Forbidden,
            (await Write(nameof(UserRole.FarmManager), seed.ManagerId, wanted)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(owner, seed.FarmAdminId, "abc")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Write(owner, seed.FarmAdminId, wanted)).StatusCode);

        var next = await api.SendAsync(null, null, HttpMethod.Get, jobsPath + Uri.EscapeDataString(";;;"));
        Assert.Equal(wanted, next.Headers.GetValues(RailCornerStore.Header).Single());
        var status = await DataAsync(await api.SendAsync(
            owner, seed.FarmAdminId, HttpMethod.Get, $"/api/rails/{seed.RailId}/status"));
        Assert.Equal(wanted, status.GetProperty("corners").GetString());
    }

    private static async Task<Guid> OpenStoppedRunAsync(
        PermissionApiFactory api, DbContextOptions<AppDbContext> options, Seed seed)
    {
        var asked = await api.SendAsync(nameof(UserRole.FarmManager), seed.ManagerId, HttpMethod.Post,
            $"/api/rails/{seed.RailId}/capture-requests", JsonContent.Create(new { boxId = seed.BoxId }));
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        await using (var db = new AppDbContext(options))
            await new RailDesk(new UnitOfWork(db), new FixedUser(seed.FarmAdminId)).StartNextAsync(seed.RailId);
        api.Client.DefaultRequestHeaders.Add("X-Edge-Key", EdgeKey);
        var job = await api.SendAsync(null, null, HttpMethod.Get, "/api/rails/jobs?deviceCode=" + seed.DeviceCode);
        var runId = (await DataAsync(job)).GetProperty("runId").GetGuid();
        var stopped = await api.SendAsync(null, null, HttpMethod.Post, "/api/rails/jobs/report",
            JsonContent.Create(new { deviceCode = seed.DeviceCode, @event = "stopped", boxId = seed.BoxId, runId }));
        Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
        return runId;
    }

    private static MultipartFormDataContent Picture(Seed seed, Guid runId)
    {
        var file = new ByteArrayContent(Jpeg);
        file.Headers.ContentType = new("image/jpeg");
        return new MultipartFormDataContent
        {
            { new StringContent(seed.DeviceCode), "deviceCode" },
            { new StringContent(seed.BoxId.ToString()), "boxId" },
            { new StringContent(runId.ToString()), "runId" },
            { new StringContent(DateTime.UtcNow.ToString("O")), "capturedAtUtc" },
            { file, "file", "shot.jpg" }
        };
    }

    private sealed class MemoryStorage : IMediaStorageService, IMediaStorageInventory
    {
        public Dictionary<string, byte[]> Files { get; } = new();
        private readonly Dictionary<string, DateTime> _stored = new();
        public bool Broken { get; set; }
        public string ProviderName => "Local";

        public string Put(string key, byte[] bytes, TimeSpan age)
        {
            Files[key] = bytes;
            _stored[key] = DateTime.UtcNow - age;
            return key;
        }

        public Task<IReadOnlyList<StoredMediaFile>> ListFilesAsync(
            Func<string, bool> fileNameMatches, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StoredMediaFile>>(Files
                .Where(x => fileNameMatches(x.Key.Split('/')[^1]))
                .Select(x => new StoredMediaFile(
                    x.Key, x.Key.Split('/')[^1], x.Value.Length, _stored[x.Key]))
                .ToList());

        public async Task<MediaUploadResult> UploadAsync(
            Stream data, string fileName, string contentType, string category,
            CancellationToken ct = default, bool publicRead = false)
        {
            if (Broken)
                throw CrabSenseBE.Application.Common.AppException.BadRequest("Google Drive lỗi: thử");
            using var copy = new MemoryStream();
            await data.CopyToAsync(copy, ct);
            var key = category + "/" + Guid.NewGuid() + "-" + fileName;
            Files[key] = copy.ToArray();
            return new MediaUploadResult(key, null, null, null, copy.Length);
        }

        public Task<Stream> DownloadAsync(string storageKey, CancellationToken ct = default)
            => Task.FromResult<Stream>(new MemoryStream(Files[storageKey]));

        public Task<string> EnsureShareLinkAsync(string storageKey, CancellationToken ct = default)
            => Task.FromResult(storageKey);

        public Task DeleteAsync(string storageKey, CancellationToken ct = default)
        {
            Files.Remove(storageKey);
            return Task.CompletedTask;
        }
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
        manager.OwningFarmAdministratorId = farmAdmin.Id;

        var staff = Person(UserRole.FarmStaff, "nv-h");
        staff.OwningFarmAdministratorId = farmAdmin.Id;
        var media = new MediaAsset { Category = "image", BoxId = box.Id, FileName = "rail.jpg", StorageKey = "rail.jpg" };
        db.AddRange(area, row, box, device, admin, farmAdmin, manager, staff, media);
        db.FarmManagerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });

        db.FarmStaffAssignments.Add(new FarmStaffAssignment
        {
            StaffUserId = staff.Id,
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });

        await db.SaveChangesAsync();

        RailDesk Desk(Guid userId) => new(new UnitOfWork(db), new FixedUser(userId));
        var railId = await Desk(admin.Id).RegisterAsync(area.Id, device.Id, "RAY-H");
        await Desk(farmAdmin.Id).SetLimitsAsync(railId, 800, 600);
        await Desk(farmAdmin.Id).AssignSlotAsync(railId, box.Id, 0, 0);
        await Desk(farmAdmin.Id).ConfirmStopAsync(railId, box.Id, 100, 100);
        await Desk(farmAdmin.Id).HomeAsync(railId);
        await Desk(farmAdmin.Id).MarkHomedAsync(railId);
        await Desk(farmAdmin.Id).ResumeAsync(railId);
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
