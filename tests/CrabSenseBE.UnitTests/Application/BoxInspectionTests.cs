using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.BoxInspections;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Application;

// 2026-12-01 10:07 (+07): giao việc kiểm tra hộp và thông tin camera của hộp.
public partial class RailReadApiTests
{
    private static BoxInspectionService Inspections(AppDbContext db, Guid userId)
        => new(new UnitOfWork(db), new FixedUser(userId));

    private static CreateBoxInspectionRequest Job(Farm farm, int box = 0, double hours = 4, string? text = "Xem vỏ cua")
        => new(farm.Boxes[box], farm.StaffId, DateTime.UtcNow.AddHours(hours), text);

    private static async Task Fails(Func<Task> act, string message)
        => await act.Should().ThrowAsync<AppException>().WithMessage(message);

    [Fact]
    public async Task Manager_assigns_a_box_and_staff_accepts_then_records_the_result()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var made = (await Inspections(db, a.ManagerId).CreateAsync(Job(a))).Data!;
        made.Status.Should().Be("Assigned");
        made.BoxCode.Should().Be("A-0");
        made.RowCode.Should().Be("DAY-A");
        made.AssignedToName.Should().Be("nv-A");
        made.IsOverdue.Should().BeFalse();

        var mine = Inspections(db, a.StaffId);
        (await mine.ListAsync(null, null, null)).Data!.Should().ContainSingle().Which.Id.Should().Be(made.Id);
        await Fails(() => mine.CompleteAsync(made.Id, new("Cua khỏe")), "Hãy nhận việc trước khi ghi kết quả.");

