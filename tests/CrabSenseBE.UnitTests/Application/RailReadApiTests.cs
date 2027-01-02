using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

// 2026-11-29 19:48 (+07): đọc ô và hộp, quyền xem khung ray, mã yêu cầu chụp, gắn ảnh vào lượt chụp.
public partial class RailReadApiTests
{
    [Fact]
    public async Task Rail_lists_follow_the_role_and_the_assigned_area()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var b = await Farm.AddAsync(db, "B");

        // 2026-11-30 23:43 (+07): quản trị hệ thống chỉ có danh sách cấp thiết bị, không đọc khung như người của trại.
        (await Desk(db, a.AdminId).PlatformListAsync()).Select(x => x.Id).Should().Equal(a.RailId, b.RailId);
        await Forbidden(() => Desk(db, a.AdminId).ListAsync());
        await Forbidden(() => Desk(db, a.AdminId).LayoutsAsync());
        await Forbidden(() => Desk(db, a.AdminId).StatusAsync(a.RailId));
        await Forbidden(() => Desk(db, a.AdminId).SlotsAsync(a.RailId));
        await Forbidden(() => Desk(db, a.AdminId).RunsAsync(a.RailId));
        await Forbidden(() => Desk(db, a.FarmAdminId).PlatformListAsync());
        await Forbidden(() => Desk(db, a.ManagerId).PlatformListAsync());

        (await Desk(db, a.ManagerId).ListAsync()).Select(x => x.Id).Should().Equal(a.RailId);
        (await Desk(db, a.FarmAdminId).ListAsync()).Select(x => x.Id).Should().Equal(a.RailId);
        (await Desk(db, a.ManagerId).LayoutsAsync()).Select(x => x.Id).Should().Equal(a.RailId);
        var own = (await Desk(db, b.FarmAdminId).LayoutsAsync()).Should().ContainSingle().Subject;
        own.Should().Be(new RailLayoutView(b.RailId, "RAY-B", b.AreaId, null, 3, 2));

