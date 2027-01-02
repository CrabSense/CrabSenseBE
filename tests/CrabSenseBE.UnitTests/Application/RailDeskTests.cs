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

public class RailDeskTests
{
    [Fact]
    public async Task Limits_and_capture_round_trip_and_staff_is_rejected()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-A01", Name = "Nha 1" };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-A01", Name = "Day 1" };
        var box = new Box { FarmingRowId = row.Id, Code = "B-01" };
        var device = new Device { DeviceCode = "RailCam-01", FarmingAreaId = area.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht");
        var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt");
        area.Administrators.Add(farmAdmin);
        var manager = Person(UserRole.FarmManager, "qlt");
        var staff = Person(UserRole.FarmStaff, "nv");

        manager.OwningFarmAdministratorId = farmAdmin.Id;
        staff.OwningFarmAdministratorId = farmAdmin.Id;

        db.AddRange(
            area,
            row,
            box,
            device,
            admin,
            farmAdmin,
            manager,
            staff);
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

        var railId = await Desk(db, admin.Id).RegisterAsync(area.Id, device.Id, "RAY-01");
        await Desk(db, farmAdmin.Id).SetLimitsAsync(railId, 800, 600);
        await Desk(db, farmAdmin.Id).AssignSlotAsync(railId, box.Id, 0, 0);
        await Desk(db, farmAdmin.Id).ConfirmStopAsync(railId, box.Id, 100, 100);
        await Desk(db, manager.Id).RequestCaptureAsync(railId, box.Id);

        var status = await Desk(db, manager.Id).StatusAsync(railId);
        // 2026-12-01 20:03 (+07): áp dụng vùng khi chưa có điểm nào ngoài vùng thì không dừng lịch.
        status.SchedulePaused.Should().BeFalse();
        status.MaxX.Should().Be(800);
        status.Waiting.Should().Be(1);
        (await db.RailBoxSlots.SingleAsync()).StopStatus.Should().Be("valid");
        (await db.OperationLogs.CountAsync(x => x.EntityId == railId)).Should().BeGreaterThan(0);

        var act = () => Desk(db, staff.Id).RequestCaptureAsync(railId, box.Id);
        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.Message.Should().Be("BR-83");
        (await Desk(db, staff.Id).Awaiting(d => d.StatusAsync(railId)).Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);
        // 2026-11-30 23:43 (+07): quản trị hệ thống không xem trạng thái khung của trại; quản trị viên trại thì xem được.
        (await Desk(db, admin.Id).Awaiting(d => d.StatusAsync(railId)).Should().ThrowAsync<AppException>())
            .Which.StatusCode.Should().Be(403);
        (await Desk(db, farmAdmin.Id).StatusAsync(railId)).Id.Should().Be(railId);
        // 2026-11-29 19:48 (+07): quản lý trại nay đọc được danh sách khung của khu mình.
        (await Desk(db, manager.Id).ListAsync()).Should().ContainSingle(x => x.Id == railId);
        await Desk(db, farmAdmin.Id).SetLayoutAsync(railId, 3, 2);
        await Desk(db, farmAdmin.Id).SetLayoutAsync(railId, 10, 12);
        (await db.CameraRails.SingleAsync(x => x.Id == railId)).TierCount.Should().Be(10);
        await Desk(db, farmAdmin.Id).Awaiting(d => d.SetLayoutAsync(railId, 0, 2))
            .Should().ThrowAsync<AppException>().WithMessage("BR-75");
        (await db.OperationLogs.AnyAsync(x => x.EntityId == railId && x.Details!.Contains("=>"))).Should().BeTrue();
    }

    // 2026-12-03 15:45 (+07): mạch ray hỏi việc hoặc báo cáo thì chuyển Online, Bảo trì giữ nguyên.
    [Fact]
    public async Task Board_polling_and_reporting_mark_the_controller_online_but_keep_maintenance()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-A01", Name = "Nha 1" };
        var device = new Device { DeviceCode = "RailCam-01", FarmingAreaId = area.Id, DeviceType = "esp32", Status = DeviceStatus.Offline };
        var admin = Person(UserRole.SystemAdministrator, "qtht");
        db.AddRange(area, device, admin);
        await db.SaveChangesAsync();
        await Desk(db, admin.Id).RegisterAsync(area.Id, device.Id, "RAY-01");

        device.Status = DeviceStatus.Offline;
        device.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await Desk(db, admin.Id).JobForDeviceAsync("RailCam-01");
        (await db.Devices.SingleAsync()).Status.Should().Be(DeviceStatus.Online);

        device.Status = DeviceStatus.Offline;
        await db.SaveChangesAsync();
        await Desk(db, admin.Id).ReportAsync(new RailReport("RailCam-01", "position", X: 1, Z: 1));
        (await db.Devices.SingleAsync()).Status.Should().Be(DeviceStatus.Online);

        device.Status = DeviceStatus.Maintenance;
        await db.SaveChangesAsync();
        await Desk(db, admin.Id).JobForDeviceAsync("RailCam-01");
        (await db.Devices.SingleAsync()).Status.Should().Be(DeviceStatus.Maintenance);
    }

    // 2026-11-29 20:57 (+07): hai lần chạy tay liên tiếp phải có mốc khác nhau.
    [Fact]
    public async Task Each_manual_move_gets_its_own_issue_stamp()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-A01", Name = "Nha 1" };
        var device = new Device { DeviceCode = "RailCam-01", FarmingAreaId = area.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht");
        var owner = Person(UserRole.FarmAdministrator, "qtvt");
        area.Administrators.Add(owner);
        db.AddRange(area, device, admin, owner);
        await db.SaveChangesAsync();

        var railId = await Desk(db, admin.Id).RegisterAsync(area.Id, device.Id, "RAY-01");
        var desk = Desk(db, owner.Id);
        await EnableNcAsync(db, railId);
        await desk.SetLimitsAsync(railId, 800, 600);

        await desk.JogAsync(railId, "x", 10);
        var first = await desk.JobForDeviceAsync("RailCam-01");
        var again = await desk.JobForDeviceAsync("RailCam-01");
        first!.IssuedAt.Should().NotBeNull();
        again!.IssuedAt.Should().Be(first.IssuedAt);

        await desk.ReportAsync(new RailReport("RailCam-01", "moved", X: 10, Z: 0));
        (await desk.JobForDeviceAsync("RailCam-01")).Should().BeNull();
        await Task.Delay(5);
        await desk.JogAsync(railId, "x", 10);
        var second = await desk.JobForDeviceAsync("RailCam-01");
        second!.IssuedAt.Should().NotBe(first.IssuedAt);
    }

    [Fact]
    public async Task Immediate_request_runs_before_the_schedule()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-A02", Name = "Nha 2" };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-A02", Name = "Day 2" };
        var box = new Box { FarmingRowId = row.Id, Code = "B-02" };
        var device = new Device { DeviceCode = "RailCam-02", FarmingAreaId = area.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht2");
        var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt2");
        area.Administrators.Add(farmAdmin);
        var manager = Person(UserRole.FarmManager, "qlt2");
        manager.OwningFarmAdministratorId = farmAdmin.Id;
        db.AddRange(area, row, box, device, admin, farmAdmin, manager);
        db.FarmManagerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });
        await db.SaveChangesAsync();

        var railId = await Desk(db, admin.Id).RegisterAsync(area.Id, device.Id, "RAY-02");
        await EnableNcAsync(db, railId);
        await Desk(db, farmAdmin.Id).SetLimitsAsync(railId, 800, 600);
        await Desk(db, farmAdmin.Id).AssignSlotAsync(railId, box.Id, 0, 0);
        await Desk(db, farmAdmin.Id).ConfirmStopAsync(railId, box.Id, 100, 100);
        await PutHome(db, railId);
        await Desk(db, farmAdmin.Id).ResumeAsync(railId);
        await Desk(db, manager.Id).RequestCaptureAsync(railId, box.Id);

        var moving = await Desk(db, farmAdmin.Id).StartNextAsync(railId);
        moving.CurrentKind.Should().Be("immediate");
        await Desk(db, farmAdmin.Id).MarkStoppedAsync(railId);
        await Desk(db, farmAdmin.Id).AcceptImageAsync(railId, box.Id);
        (await db.RailCaptureRequests.SingleAsync()).Status.Should().Be("done");
        var idle = await Desk(db, farmAdmin.Id).StartNextAsync(railId);
        idle.CurrentKind.Should().BeNull();
        (await db.RailCaptureRuns.SingleAsync()).Phase.Should().Be("done");
    }

    [Fact]
    public async Task Schedule_outside_the_window_does_not_start_the_round()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-A03", Name = "Nha 3" };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-A03", Name = "Day 3" };
        var box = new Box { FarmingRowId = row.Id, Code = "B-03" };
        var device = new Device { DeviceCode = "RailCam-03", FarmingAreaId = area.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht3");
        var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt3");
        area.Administrators.Add(farmAdmin);
        var manager = Person(UserRole.FarmManager, "qlt3");
        manager.OwningFarmAdministratorId = farmAdmin.Id;
        db.AddRange(area, row, box, device, admin, farmAdmin, manager);
        db.FarmManagerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });
        await db.SaveChangesAsync();

        var railId = await Desk(db, admin.Id).RegisterAsync(area.Id, device.Id, "RAY-03");
        await EnableNcAsync(db, railId);
        await Desk(db, farmAdmin.Id).SetLimitsAsync(railId, 800, 600);
        await Desk(db, farmAdmin.Id).AssignSlotAsync(railId, box.Id, 0, 0);
        await Desk(db, farmAdmin.Id).ConfirmStopAsync(railId, box.Id, 100, 100);
        await PutHome(db, railId);
        await Desk(db, farmAdmin.Id).ResumeAsync(railId);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, FarmZone());
        var later = (local.Hour * 60 + local.Minute + 30) % 1440;
        await Desk(db, farmAdmin.Id).AddScheduleAsync(railId, later, "1111111");
        await Desk(db, manager.Id).RequestCaptureAsync(railId, box.Id);

        var moving = await Desk(db, farmAdmin.Id).StartNextAsync(railId);
        moving.CurrentKind.Should().Be("immediate");
        await Desk(db, farmAdmin.Id).MarkStoppedAsync(railId);
        await Desk(db, farmAdmin.Id).AcceptImageAsync(railId, box.Id, null);
        var idle = await Desk(db, farmAdmin.Id).StartNextAsync(railId);
        idle.CurrentKind.Should().BeNull();
        (await db.RailCaptureRuns.SingleAsync()).Phase.Should().Be("done");
        (await Desk(db, admin.Id).JobForDeviceAsync(device.DeviceCode)).Should().BeNull();

        var scheduleId = (await db.RailCaptureSchedules.SingleAsync()).Id;
        await Desk(db, farmAdmin.Id).UpdateScheduleAsync(railId, scheduleId, later, "0111111", false);
        await Desk(db, farmAdmin.Id).DeleteScheduleAsync(railId, scheduleId);
        (await Desk(db, farmAdmin.Id).StartNextAsync(railId)).CurrentKind.Should().BeNull();
        await Desk(db, farmAdmin.Id).RunDueAsync();
        (await Desk(db, farmAdmin.Id).StatusAsync(railId)).CurrentKind.Should().BeNull();
        var openMinute = local.Hour * 60 + local.Minute;
        await Desk(db, farmAdmin.Id).AddScheduleAsync(railId, openMinute, "1111111");
        await Desk(db, farmAdmin.Id).JogAsync(railId, "x", 20);
        var jog = await Desk(db, admin.Id).JobForDeviceAsync(device.DeviceCode);
        jog!.Axis.Should().Be("x");
        jog.Distance.Should().Be(20);
        await Desk(db, farmAdmin.Id).CancelAsync(railId);
        await Desk(db, farmAdmin.Id).SetCaptureAsync(railId, 40, 300, false, 0);
        await Desk(db, farmAdmin.Id).RunDueAsync();
        (await Desk(db, farmAdmin.Id).StatusAsync(railId)).CurrentKind.Should().Be("scheduled");
        (await Desk(db, admin.Id).JobForDeviceAsync(device.DeviceCode))!.Phase.Should().Be("received");
        var leasedRail = await db.CameraRails.SingleAsync();
        leasedRail.CurrentLeasedAt = DateTime.UtcNow.AddMinutes(-6);
        var openRun = await db.RailCaptureRuns.SingleAsync(x => x.FinishedAt == null);
        openRun.StartedAt = DateTime.UtcNow.AddMinutes(-6);
        await db.SaveChangesAsync();
        (await Desk(db, admin.Id).JobForDeviceAsync(device.DeviceCode))!.Phase.Should().Be("received");
        await Desk(db, farmAdmin.Id).RunDueAsync();
        var expired = await db.CameraRails.SingleAsync();
        expired.CurrentKind.Should().BeNull();
        expired.IsHomed.Should().BeFalse();
        (await db.RailCaptureRuns.SingleAsync(x => x.Kind == "scheduled")).Phase.Should().Be("unknown");
        (await db.Alerts.CountAsync(a => a.IncidentType == "capture_gap")).Should().Be(0);
    }

    // 2026-12-03 17:50 (+07): xong vòng chụp theo lịch thì camera về (0, 0), một lần, không chụp lại vòng.
    [Fact]
    public async Task Finished_schedule_round_returns_the_camera_to_the_origin_once()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-A09", Name = "Nha 9" };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-A09", Name = "Day 9" };
        var box = new Box { FarmingRowId = row.Id, Code = "B-09" };
        var device = new Device { DeviceCode = "RailCam-09", FarmingAreaId = area.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht9");
        var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt9");
        area.Administrators.Add(farmAdmin);
        db.AddRange(area, row, box, device, admin, farmAdmin);
        await db.SaveChangesAsync();

        var railId = await Desk(db, admin.Id).RegisterAsync(area.Id, device.Id, "RAY-09");
        await EnableNcAsync(db, railId);
        await Desk(db, farmAdmin.Id).SetLimitsAsync(railId, 800, 600);
        await Desk(db, farmAdmin.Id).AssignSlotAsync(railId, box.Id, 0, 0);
        await Desk(db, farmAdmin.Id).ConfirmStopAsync(railId, box.Id, 100, 100);
        await PutHome(db, railId);
        await Desk(db, farmAdmin.Id).ResumeAsync(railId);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, FarmZone());
        await Desk(db, farmAdmin.Id).AddScheduleAsync(railId, local.Hour * 60 + local.Minute, "1111111");

        (await Desk(db, farmAdmin.Id).StartNextAsync(railId)).CurrentKind.Should().Be("scheduled");
        await Desk(db, farmAdmin.Id).MarkStoppedAsync(railId);
        await Desk(db, farmAdmin.Id).AcceptImageAsync(railId, box.Id, null);

        var back = await Desk(db, farmAdmin.Id).StartNextAsync(railId);
        back.CurrentKind.Should().Be("home");
        var rail = await db.CameraRails.SingleAsync();
        var roundOrigin = rail.LastHomedAt;
        var job = await Desk(db, admin.Id).JobForDeviceAsync(device.DeviceCode);
        job!.Kind.Should().Be("home");
        job.X.Should().BeNull();
        job.Z.Should().BeNull();

        await Desk(db, farmAdmin.Id).ReportAsync(new RailReport(device.DeviceCode, "homed", RunId: job.RunId, X: 0, Z: 0));
        rail.LastHomedAt.Should().Be(roundOrigin);
        var idle = await Desk(db, farmAdmin.Id).StartNextAsync(railId);
        idle.CurrentKind.Should().BeNull();
        (await db.RailCaptureRuns.CountAsync(x => x.Kind == "scheduled")).Should().Be(1);
        (await db.RailCaptureRuns.CountAsync(x => x.Kind == "home" && x.Phase == "done")).Should().Be(1);
    }

    // 2026-11-29 20:15 (+07): đặt thẳng trạng thái đã về gốc, không sinh lượt chạy.
    private static async Task PutHome(AppDbContext db, Guid railId)
    {
        var rail = await db.CameraRails.SingleAsync(x => x.Id == railId);
        rail.IsHomed = true;
        rail.LastHomedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private static TimeZoneInfo FarmZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
        }
    }

    private static RailDesk Desk(AppDbContext db, Guid userId)
        => new(new UnitOfWork(db), new FixedUser(userId));

    private static AppUser Person(UserRole role, string name) => new()
    {
        Username = name,
        Email = name + "@trang.local",
        PasswordHash = "x",
        FullName = name,
        Role = role,
        IsActive = true
    };

    // 2026-12-01 10:25 (+07): đăng ký chỉ bằng mã bộ mạch; một mạch gồm cả camera và TMC2209.
    [Fact]
    public async Task Registering_with_a_board_code_creates_or_reuses_the_device()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-A05", Name = "Nha 5" };
        var other = new FarmingArea { Code = "AREA-A06", Name = "Nha 6" };
        var spare = new Device { DeviceCode = "RailCam-Spare", DeviceType = "esp32" };
        var elsewhere = new Device { DeviceCode = "RailCam-Other", FarmingAreaId = other.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht5");
        db.AddRange(area, other, spare, elsewhere, admin);
        await db.SaveChangesAsync();
        var desk = Desk(db, admin.Id);

        var first = await desk.RegisterAsync(area.Id, null, "RAY-A", controllerCode: " RailCam-New ");
        var created = await db.Devices.SingleAsync(x => x.DeviceCode == "RailCam-New");
        created.FarmingAreaId.Should().Be(area.Id);
        (await db.CameraRails.SingleAsync(x => x.Id == first)).ControllerDeviceId.Should().Be(created.Id);

        // Mã đã có mà chưa thuộc khu nào thì dùng lại và nhận khu này, không phân biệt hoa thường.
        var second = await desk.RegisterAsync(area.Id, null, "RAY-B", controllerCode: "railcam-spare");
        (await db.CameraRails.SingleAsync(x => x.Id == second)).ControllerDeviceId.Should().Be(spare.Id);
        (await db.Devices.SingleAsync(x => x.Id == spare.Id)).FarmingAreaId.Should().Be(area.Id);
        (await db.Devices.CountAsync()).Should().Be(3);

        await desk.Awaiting(d => d.RegisterAsync(area.Id, null, "RAY-C", controllerCode: "RailCam-Other"))
            .Should().ThrowAsync<AppException>().WithMessage("Bộ điều khiển không thuộc khu này.");
        await desk.Awaiting(d => d.RegisterAsync(area.Id, null, "RAY-C", controllerCode: "RailCam-New"))
            .Should().ThrowAsync<AppException>().WithMessage("Bộ điều khiển đã gắn khung ray khác.");
        await desk.Awaiting(d => d.RegisterAsync(area.Id, null, "RAY-C", controllerCode: "Mạch số 1"))
            .Should().ThrowAsync<AppException>();
        await desk.Awaiting(d => d.RegisterAsync(area.Id, null, "RAY-C"))
            .Should().ThrowAsync<AppException>().WithMessage("Nhập mã bộ mạch.");
        (await db.CameraRails.CountAsync()).Should().Be(2);

        // Đổi sang mạch khác khi sửa khung: mạch mới được tạo.
        await desk.UpdateRailAsync(first, null, "RAY-A", null, null, controllerCode: "RailCam-Swap");
        var swapped = await db.Devices.SingleAsync(x => x.DeviceCode == "RailCam-Swap");
        (await db.CameraRails.SingleAsync(x => x.Id == first)).ControllerDeviceId.Should().Be(swapped.Id);
    }

    [Fact]
    public async Task Idle_rail_locks_and_releases_its_board_without_losing_capture_history()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-RAIL", Name = "Khu ray" };
        var kiosk = new FarmKiosk { Code = "KIOSK-TEST", FarmingAreaId = area.Id };
        var board = new Device { DeviceCode = "RailCam-8546", FarmingAreaId = area.Id, KioskId = kiosk.Id };
        var rail = new CameraRail { FarmingAreaId = area.Id, Code = "RAY-CU", ControllerDeviceId = board.Id,
            CameraDeviceId = board.Id, KioskId = kiosk.Id, IsHomed = true };
        var capture = new RailCaptureRun { CameraRailId = rail.Id, Phase = "captured", FinishedAt = DateTime.UtcNow };
        var admin = Person(UserRole.SystemAdministrator, "qtht-detach");
        db.AddRange(area, kiosk, board, rail, capture, admin);
        await db.SaveChangesAsync();
        var desk = Desk(db, admin.Id);

        rail.CurrentKind = "capture";
        await db.SaveChangesAsync();
        await desk.Awaiting(d => d.DetachControllerAsync(rail.Id, board.Id)).Should().ThrowAsync<AppException>()
            .WithMessage("Khung đang chạy tác vụ. Đợi tác vụ kết thúc trước khi gỡ bộ mạch.");
        rail.IsEnabled.Should().BeTrue();
        rail.ControllerDeviceId.Should().Be(board.Id);
        rail.CurrentKind = null;
        await db.SaveChangesAsync();
        await desk.Awaiting(d => d.DetachControllerAsync(rail.Id, Guid.NewGuid())).Should().ThrowAsync<AppException>();
        await desk.DetachControllerAsync(rail.Id, board.Id);

        rail.IsEnabled.Should().BeFalse();
        rail.ControllerDeviceId.Should().BeNull();
        rail.CameraDeviceId.Should().BeNull();
        rail.KioskId.Should().BeNull();
        rail.IsHomed.Should().BeFalse();
        board.KioskId.Should().Be(kiosk.Id);
        (await desk.PlatformListAsync()).Single().ControllerCode.Should().BeEmpty();
        await desk.Awaiting(d => d.SetRailEnabledAsync(rail.Id, true)).Should().ThrowAsync<AppException>()
            .WithMessage("Gắn bộ mạch trước khi cho dùng khung.");

        var next = await desk.RegisterAsync(area.Id, board.Id, "RAY-MOI", kiosk.Id);
        (await db.CameraRails.SingleAsync(x => x.Id == next)).ControllerDeviceId.Should().Be(board.Id);
        (await db.RailCaptureRuns.SingleAsync(x => x.Id == capture.Id)).CameraRailId.Should().Be(rail.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Platform_changes_area_and_board_without_transferring_old_capture_history(bool withCapture)
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var sourceArea = new FarmingArea { Code = "AREA-OLD", Name = "Khu cũ" };
        var targetArea = new FarmingArea { Code = "AREA-NEW", Name = "Khu mới" };
        var sourceBoard = new Device { DeviceCode = "RailCam-OLD", FarmingAreaId = sourceArea.Id };
        var targetBoard = new Device { DeviceCode = "RailCam-NEW", FarmingAreaId = targetArea.Id };
        var targetKiosk = new FarmKiosk { Code = "KIOSK-NEW", FarmingAreaId = targetArea.Id };
        var rail = new CameraRail { Code = "RAY-A", FarmingAreaId = sourceArea.Id, ControllerDeviceId = sourceBoard.Id };
        var admin = Person(UserRole.SystemAdministrator, "qtht-rail-move");
        db.AddRange(sourceArea, targetArea, sourceBoard, targetBoard, targetKiosk, rail, admin);
        var capture = new RailCaptureRun { CameraRailId = rail.Id, Phase = "captured", FinishedAt = DateTime.UtcNow };
        if (withCapture)
            db.Add(capture);
        await db.SaveChangesAsync();
        var desk = Desk(db, admin.Id);

        await desk.Awaiting(d => d.UpdateRailAsync(rail.Id, targetBoard.Id, rail.Code, targetKiosk.Id, null,
            farmingAreaId: targetArea.Id)).Should().ThrowAsync<AppException>()
            .WithMessage("Khóa khung và đợi khung dừng trước khi đổi khu.");
        await desk.SetRailEnabledAsync(rail.Id, false);
        await desk.Awaiting(d => d.UpdateRailAsync(rail.Id, sourceBoard.Id, rail.Code, targetKiosk.Id, null,
            farmingAreaId: targetArea.Id)).Should().ThrowAsync<AppException>().WithMessage("*bộ mạch thuộc khu mới*");

        await desk.Awaiting(d => d.UpdateRailAsync(rail.Id, targetBoard.Id, rail.Code, targetKiosk.Id, null,
            farmingAreaId: targetArea.Id)).Should().ThrowAsync<AppException>().WithMessage("*gắn bộ mạch vào đúng Kiosk*");
        targetBoard.KioskId = targetKiosk.Id;
        await db.SaveChangesAsync();

        var movedId = await desk.UpdateRailAsync(rail.Id, targetBoard.Id, rail.Code, targetKiosk.Id, null,
            farmingAreaId: targetArea.Id);
        var moved = await db.CameraRails.SingleAsync(x => x.Id == movedId);
        moved.FarmingAreaId.Should().Be(targetArea.Id);
        moved.ControllerDeviceId.Should().Be(targetBoard.Id);
        moved.KioskId.Should().Be(targetKiosk.Id);
        moved.IsEnabled.Should().BeFalse();
        sourceBoard.FarmingAreaId.Should().Be(sourceArea.Id);
        if (withCapture)
        {
            movedId.Should().NotBe(rail.Id);
            rail.FarmingAreaId.Should().Be(sourceArea.Id);
            rail.ControllerDeviceId.Should().BeNull();
            (await db.RailCaptureRuns.SingleAsync()).CameraRailId.Should().Be(rail.Id);
        }
        else
        {
            movedId.Should().Be(rail.Id);
        }
    }

    // 2026-12-01 10:39 (+07): quản trị viên trại chọn khu mà khung chạy.
    [Fact]
    public async Task Farm_administrator_moves_an_empty_idle_rail_between_own_areas()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var first = new FarmingArea { Code = "AREA-M1", Name = "Nha 1" };
        var second = new FarmingArea { Code = "AREA-M2", Name = "Nha 2" };
        var foreign = new FarmingArea { Code = "AREA-M3", Name = "Nha 3" };
        var row = new FarmingRow { FarmingAreaId = first.Id, Code = "DAY-M1", Name = "Day 1" };
        var box = new Box { FarmingRowId = row.Id, Code = "M-01" };
        var oldKiosk = new FarmKiosk { Code = "K-M1", FarmingAreaId = first.Id };
        var newKiosk = new FarmKiosk { Code = "K-M2", FarmingAreaId = second.Id };
        var admin = Person(UserRole.SystemAdministrator, "qtht-m");
        var owner = Person(UserRole.FarmAdministrator, "qtvt-m");
        first.Administrators.Add(owner);
        second.Administrators.Add(owner);
        db.AddRange(first, second, foreign, row, box, oldKiosk, newKiosk, admin, owner);
        await db.SaveChangesAsync();
        var platform = Desk(db, admin.Id);
        var desk = Desk(db, owner.Id);
        var railId = await platform.RegisterAsync(
            first.Id, null, "RAY-M", oldKiosk.Id, controllerCode: "RailCam-Move");
        await EnableNcAsync(db, railId);
        await desk.SetRowAsync(railId, row.Id);
        await desk.SetLimitsAsync(railId, 800, 600);
        await desk.AssignSlotAsync(railId, box.Id, 0, 0);

        await desk.Awaiting(d => d.SetAreaAsync(railId, second.Id)).Should().ThrowAsync<AppException>()
            .WithMessage("Gỡ hết hộp khỏi ô trước khi chuyển khung sang khu khác.");
        await desk.RemoveSlotAsync(railId, box.Id);
        await desk.Awaiting(d => d.SetAreaAsync(railId, foreign.Id)).Should().ThrowAsync<AppException>();
        await platform.Awaiting(d => d.SetAreaAsync(railId, second.Id)).Should().ThrowAsync<AppException>();

        // A rack now needs a fresh, approved connection before it can start homing.
        var controller = await db.Devices.SingleAsync(x => x.DeviceCode == "RailCam-Move");
        controller.KioskId = oldKiosk.Id;
        controller.MacAddress = "AA:BB:CC:DD:EE:01";
        controller.Status = DeviceStatus.Online;
        controller.EdgeState = "Approved";
        oldKiosk.Status = "Online";
        controller.LastSeenAt = oldKiosk.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await desk.HomeAsync(railId);
        await desk.Awaiting(d => d.SetAreaAsync(railId, second.Id)).Should().ThrowAsync<AppException>()
            .WithMessage("BR-78");
        await desk.CancelAsync(railId);

        await desk.SetAreaAsync(railId, second.Id);

        var rail = await db.CameraRails.SingleAsync(x => x.Id == railId);
        rail.FarmingAreaId.Should().Be(second.Id);
        rail.FarmingRowId.Should().BeNull();
        rail.KioskId.Should().Be(newKiosk.Id);
        rail.IsHomed.Should().BeFalse();
        (await db.Devices.SingleAsync(x => x.Id == rail.ControllerDeviceId)).FarmingAreaId.Should().Be(second.Id);
    }

    [Fact]
    public async Task Register_stores_frame_width_and_height()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var area = new FarmingArea { Code = "AREA-SZ", Name = "Nha SZ" };
        // 2026-12-02 20:45 (+07): trả việc đăng ký khung về Quản trị hệ thống; Quản trị viên trại không đăng ký được.
        var admin = Person(UserRole.FarmAdministrator, "qtvt-sz");
        area.Administrators.Add(admin);
        var system = Person(UserRole.SystemAdministrator, "qtht-sz");
        db.AddRange(area, admin, system);
        await db.SaveChangesAsync();
        var desk = Desk(db, system.Id);
        var railId = await desk.RegisterAsync(area.Id, null, "RAY-SZ", controllerCode: "RailCam-SZ",
            maxX: 820, maxZ: 800);
        var rail = await db.CameraRails.SingleAsync(x => x.Id == railId);
        rail.MaxXmm.Should().Be(820);
        rail.MaxZmm.Should().Be(800);
        (await desk.PlatformListAsync()).Single().MaxX.Should().Be(820);
        await desk.Awaiting(d => d.RegisterAsync(area.Id, null, "RAY-BAD", controllerCode: "RailCam-BAD",
            maxX: 10, maxZ: 800)).Should().ThrowAsync<AppException>().WithMessage("BR-75");
    }

    private static async Task EnableNcAsync(AppDbContext db, Guid railId)
    {
        var rail = await db.CameraRails.SingleAsync(x => x.Id == railId);
        rail.LimitsEnabled = true;
        rail.LimitOpen = 0;
        await db.SaveChangesAsync();
    }

    private sealed class FixedUser(Guid userId) : ICurrentUserService
    {
        public Guid UserId => userId;
        public bool IsAuthenticated => true;
    }
}