        (await mine.AcceptAsync(made.Id)).Data!.AcceptedAt.Should().NotBeNull();
        await Fails(() => mine.CompleteAsync(made.Id, new("  ")), "Cần ghi kết quả kiểm tra.");
        var done = (await mine.CompleteAsync(made.Id, new(" Cua khỏe "))).Data!;
        done.Status.Should().Be("Completed");
        done.ResultNote.Should().Be("Cua khỏe");
        done.CompletedByName.Should().Be("nv-A");
        await Fails(() => mine.CompleteAsync(made.Id, new("lần hai")), "Việc kiểm tra này đã kết thúc.");
        (await mine.ListAsync(null, null, "assigned")).Data!.Should().BeEmpty();
        (await mine.ListAsync(null, null, "completed")).Data!.Should().ContainSingle();
        // Xong rồi thì được giao lại cùng hộp.
        (await Inspections(db, a.ManagerId).CreateAsync(Job(a))).Data!.Status.Should().Be("Assigned");
    }

    [Fact]
    public async Task Only_the_manager_of_that_area_assigns_and_cancels()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);
        var b = await Farm.AddAsync(db, "B");
        var manager = Inspections(db, a.ManagerId);

        foreach (var other in new[] { a.StaffId, a.FarmAdminId, a.AdminId, b.ManagerId })
            await ((Func<Task>)(() => Inspections(db, other).CreateAsync(Job(a))))
                .Should().ThrowAsync<AppException>();
        await ((Func<Task>)(() => manager.CreateAsync(Job(a) with { AssignedToUserId = b.StaffId })))
            .Should().ThrowAsync<AppException>();
        await Fails(() => manager.CreateAsync(Job(a, hours: -2)), "Hạn kiểm tra phải ở sau thời điểm hiện tại.");
        await Fails(() => manager.CreateAsync(Job(a, text: " ")), "Cần ghi hướng dẫn kiểm tra.");
        await Fails(() => manager.CreateAsync(Job(a, text: new string('x', 501))), "Nội dung tối đa 500 ký tự.");

        var made = (await manager.CreateAsync(Job(a))).Data!;
        await Fails(() => manager.CreateAsync(Job(a)), "Nhân viên này đang có việc kiểm tra hộp này chưa xong.");
        await ((Func<Task>)(() => manager.AcceptAsync(made.Id))).Should().ThrowAsync<AppException>();
        await ((Func<Task>)(() => Inspections(db, a.StaffId).CancelAsync(made.Id, new("bận"))))
            .Should().ThrowAsync<AppException>();
        await ((Func<Task>)(() => Inspections(db, b.ManagerId).CancelAsync(made.Id, new("nhầm"))))
            .Should().ThrowAsync<AppException>();
        await ((Func<Task>)(() => Inspections(db, b.StaffId).AcceptAsync(made.Id)))
            .Should().ThrowAsync<AppException>();
        (await Inspections(db, b.StaffId).ListAsync(null, null, null)).Data!.Should().BeEmpty();
        (await Inspections(db, b.ManagerId).ListAsync(null, null, null)).Data!.Should().BeEmpty();
        await ((Func<Task>)(() => Inspections(db, b.ManagerId).ListAsync(a.AreaId, null, null)))
            .Should().ThrowAsync<AppException>();
        await ((Func<Task>)(() => Inspections(db, a.FarmAdminId).ListAsync(null, null, null)))
            .Should().ThrowAsync<AppException>();

        await Fails(() => manager.CancelAsync(made.Id, new(null)), "Cần ghi lý do hủy.");
        var cancelled = (await manager.CancelAsync(made.Id, new("Giao nhầm hộp"))).Data!;
        cancelled.Status.Should().Be("Cancelled");
        cancelled.CancelReason.Should().Be("Giao nhầm hộp");

        var second = (await manager.CreateAsync(Job(a, box: 1))).Data!;
        (await manager.CompleteAsync(second.Id, new("Quản lý kiểm tra thay"))).Data!
            .CompletedByName.Should().Be("qlt-A");
        (await manager.ListAsync(a.AreaId, a.Boxes[1], null)).Data!.Should().ContainSingle();
    }

    [Fact]
    public async Task Box_camera_never_returns_a_server_path_or_a_picture_the_viewer_may_not_open()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        BoxCameraService Camera(Guid user) => new(new UnitOfWork(db), new FixedUser(user));

        var hidden = new MediaAsset
        {
            Category = "image", BoxId = a.Boxes[0], FileName = "o.jpg", StorageKey = "uploads/o.jpg"
        };
        db.MediaAssets.Add(hidden);
        await db.SaveChangesAsync();
        var plain = (await Camera(a.ManagerId).GetCameraForBoxAsync(a.Boxes[0])).Data!;
        plain.DeviceCode.Should().Be("none");
        plain.StreamUrl.Should().BeNull();
        plain.SnapshotUrl.Should().BeNull();

        db.MediaAssets.Add(new MediaAsset
        {
            Category = "image", BoxId = a.Boxes[0], FileName = "r.jpg", StorageKey = "uploads/r.jpg",
            WebViewLink = "https://drive.example/view?usp=x", Notes = RailDesk.RunMark(Guid.NewGuid())
        });
        await db.SaveChangesAsync();
        var manager = (await Camera(a.ManagerId).GetCameraForBoxAsync(a.Boxes[0])).Data!;
        manager.StreamUrl.Should().BeNull();
        manager.SnapshotUrl.Should().Be("https://drive.example/view?usp=x");
        manager.Status.Should().Be("preview");
        // 2026-12-03 17:45 (+07): quản trị viên trại (chủ khu) xem được ảnh khung ray; nhân viên chưa được giao thì không.
        var farmAdmin = (await Camera(a.FarmAdminId).GetCameraForBoxAsync(a.Boxes[0])).Data!;
        farmAdmin.SnapshotUrl.Should().Be("https://drive.example/view?usp=x");
        var other = (await Camera(a.StaffId).GetCameraForBoxAsync(a.Boxes[0])).Data!;
        other.SnapshotUrl.Should().BeNull();
        other.Status.Should().Be("offline");

        await Inspections(db, a.ManagerId).CreateAsync(Job(a));
        (await Camera(a.StaffId).GetCameraForBoxAsync(a.Boxes[0])).Data!
            .SnapshotUrl.Should().NotBeNull();
    }

    [Fact]
    public async Task Box_uses_the_rail_camera_not_a_camera_on_the_row()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var box = await db.Boxes.SingleAsync(x => x.Id == a.Boxes[0]);
        db.Devices.Add(new Device
        {
            DeviceCode = "BOX-CAM", DeviceType = "camera",
            FarmingAreaId = a.AreaId, FarmingRowId = box.FarmingRowId
        });
        await db.SaveChangesAsync();
        var none = (await new BoxCameraService(new UnitOfWork(db), new FixedUser(a.ManagerId))
            .GetCameraForBoxAsync(a.Boxes[0])).Data!;
        none.DeviceCode.Should().Be("none");
        none.StreamUrl.Should().BeNull();

        var railCam = new Device { DeviceCode = "RAY-CAM", DeviceType = "camera", FarmingAreaId = a.AreaId };
        db.Devices.Add(railCam);
        (await db.CameraRails.SingleAsync()).CameraDeviceId = railCam.Id;
        await db.SaveChangesAsync();
        var rail = (await new BoxCameraService(new UnitOfWork(db), new FixedUser(a.ManagerId))
            .GetCameraForBoxAsync(a.Boxes[0])).Data!;
        rail.DeviceCode.Should().Be("RAY-CAM");
        rail.DeviceId.Should().Be(railCam.Id);
        rail.StreamUrl.Should().BeNull();
    }
}
