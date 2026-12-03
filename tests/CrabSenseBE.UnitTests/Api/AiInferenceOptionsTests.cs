using System.Text.Json;
using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace CrabSenseBE.UnitTests.Api;

// 2026-12-01 13:47 (+07): danh sách ảnh và dịch vụ AI để chọn trên điện thoại.
public class AiInferenceOptionsTests
{
    [Fact]
    public async Task Lists_only_own_area_pictures_with_box_and_camera_and_only_ready_services()
    {
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "A1", Name = "Nha 1" };
        var other = new FarmingArea { Code = "A2", Name = "Nha 2" };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "D1", Name = "D1" };
        var otherRow = new FarmingRow { FarmingAreaId = other.Id, Code = "D2", Name = "D2" };
        var box = new Box { FarmingRowId = row.Id, Code = "BOX-001" };
        var otherBox = new Box { FarmingRowId = otherRow.Id, Code = "BOX-900" };
        var camera = new Device { DeviceCode = "RailCam-A", FarmingAreaId = area.Id };
        var wrongPlace = new Device { DeviceCode = "RailCam-B", FarmingAreaId = other.Id };
        var farmAdmin = new AppUser
        {
            Username = "farm-admin",
            Email = "farm-admin@trang.local",
            PasswordHash = "x",
            FullName = "Farm Administrator",
            Role = UserRole.FarmAdministrator,
            IsActive = true
        };

        var otherFarmAdmin = new AppUser
        {
            Username = "other-farm-admin",
            Email = "other-farm-admin@trang.local",
            PasswordHash = "x",
            FullName = "Other Farm Administrator",
            Role = UserRole.FarmAdministrator,
            IsActive = true
        };

        area.Administrators.Add(farmAdmin);
        other.Administrators.Add(otherFarmAdmin);

        var manager = new AppUser
        {
            Username = "manager",
            Email = "manager@trang.local",
            PasswordHash = "x",
            FullName = "Farm Manager",
            Role = UserRole.FarmManager,
            IsActive = true,
            OwningFarmAdministratorId = farmAdmin.Id
        };

        var staff = new AppUser
        {
            Username = "nv",
            Email = "nv@trang.local",
            PasswordHash = "x",
            FullName = "nv",
            Role = UserRole.FarmStaff,
            IsActive = true,
            OwningFarmAdministratorId = farmAdmin.Id
        };
        var ready = Service("AI sẵn sàng", DateTime.UtcNow);
        var silent = Service("AI mất liên lạc", DateTime.UtcNow.AddMinutes(-10));
        var noModel = Service("AI chưa có mô hình", DateTime.UtcNow);
        db.AddRange(
            area,
            other,
            row,
            otherRow,
            box,
            otherBox,
            camera,
            wrongPlace,
            farmAdmin,
            otherFarmAdmin,
            manager,
            staff,
            ready,
            silent,
            noModel);

        db.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });

        db.Add(new FarmStaffAssignment
        {
            StaffUserId = staff.Id,
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });

        foreach (var service in new[] { ready, silent, noModel })
            db.Add(new AiCameraAssignment { AiServiceId = service.Id, DeviceId = camera.Id });
        db.AddRange(
            new AiModelVersion { AiServiceId = ready.Id, Version = "1", ArtifactName = "a.pt", Sha256 = "x" },
            new AiModelVersion { AiServiceId = silent.Id, Version = "1", ArtifactName = "a.pt", Sha256 = "x" });
        var good = Picture("good.jpg", box.Id, camera.Id);
        db.AddRange(good,
            Picture("other-area.jpg", otherBox.Id, wrongPlace.Id),
            Picture("wrong-camera.jpg", box.Id, wrongPlace.Id),
            Picture("no-box.jpg", null, camera.Id),
            Picture("no-camera.jpg", box.Id, null),
            Picture("empty.jpg", box.Id, camera.Id, size: 0),
            Picture("clip.mp4", box.Id, camera.Id, category: "video"));
        await db.SaveChangesAsync();
        var user = new Mock<ICurrentUserService>();
        user.SetupGet(x => x.IsAuthenticated).Returns(true);
        user.SetupGet(x => x.UserId).Returns(staff.Id);
        var controller = new AiInferenceController(db, Mock.Of<IMediaService>(), new UnitOfWork(db), user.Object);

        var reply = (OkObjectResult)await controller.Options();

        var json = JsonSerializer.SerializeToElement(((ApiResponse<object>)reply.Value!).Data,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var images = json.GetProperty("images").EnumerateArray().ToList();
        var image = images.Should().ContainSingle().Subject;
        image.GetProperty("mediaId").GetGuid().Should().Be(good.Id);
        image.GetProperty("boxCode").GetString().Should().Be("BOX-001");
        image.GetProperty("deviceCode").GetString().Should().Be("RailCam-A");
        image.GetProperty("services").EnumerateArray().Select(x => x.GetProperty("id").GetGuid())
            .Should().Equal(ready.Id);
    }

    private static AiManagedService Service(string name, DateTime heartbeat) => new()
    {
        Name = name, ModelName = "molt", Version = "1", IsEnabled = true, Status = "Running",
        LastHeartbeatAt = heartbeat, ReportedState = "Running", ReportedVersion = "1", StartedAt = heartbeat
    };

    private static MediaAsset Picture(string name, Guid? boxId, Guid? deviceId, long size = 10, string category = "image") =>
        new() { Category = category, FileName = name, StorageKey = name, SizeBytes = size, BoxId = boxId, DeviceId = deviceId };
}
