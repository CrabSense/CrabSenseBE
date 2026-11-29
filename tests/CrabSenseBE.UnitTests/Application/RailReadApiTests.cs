using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Application;

// 2026-11-29 19:48 (+07): đọc ô và hộp, quyền xem khung ray, mã yêu cầu chụp, gắn ảnh vào lượt chụp.
public class RailReadApiTests
{
    [Fact]
    public async Task Rail_lists_follow_the_role_and_the_assigned_area()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var b = await Farm.AddAsync(db, "B");

        (await Desk(db, a.AdminId).ListAsync()).Select(x => x.Id).Should().Equal(a.RailId, b.RailId);
        (await Desk(db, a.ManagerId).ListAsync()).Select(x => x.Id).Should().Equal(a.RailId);
        (await Desk(db, a.AdminId).LayoutsAsync()).Should().HaveCount(2);
        (await Desk(db, a.ManagerId).LayoutsAsync()).Select(x => x.Id).Should().Equal(a.RailId);
        var own = (await Desk(db, b.FarmAdminId).LayoutsAsync()).Should().ContainSingle().Subject;
        own.Should().Be(new RailLayoutView(b.RailId, "RAY-B", b.AreaId, null, 3, 2));

        await Forbidden(() => Desk(db, a.FarmAdminId).ListAsync());
        await Forbidden(() => Desk(db, a.FarmAdminId).StatusAsync(a.RailId));
        await Forbidden(() => Desk(db, a.FarmAdminId).RunsAsync(a.RailId));
        await Forbidden(() => Desk(db, a.StaffId).ListAsync());
        await Forbidden(() => Desk(db, a.StaffId).LayoutsAsync());
    }

    [Fact]
    public async Task Slots_show_box_codes_in_order_to_the_right_people_only()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);
        var b = await Farm.AddAsync(db, "B");
        await Desk(db, a.ManagerId).PauseBoxAsync(a.RailId, a.Boxes[1], true, "đang lột");

        foreach (var viewer in new[] { a.AdminId, a.FarmAdminId, a.ManagerId })
        {
            var slots = await Desk(db, viewer).SlotsAsync(a.RailId);
            slots.Select(x => x.BoxId).Should().Equal(a.Boxes);
            slots.Select(x => x.BoxCode).Should().Equal("A-0", "A-1");
            slots[0].StopStatus.Should().Be("valid");
            slots[0].StopX.Should().Be(100);
            slots[1].Paused.Should().BeTrue();
            slots[1].PauseReason.Should().Be("đang lột");
        }

        await Forbidden(() => Desk(db, a.StaffId).SlotsAsync(a.RailId));
        await Forbidden(() => Desk(db, b.ManagerId).SlotsAsync(a.RailId));
        await Forbidden(() => Desk(db, b.FarmAdminId).SlotsAsync(a.RailId));
    }

    [Fact]
    public async Task Capture_request_returns_its_id_and_reuses_the_waiting_one()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);

        var first = await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[0]);
        var again = await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[0]);
        var other = await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[1]);

        again.Should().Be(first);
        other.Should().NotBe(first);
        var view = await Desk(db, a.ManagerId).GetCaptureAsync(first);
        view.BoxId.Should().Be(a.Boxes[0]);
        view.Status.Should().Be("waiting");
        view.MediaAssetId.Should().BeNull();
    }

    [Fact]
    public async Task Device_image_report_attaches_the_picture_to_the_run_and_the_request()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var firstImage = await ImageAsync(db, a.Boxes[0]);
        var secondImage = await ImageAsync(db, a.Boxes[0]);

        var first = await StopAtRequestedBoxAsync(db, a);
        await Desk(db, a.AdminId).ReportFromDeviceAsync(a.DeviceCode, "image", a.Boxes[0], firstImage);
        var second = await StopAtRequestedBoxAsync(db, a);
        await Desk(db, a.AdminId).ReportFromDeviceAsync(a.DeviceCode, "image", a.Boxes[0], secondImage);

        var firstView = await Desk(db, a.ManagerId).GetCaptureAsync(first);
        firstView.Status.Should().Be("done");
        firstView.MediaAssetId.Should().Be(firstImage);
        (await Desk(db, a.ManagerId).GetCaptureAsync(second)).MediaAssetId.Should().Be(secondImage);
        (await Desk(db, a.ManagerId).RunsAsync(a.RailId))
            .Select(x => x.MediaAssetId).Should().Equal(secondImage, firstImage);
    }

    [Fact]
    public async Task Wrong_or_reused_pictures_are_rejected_and_the_job_stays_open()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);
        var otherBox = await ImageAsync(db, a.Boxes[1]);
        var video = await ImageAsync(db, a.Boxes[0], "video");
        var used = await ImageAsync(db, a.Boxes[0]);
        await StopAtRequestedBoxAsync(db, a);
        await Desk(db, a.AdminId).ReportFromDeviceAsync(a.DeviceCode, "image", a.Boxes[0], used);
        var request = await StopAtRequestedBoxAsync(db, a);

        foreach (var bad in new[] { otherBox, video, used })
            (await Desk(db, a.AdminId)
                    .Awaiting(d => d.ReportFromDeviceAsync(a.DeviceCode, "image", a.Boxes[0], bad))
                    .Should().ThrowAsync<AppException>())
                .Which.Message.Should().Be("BR-77");
        (await Desk(db, a.AdminId)
                .Awaiting(d => d.ReportFromDeviceAsync(a.DeviceCode, "image", a.Boxes[0], Guid.NewGuid()))
                .Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(404);

        var view = await Desk(db, a.ManagerId).GetCaptureAsync(request);
        // 2026-11-30 00:55 (+07): đã dừng tại hộp thì yêu cầu là "đang chụp".
        view.Status.Should().Be("capturing");
        view.MediaAssetId.Should().BeNull();
        (await db.RailCaptureRuns.SingleAsync(x => x.FinishedAt == null)).MediaAssetId.Should().BeNull();
    }

    // 2026-11-30 00:55 (+07): hủy thì giữ lại dòng "đã hủy"; quá 5 phút thì đọc và lưu đều là "hết hạn".
    [Fact]
    public async Task A_cancelled_request_stays_readable_and_an_old_one_expires()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);

        var cancelled = await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[0]);
        await Desk(db, a.ManagerId).CancelCaptureAsync(a.RailId, cancelled);
        (await Desk(db, a.ManagerId).GetCaptureAsync(cancelled)).Status.Should().Be("cancelled");

        var old = await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[1]);
        var row = await db.RailCaptureRequests.SingleAsync(x => x.Id == old);
        row.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        (await Desk(db, a.ManagerId).GetCaptureAsync(old)).Status.Should().Be("expired");

        await Desk(db, a.AdminId).RunRailAsync(a.RailId);
        (await db.RailCaptureRequests.SingleAsync(x => x.Id == old)).Status.Should().Be("expired");
        (await db.RailCaptureRequests.SingleAsync(x => x.Id == cancelled)).Status.Should().Be("cancelled");
        (await db.CameraRails.SingleAsync()).CurrentKind.Should().BeNull();
    }

    // 2026-11-30 01:00 (+07): danh sách chỉ gồm yêu cầu chưa kết thúc, và vẫn theo quyền khu.
    [Fact]
    public async Task Open_capture_requests_are_listed_until_they_end()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);
        var first = await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[0]);
        var second = await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[1]);

        (await Desk(db, a.ManagerId).OpenCapturesAsync(a.RailId))
            .Select(x => x.Id).Should().Equal(first, second);

        await Desk(db, a.ManagerId).CancelCaptureAsync(a.RailId, first);
        (await Desk(db, a.ManagerId).OpenCapturesAsync(a.RailId))
            .Select(x => x.Id).Should().Equal(second);
    }

    [Fact]
    public async Task A_failed_request_never_borrows_a_later_picture()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var image = await ImageAsync(db, a.Boxes[0]);

        var failed = await StopAtRequestedBoxAsync(db, a);
        for (var i = 0; i <= RailRig.MaxRetries; i++)
            await Desk(db, a.AdminId).ReportFromDeviceAsync(a.DeviceCode, "fail", a.Boxes[0]);
        var ok = await StopAtRequestedBoxAsync(db, a);
        await Desk(db, a.AdminId).ReportFromDeviceAsync(a.DeviceCode, "image", a.Boxes[0], image);

        var view = await Desk(db, a.ManagerId).GetCaptureAsync(failed);
        view.Status.Should().Be("failed");
        view.MediaAssetId.Should().BeNull();
        (await Desk(db, a.ManagerId).GetCaptureAsync(ok)).MediaAssetId.Should().Be(image);
    }

    [Fact]
    public async Task An_image_report_without_a_picture_id_still_finishes_the_job()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var request = await StopAtRequestedBoxAsync(db, a);

        await Desk(db, a.AdminId).ReportFromDeviceAsync(a.DeviceCode, "image", a.Boxes[0]);

        var view = await Desk(db, a.ManagerId).GetCaptureAsync(request);
        view.Status.Should().Be("done");
        view.MediaAssetId.Should().BeNull();
    }

    private static async Task<Guid> StopAtRequestedBoxAsync(AppDbContext db, Farm farm)
    {
        var request = await Desk(db, farm.ManagerId).RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await Desk(db, farm.AdminId).StartNextAsync(farm.RailId);
        await Desk(db, farm.AdminId).ReportFromDeviceAsync(farm.DeviceCode, "stopped", farm.Boxes[0]);
        return request;
    }

    private static async Task<Guid> ImageAsync(AppDbContext db, Guid boxId, string category = "image")
    {
        var media = new MediaAsset { Category = category, BoxId = boxId, FileName = "rail.jpg", StorageKey = "rail.jpg" };
        db.Add(media);
        await db.SaveChangesAsync();
        return media.Id;
    }

    private static async Task Forbidden(Func<Task> act)
        => (await act.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(403);

    // 2026-11-30 00:20 (+07): chỉ quản trị hệ thống đọc dãy qua đường của khung ray.
    [Fact]
    public async Task Rail_rows_are_listed_per_area_for_the_platform_administrator_only()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        await Farm.AddAsync(db, "B");

        var rows = await Desk(db, a.AdminId).RowsAsync(a.AreaId);
        rows.Should().ContainSingle().Which.Code.Should().Be("DAY-A");

        await Forbidden(() => Desk(db, a.FarmAdminId).RowsAsync(a.AreaId));
        await Forbidden(() => Desk(db, a.ManagerId).RowsAsync(a.AreaId));
        await Forbidden(() => Desk(db, a.StaffId).RowsAsync(a.AreaId));
    }

    private static AppDbContext NewDb()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static RailDesk Desk(AppDbContext db, Guid userId)
        => new(new UnitOfWork(db), new FixedUser(userId));

    /// <summary>Một khu có đủ bốn vai trò và một khung ray đã về gốc. Quản trị hệ thống dùng chung được.</summary>
    private sealed record Farm(
        Guid AreaId,
        Guid AdminId,
        Guid FarmAdminId,
        Guid ManagerId,
        Guid StaffId,
        Guid RailId,
        string DeviceCode,
        List<Guid> Boxes)
    {
        public static async Task<Farm> AddAsync(AppDbContext db, string mark, int boxes = 1)
        {
            var area = new FarmingArea { Code = "AREA-" + mark, Name = mark };
            var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-" + mark, Name = mark };
            var device = new Device { DeviceCode = "RailCam-" + mark, FarmingAreaId = area.Id, DeviceType = "esp32" };
            var admin = Person(UserRole.SystemAdministrator, "qtht-" + mark);
            var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt-" + mark);
            area.Administrators.Add(farmAdmin);
            var manager = Person(UserRole.FarmManager, "qlt-" + mark);
            var staff = Person(UserRole.FarmStaff, "nv-" + mark);
            var boxRows = Enumerable.Range(0, boxes)
                .Select(i => new Box { FarmingRowId = row.Id, Code = mark + "-" + i }).ToList();
            db.AddRange(area, row, device, admin, farmAdmin, manager, staff);
            db.AddRange(boxRows);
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

            var railId = await Desk(db, admin.Id).RegisterAsync(area.Id, device.Id, "RAY-" + mark, null, null);
            await Desk(db, admin.Id).SetLimitsAsync(railId, 800, 600);
            for (var i = 0; i < boxRows.Count; i++)
            {
                await Desk(db, farmAdmin.Id).AssignSlotAsync(railId, boxRows[i].Id, 0, i);
                await Desk(db, admin.Id).ConfirmStopAsync(railId, boxRows[i].Id, 100 + i * 40, 100);
            }
            // 2026-11-29 20:15 (+07): đặt thẳng trạng thái đã về gốc, không sinh lượt chạy.
            var homedRail = await db.CameraRails.SingleAsync(x => x.Id == railId);
            homedRail.IsHomed = true;
            homedRail.LastHomedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await Desk(db, admin.Id).ResumeAsync(railId);
            return new Farm(area.Id, admin.Id, farmAdmin.Id, manager.Id, staff.Id, railId,
                device.DeviceCode, boxRows.Select(x => x.Id).ToList());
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