        await Forbidden(() => Desk(db, b.FarmAdminId).StatusAsync(a.RailId));
        await Forbidden(() => Desk(db, b.FarmAdminId).RunsAsync(a.RailId));
        await Forbidden(() => Desk(db, a.StaffId).ListAsync());
        await Forbidden(() => Desk(db, a.StaffId).LayoutsAsync());
    }

    [Fact]
    public async Task Rail_connection_stays_online_between_kiosk_heartbeats_and_expires_after_timeout()
    {
        await using var db = NewDb();
        var farm = await Farm.AddAsync(db, "heartbeat");
        var device = await db.Devices.SingleAsync(x => x.DeviceCode == farm.DeviceCode);

        device.LastSeenAt = DateTime.UtcNow.AddSeconds(-45);
        await db.SaveChangesAsync();
        (await Desk(db, farm.AdminId).PlatformListAsync()).Single().Online.Should().BeTrue();
        (await Desk(db, farm.FarmAdminId).StatusAsync(farm.RailId)).Online.Should().BeTrue();

        device.LastSeenAt = DateTime.UtcNow.AddSeconds(-100);
        await db.SaveChangesAsync();
        (await Desk(db, farm.AdminId).PlatformListAsync()).Single().Online.Should().BeFalse();
        (await Desk(db, farm.FarmAdminId).StatusAsync(farm.RailId)).Online.Should().BeFalse();
    }

    [Fact]
    public async Task Layouts_can_be_limited_to_one_assigned_area()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var b = await Farm.AddAsync(db, "B");
        await Forbidden(() => Desk(db, a.FarmAdminId).LayoutsAsync(b.AreaId));

        var area = await db.FarmingAreas.Include(x => x.Administrators).SingleAsync(x => x.Id == b.AreaId);
        area.Administrators.Clear();
        area.Administrators.Add(await db.Set<AppUser>().SingleAsync(x => x.Id == a.FarmAdminId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var desk = Desk(db, a.FarmAdminId);
        (await desk.LayoutsAsync()).Select(x => x.Id).Should().Equal(a.RailId, b.RailId);
        (await desk.LayoutsAsync(a.AreaId)).Select(x => x.Id).Should().Equal(a.RailId);
        (await desk.LayoutsAsync(b.AreaId)).Select(x => x.Id).Should().Equal(b.RailId);
        var second = await desk.LayoutPageAsync(null, [a.AreaId, b.AreaId], 2, 1, default);
        second.TotalCount.Should().Be(2);
        second.Items.Single().Id.Should().Be(b.RailId);
        second.HasNext.Should().BeFalse();
    }

    [Fact]
    public async Task Simulation_pages_filter_before_counting_and_keep_crab_locations()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        await Farm.AddAsync(db, "B");
        var row = await db.FarmingRows.SingleAsync(r => r.FarmingAreaId == a.AreaId);
        var extra = Enumerable.Range(1, 100).Select(i => new Box { FarmingRowId = row.Id, Code = $"A-{i:D3}" }).ToList();
        db.AddRange(extra);
        var crab = new Crab { Status = CrabStatus.Alive };
        db.Add(crab);
        db.Add(new CrabBoxAllocation { CrabId = crab.Id, BoxId = extra.Last().Id });
        db.Add(new FarmingRow { FarmingAreaId = a.AreaId, Code = "Z", Name = "Z" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new FarmingService(new UnitOfWork(db), Mock.Of<IBoxQrService>(),
            Mock.Of<IPublicImageStorage>(), new FixedUser(a.FarmAdminId));
        var rows = (await service.GetRowsAsync(new(FarmingAreaId: a.AreaId, IsActive: true, PageSize: 1))).Data!;
        rows.TotalCount.Should().Be(2);
        rows.HasNext.Should().BeTrue();
        rows.Items.Single().Code.Should().Be("DAY-A");
        var first = (await service.GetBoxesAsync(new(FarmingAreaId: a.AreaId, PageSize: 100))).Data!;
        first.TotalCount.Should().Be(101);
        first.HasNext.Should().BeTrue();
        first.Items.Select(x => x.Id).Should().Equal(a.Boxes.Concat(extra.Take(99).Select(b => b.Id)));
        var second = (await service.GetBoxesAsync(new(FarmingAreaIds: [a.AreaId], Page: 2, PageSize: 100))).Data!;
        second.HasNext.Should().BeFalse();
        second.Items.Single().CrabId.Should().Be(crab.Id);
        second.Items.Single().Id.Should().Be(extra.Last().Id);
        var empty = (await service.GetBoxesAsync(new(FarmingAreaId: a.AreaId, Page: 3, PageSize: 100))).Data!;
        empty.Items.Should().BeEmpty();
        empty.TotalCount.Should().Be(101);
    }

    [Fact]
    public async Task Slots_show_box_codes_in_order_to_the_right_people_only()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);
        var b = await Farm.AddAsync(db, "B");
        await Desk(db, a.ManagerId).PauseBoxAsync(a.RailId, a.Boxes[1], true, "đang lột");

        foreach (var viewer in new[] { a.FarmAdminId, a.ManagerId })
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
        await Desk(db, farm.FarmAdminId).StartNextAsync(farm.RailId);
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

    // 2026-11-30 23:43 (+07): chọn dãy là việc thiết lập của quản trị viên trại.
    [Fact]
    public async Task Rail_rows_are_listed_per_area_for_that_farm_administrator_only()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var b = await Farm.AddAsync(db, "B");

        var rows = await Desk(db, a.FarmAdminId).RowsAsync(a.AreaId);
        rows.Should().ContainSingle().Which.Code.Should().Be("DAY-A");

        (await Desk(db, a.AdminId).RowsAsync(a.AreaId)).Should().ContainSingle();
        await Forbidden(() => Desk(db, b.FarmAdminId).RowsAsync(a.AreaId));
        await Forbidden(() => Desk(db, a.ManagerId).RowsAsync(a.AreaId));
        await Forbidden(() => Desk(db, a.StaffId).RowsAsync(a.AreaId));
    }

    private static async Task Locked(Func<Task> act)
        => (await act.Should().ThrowAsync<AppException>()).Which.Message.Should().Be(RailDesk.LockedMessage);

    // 2026-11-30 23:47 (+07): quản trị hệ thống khóa khung thì trại không điều khiển, không chụp; lượt đang dở bị hủy.
    [Fact]
    public async Task A_disabled_rail_stops_work_until_the_platform_administrator_enables_it_again()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);
        await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[0]);
        await Desk(db, a.FarmAdminId).StartNextAsync(a.RailId);
        (await Desk(db, a.ManagerId).StatusAsync(a.RailId)).CurrentKind.Should().NotBeNull();

        await Forbidden(() => Desk(db, a.FarmAdminId).SetRailEnabledAsync(a.RailId, false));
        await Forbidden(() => Desk(db, a.ManagerId).SetRailEnabledAsync(a.RailId, false));
        await Desk(db, a.AdminId).SetRailEnabledAsync(a.RailId, false);

        var locked = await Desk(db, a.ManagerId).StatusAsync(a.RailId);
        locked.Enabled.Should().BeFalse();
        locked.CurrentKind.Should().BeNull();
        locked.Waiting.Should().Be(0);
        (await db.RailCaptureRuns.CountAsync(x => x.FinishedAt == null)).Should().Be(0);
        (await Desk(db, a.AdminId).PlatformListAsync()).Single().Enabled.Should().BeFalse();
        await Locked(() => Desk(db, a.FarmAdminId).HomeAsync(a.RailId));
        await Locked(() => Desk(db, a.FarmAdminId).JogAsync(a.RailId, "x", 10));
        await Locked(() => Desk(db, a.FarmAdminId).SetCaptureAsync(a.RailId, 20, 500, true, 1));
        await Locked(() => Desk(db, a.FarmAdminId).AddScheduleAsync(a.RailId, 480, "1111111"));
        await Locked(() => Desk(db, a.FarmAdminId).SetRowAsync(a.RailId, null));
        await Locked(() => Desk(db, a.FarmAdminId).EnsureSetupAsync(a.RailId));
        await Locked(() => Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[1]));
        await Desk(db, a.AdminId).RunRailAsync(a.RailId);
        (await db.RailCaptureRuns.CountAsync(x => x.FinishedAt == null)).Should().Be(0);
        (await Desk(db, a.AdminId).JobForDeviceAsync(a.DeviceCode)).Should().BeNull();

        await Desk(db, a.AdminId).SetRailEnabledAsync(a.RailId, true);

        (await Desk(db, a.ManagerId).StatusAsync(a.RailId)).Enabled.Should().BeTrue();
        await Desk(db, a.ManagerId).RequestCaptureAsync(a.RailId, a.Boxes[1]);
    }

    // 2026-11-30 23:47 (+07): thiết lập và chạy khung chỉ dành cho quản trị viên của đúng khu.
    [Fact]
    public async Task Only_the_farm_administrator_of_the_area_operates_the_rail()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var b = await Farm.AddAsync(db, "B");

        foreach (var outsider in new[] { a.AdminId, a.ManagerId, a.StaffId, b.FarmAdminId })
        {
            await Forbidden(() => Desk(db, outsider).HomeAsync(a.RailId));
            await Forbidden(() => Desk(db, outsider).SetZeroAsync(a.RailId));
            await Forbidden(() => Desk(db, outsider).JogAsync(a.RailId, "x", 10));
            await Forbidden(() => Desk(db, outsider).SetLimitsAsync(a.RailId, 500, 500));
            await Forbidden(() => Desk(db, outsider).SetCaptureAsync(a.RailId, 20, 500, true, 1));
            await Forbidden(() => Desk(db, outsider).AddScheduleAsync(a.RailId, 480, "1111111"));
            if (outsider != a.AdminId)
                await Forbidden(() => Desk(db, outsider).SetRowAsync(a.RailId, null));
        }
        await Desk(db, a.AdminId).SetRowAsync(a.RailId, null);
        // Yêu cầu chụp và tạm dừng hộp là việc của quản lý trại.
        await Forbidden(() => Desk(db, a.AdminId).RequestCaptureAsync(a.RailId, a.Boxes[0]));
        await ((Func<Task>)(() => Desk(db, a.FarmAdminId).RequestCaptureAsync(a.RailId, a.Boxes[0])))
            .Should().ThrowAsync<AppException>();
        (await db.RailCaptureRuns.CountAsync()).Should().Be(0);
    }

    // 2026-11-30 23:47 (+07): dãy của khung phải thuộc đúng khu và mỗi dãy một khung.
    [Fact]
    public async Task The_farm_administrator_picks_the_rail_row_inside_the_area()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var b = await Farm.AddAsync(db, "B");
        var row = await db.FarmingRows.SingleAsync(x => x.FarmingAreaId == a.AreaId);
        var foreign = await db.FarmingRows.SingleAsync(x => x.FarmingAreaId == b.AreaId);

        await Desk(db, a.FarmAdminId).SetRowAsync(a.RailId, row.Id);
        (await db.CameraRails.SingleAsync(x => x.Id == a.RailId)).FarmingRowId.Should().Be(row.Id);
        await ((Func<Task>)(() => Desk(db, a.FarmAdminId).SetRowAsync(a.RailId, foreign.Id)))
            .Should().ThrowAsync<AppException>().WithMessage("Dãy không thuộc khu này.");

        var device = new Device { DeviceCode = "RailCam-A2", FarmingAreaId = a.AreaId, DeviceType = "esp32" };
        db.Devices.Add(device);
        await db.SaveChangesAsync();
        var second = await Desk(db, a.AdminId).RegisterAsync(a.AreaId, device.Id, "RAY-A2");
        await ((Func<Task>)(() => Desk(db, a.FarmAdminId).SetRowAsync(second, row.Id)))
            .Should().ThrowAsync<AppException>().WithMessage("Dãy đã có khung ray khác.");

        await Desk(db, a.FarmAdminId).SetRowAsync(a.RailId, null);
        await Desk(db, a.FarmAdminId).SetRowAsync(second, row.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Saving_the_rail_row_syncs_its_slots_and_leaves_farm_inventory_in_place(bool alreadyAssigned)
    {
        await using var db = NewDb();
        var farm = await Farm.AddAsync(db, "A", boxes: 2);
        var oldRow = await db.FarmingRows.SingleAsync();
        var newRow = new FarmingRow { FarmingAreaId = farm.AreaId, Code = "DAY-B", Name = "B", TierCount = 3, ColumnCount = 2 };
        var newBoxes = Enumerable.Range(0, 6).Select(i => new Box
        {
            FarmingRowId = newRow.Id, Code = $"NEW-{i}", TierNumber = i / 2 + 1, ColumnNumber = i % 2 + 1
        }).ToArray();
        var oldBoxes = Enumerable.Range(0, 6).Select(i => new Box { FarmingRowId = oldRow.Id, Code = $"OLD-{i}" }).ToArray();
        var crab = new Crab { Status = CrabStatus.Alive, BoxId = farm.Boxes[0] };
        db.AddRange(newBoxes);
        db.AddRange(oldBoxes);
        db.AddRange(oldBoxes.Select((box, i) => new RailBoxSlot
        {
            CameraRailId = farm.RailId, BoxId = box.Id, Tier = i / 2 + 1, Column = i % 2
        }));
        db.AddRange(newRow, crab, new CrabBoxAllocation { CrabId = crab.Id, BoxId = farm.Boxes[0] });
        var rail = await db.CameraRails.SingleAsync();
        rail.FarmingRowId = alreadyAssigned ? newRow.Id : oldRow.Id;
        rail.TierCount = 4;
        rail.ColumnCount = 2;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var desk = Desk(db, farm.FarmAdminId);
        await desk.SetRowAsync(rail.Id, newRow.Id);
        var saved = await db.CameraRails.SingleAsync();
        saved.FarmingRowId.Should().Be(newRow.Id);
        (saved.TierCount, saved.ColumnCount).Should().Be((3, 2));
        saved.IsHomed.Should().BeFalse();
        saved.SchedulePaused.Should().BeTrue();
        (await desk.SlotsAsync(rail.Id)).Select(slot => slot.BoxId).Should().Equal(newBoxes.Select(box => box.Id));
        (await db.Boxes.CountAsync(box => box.FarmingRowId == oldRow.Id)).Should().Be(8);
        (await db.Crabs.SingleAsync()).BoxId.Should().Be(farm.Boxes[0]);
        (await db.CrabBoxAllocations.SingleAsync()).BoxId.Should().Be(farm.Boxes[0]);
        var ids = await db.RailBoxSlots.Select(slot => slot.Id).ToListAsync();

        await desk.SetRowAsync(rail.Id, newRow.Id);
        (await db.RailBoxSlots.Select(slot => slot.Id).ToListAsync()).Should().BeEquivalentTo(ids);
    }

    // 2026-11-30 23:47 (+07): hai trại đặt trùng mã khung được; trong một khu thì không.
    [Fact]
    public async Task Rail_codes_are_unique_inside_one_area_only()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A");
        var b = await Farm.AddAsync(db, "B");
        var inB = new Device { DeviceCode = "RailCam-B2", FarmingAreaId = b.AreaId, DeviceType = "esp32" };
        var inA = new Device { DeviceCode = "RailCam-A3", FarmingAreaId = a.AreaId, DeviceType = "esp32" };
        db.Devices.AddRange(inB, inA);
        await db.SaveChangesAsync();

        await Desk(db, a.AdminId).RegisterAsync(b.AreaId, inB.Id, "RAY-A");
        await ((Func<Task>)(() => Desk(db, a.AdminId).RegisterAsync(a.AreaId, inA.Id, "RAY-A")))
            .Should().ThrowAsync<AppException>().WithMessage("Khu này đã có khung ray mang mã đó.");
    }

    // 2026-11-30 23:47 (+07): ảnh khung ray: quản lý trại xem; nhân viên chỉ xem hộp đang được giao; quản trị viên trại không xem.
    [Fact]
    public async Task Rail_pictures_open_for_the_manager_and_for_staff_assigned_to_that_box()
    {
        await using var db = NewDb();
        var a = await Farm.AddAsync(db, "A", boxes: 2);
        var picture = new MediaAsset
        {
            Category = "image", BoxId = a.Boxes[0], FileName = "r.jpg", StorageKey = "r.jpg",
            Notes = RailDesk.RunMark(Guid.NewGuid())
        };
        var ordinary = new MediaAsset { Category = "image", BoxId = a.Boxes[0], FileName = "o.jpg", StorageKey = "o.jpg" };
        db.MediaAssets.AddRange(picture, ordinary);
        await db.SaveChangesAsync();
        Task<bool> Sees(Guid user, MediaAsset asset)
            => new MediaAssetAreaGuard(new UnitOfWork(db), new FixedUser(user))
                .CanAccessAsync(asset, CancellationToken.None);

        (await Sees(a.ManagerId, picture)).Should().BeTrue();
        // 2026-12-03 17:45 (+07): quản trị viên trại (chủ khu) xem được ảnh khung ray trong khu của mình.
        (await Sees(a.FarmAdminId, picture)).Should().BeTrue();
        (await Sees(a.FarmAdminId, ordinary)).Should().BeTrue();
        (await Sees(a.AdminId, picture)).Should().BeFalse();
        (await Sees(a.StaffId, picture)).Should().BeFalse();

        // 2026-12-01 10:07 (+07): quyền xem theo việc kiểm tra hộp, không theo việc thu.
        var harvest = new HarvestAssignment
        {
            DisplayName = "Thu hoạch cua – nhiệm vụ test", AssignmentCode = "VT-1", FarmingAreaId = a.AreaId, AssignedByUserId = a.ManagerId,
            AssignedToUserId = a.StaffId, Status = HarvestAssignmentStatus.InProgress
        };
        db.HarvestAssignments.Add(harvest);
        db.HarvestAssignmentLines.Add(new HarvestAssignmentLine
        {
            HarvestAssignmentId = harvest.Id, CrabId = Guid.NewGuid(), BoxId = a.Boxes[0]
        });
        await db.SaveChangesAsync();
        (await Sees(a.StaffId, picture)).Should().BeFalse();

        var task = new BoxInspectionAssignment
        {
            FarmingAreaId = a.AreaId, BoxId = a.Boxes[1], AssignedByUserId = a.ManagerId,
            AssignedToUserId = a.StaffId, DueAt = DateTime.UtcNow.AddHours(-1), Instructions = "Xem hộp"
        };
        db.BoxInspectionAssignments.Add(task);
        await db.SaveChangesAsync();
        (await Sees(a.StaffId, picture)).Should().BeFalse();

        // Quá hạn mà chưa xong thì vẫn đang được giao.
        task.BoxId = a.Boxes[0];
        await db.SaveChangesAsync();
        (await Sees(a.StaffId, picture)).Should().BeTrue();

        task.Status = BoxInspectionStatus.Completed;
        await db.SaveChangesAsync();
        (await Sees(a.StaffId, picture)).Should().BeFalse();

        task.Status = BoxInspectionStatus.Cancelled;
        await db.SaveChangesAsync();
        (await Sees(a.StaffId, picture)).Should().BeFalse();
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
            manager.OwningFarmAdministratorId = farmAdmin.Id;

            var staff = Person(UserRole.FarmStaff, "nv-" + mark);
            staff.OwningFarmAdministratorId = farmAdmin.Id;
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
            await Desk(db, farmAdmin.Id).SetLimitsAsync(railId, 800, 600);
            for (var i = 0; i < boxRows.Count; i++)
            {
                await Desk(db, farmAdmin.Id).AssignSlotAsync(railId, boxRows[i].Id, 0, i);
                await Desk(db, farmAdmin.Id).ConfirmStopAsync(railId, boxRows[i].Id, 100 + i * 40, 100);
            }
            // 2026-11-29 20:15 (+07): đặt thẳng trạng thái đã về gốc, không sinh lượt chạy.
            var homedRail = await db.CameraRails.SingleAsync(x => x.Id == railId);
            homedRail.IsHomed = true;
            homedRail.LastHomedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await Desk(db, farmAdmin.Id).ResumeAsync(railId);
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
