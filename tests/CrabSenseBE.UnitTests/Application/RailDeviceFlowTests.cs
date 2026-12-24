using CrabSenseBE.Application.Common;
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

// 2026-11-29 20:15 (+07): luồng giữa máy chủ và thiết bị tại trại, và các luật cấu hình còn thiếu.
public class RailDeviceFlowTests
{
    [Fact]
    public async Task Reconnected_idle_controller_syncs_position_but_cannot_overwrite_an_active_job()
    {
        var farm = await Farm.CreateAsync("position-sync", homed: true);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "position_sync", X: 25, Z: 35));
        var rail = await farm.Rail();
        rail.PositionXmm.Should().Be(25);
        rail.PositionZmm.Should().Be(35);

        await farm.FarmAdmin.JogAsync(farm.RailId, "x", 5);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "position_sync", X: 99, Z: 99));
        rail = await farm.Rail();
        rail.PositionXmm.Should().Be(25);
        rail.PositionZmm.Should().Be(35);
    }

    [Fact]
    public async Task Motion_allows_manual_jog_with_nc_off_and_home_when_a_switch_is_open()
    {
        var farm = await Farm.CreateAsync("motion-nc", homed: true);
        var rail = await farm.Rail();
        rail.LimitsEnabled = false;
        await farm.Db.SaveChangesAsync();

        await farm.FarmAdmin.JogAsync(farm.RailId, "x", 5);
        (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!.Kind.Should().Be("manual");

        var protectedFarm = await Farm.CreateAsync("motion-nc-open", homed: true);
        var protectedRail = await protectedFarm.Rail();
        protectedRail.LimitsEnabled = true;
        protectedRail.LimitOpen = 2;
        await protectedFarm.Db.SaveChangesAsync();
        await protectedFarm.FarmAdmin.HomeAsync(protectedFarm.RailId);
        (await protectedFarm.Rail()).CurrentKind.Should().Be("home");
        (await protectedFarm.Device.JobForDeviceAsync(protectedFarm.DeviceCode))!.Kind.Should().Be("home");
    }

    [Fact]
    public async Task Automatic_schedule_is_not_queued_when_nc_protection_is_off()
    {
        var farm = await Farm.CreateAsync("motion-nc-schedule-off", homed: true);
        var rail = await farm.Rail();
        rail.LimitsEnabled = false;
        await farm.Db.SaveChangesAsync();

        await farm.FarmAdmin.RunScheduleNowAsync(farm.RailId);

        (await farm.Device.JobForDeviceAsync(farm.DeviceCode)).Should().BeNull();
    }

    [Fact]
    public async Task A_finished_round_queues_only_missing_boxes_once_and_alerts_after_makeup_fails()
    {
        var farm = await Farm.CreateAsync("makeup", homed: true, boxes: 2);
        var opened = DateTime.UtcNow.AddMinutes(-17);
        await farm.FarmAdmin.RunScheduleNowAsync(farm.RailId, opened);
        var rail = await farm.Rail();
        var successfulImage = await farm.AddMedia(farm.Boxes[0]);
        farm.Db.RailCaptureRuns.Add(new RailCaptureRun
        {
            CameraRailId = farm.RailId, BoxId = farm.Boxes[0], Kind = "scheduled",
            Phase = "done", MediaAssetId = successfulImage,
            StartedAt = opened.AddMinutes(1), FinishedAt = opened.AddMinutes(2)
        });
        await farm.Db.SaveChangesAsync();

        await farm.Device.RunRailAsync(farm.RailId);
        (await farm.Db.RailCaptureRequests.ToListAsync()).Should().ContainSingle(x =>
            x.BoxId == farm.Boxes[1] && x.Status == "makeup-waiting");
        await farm.Device.RunRailAsync(farm.RailId);
        var job = await farm.Device.JobForDeviceAsync(farm.DeviceCode);
        job.Should().NotBeNull();
        job!.Kind.Should().Be("makeup");
        job.BoxId.Should().Be(farm.Boxes[1]);

        var alerts = new Mock<IAlertService>();
        alerts.Setup(x => x.RaiseOnceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<Guid?>(),
            It.IsAny<IReadOnlyDictionary<string, string?>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var device = new RailDesk(new UnitOfWork(farm.Db), alerts: alerts.Object);
        for (var attempt = 0; attempt < 2; attempt++)
            await device.ReportAsync(new RailReport(farm.DeviceCode, "fail", farm.Boxes[1], RunId: job.RunId));
        alerts.Verify(x => x.RaiseOnceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<Guid?>(),
            It.IsAny<IReadOnlyDictionary<string, string?>>(), It.IsAny<CancellationToken>()), Times.Never);
        await device.ReportAsync(new RailReport(farm.DeviceCode, "fail", farm.Boxes[1], RunId: job.RunId));
        (await farm.Db.RailCaptureRequests.SingleAsync()).Status.Should().Be("makeup-failed");
        alerts.Verify(x => x.RaiseOnceAsync("rail_capture_failed", "Box", farm.Boxes[1].ToString("D"),
            It.Is<string>(s => s.Contains("makeup-1")), NotificationTypeCodes.RailCaptureFailed,
            farm.AreaId, It.IsAny<IReadOnlyDictionary<string, string?>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_makeup_stop_without_an_image_alerts_the_farm_admin_for_that_box()
    {
        var farm = await Farm.CreateAsync("makeup-timeout", homed: true);
        await farm.FarmAdmin.RunScheduleNowAsync(farm.RailId, DateTime.UtcNow.AddMinutes(-17));
        await farm.Device.RunRailAsync(farm.RailId);
        await farm.Device.RunRailAsync(farm.RailId);
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.Kind.Should().Be("makeup");

        var alerts = new Mock<IAlertService>();
        alerts.Setup(x => x.RaiseOnceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<Guid?>(),
            It.IsAny<IReadOnlyDictionary<string, string?>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var device = new RailDesk(new UnitOfWork(farm.Db), alerts: alerts.Object);
        await device.ReportAsync(new RailReport(farm.DeviceCode, "stopped", farm.Boxes[0], RunId: job.RunId));
        var rail = await farm.Rail();
        rail.CurrentStoppedAt = DateTime.UtcNow.AddMinutes(-6);
        await farm.Db.SaveChangesAsync();

        await device.RunRailAsync(farm.RailId);

        (await farm.Db.RailCaptureRequests.SingleAsync()).Status.Should().Be("makeup-failed");
        alerts.Verify(x => x.RaiseOnceAsync("rail_capture_failed", "Box", farm.Boxes[0].ToString("D"),
            It.IsAny<string>(), NotificationTypeCodes.RailCaptureFailed, farm.AreaId,
            It.IsAny<IReadOnlyDictionary<string, string?>>(), It.IsAny<CancellationToken>()), Times.Once);
    }


    [Fact]
    public async Task Home_is_a_job_and_the_rail_is_homed_only_when_the_board_says_so()
    {
        var farm = await Farm.CreateAsync("home");
        await farm.FarmAdmin.HomeAsync(farm.RailId);

        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.Kind.Should().Be("home");
        job.RunId.Should().NotBeNull();
        (await farm.Rail()).IsHomed.Should().BeFalse();

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "homed", RunId: job.RunId, X: 0, Z: 0));
        var rail = await farm.Rail();
        rail.IsHomed.Should().BeTrue();
        rail.LastHomedAt.Should().NotBeNull();
        rail.CurrentKind.Should().BeNull();
        (await farm.Db.RailCaptureRuns.SingleAsync()).Phase.Should().Be("done");

        await farm.Device.Awaiting(d => d.ReportFromDeviceAsync(farm.DeviceCode, "homed", null))
            .Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task Home_replaces_a_running_capture_and_keeps_both_runs()
    {
        var farm = await Farm.CreateAsync("swap", homed: true);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);
        await farm.FarmAdmin.HomeAsync(farm.RailId);

        var runs = await farm.Db.RailCaptureRuns.ToListAsync();
        runs.Should().ContainSingle(x => x.Kind == "immediate" && x.Phase == "cleared" && x.FinishedAt != null);
        runs.Should().ContainSingle(x => x.Kind == "home" && x.FinishedAt == null);
        (await farm.Db.RailCaptureRequests.SingleAsync()).Status.Should().Be("cancelled");
    }

    [Fact]
    public async Task Manual_move_finishes_with_moved_and_keeps_the_rail_homed()
    {
        var farm = await Farm.CreateAsync("jog", homed: true);
        await farm.FarmAdmin.JogAsync(farm.RailId, "x", -20);
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.Axis.Should().Be("x");
        job.Distance.Should().Be(-20);

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "moved", RunId: job.RunId, X: 80, Z: 100));
        var status = await farm.FarmAdmin.StatusAsync(farm.RailId);
        status.Homed.Should().BeTrue();
        status.CurrentKind.Should().BeNull();
        status.PositionX.Should().Be(80);
        status.Online.Should().BeTrue();
    }

    [Fact]
    public async Task A_failed_home_ends_without_retry_and_without_a_gap_alert()
    {
        var farm = await Farm.CreateAsync("nohome");
        await farm.FarmAdmin.HomeAsync(farm.RailId);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "fail", Reason: "Không thấy mạch"));

        var rail = await farm.Rail();
        rail.CurrentKind.Should().BeNull();
        rail.IsHomed.Should().BeFalse();
        var run = await farm.Db.RailCaptureRuns.SingleAsync();
        run.Phase.Should().Be("failed");
        run.Reason.Should().Be("Không thấy mạch");
        (await farm.Db.Alerts.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Home_from_limit_switches_updates_the_measured_frame_size()
    {
        var farm = await Farm.CreateAsync("measured-frame");
        await farm.Device.JobForDeviceAsync(farm.DeviceCode);
        await farm.FarmAdmin.HomeAsync(farm.RailId);
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "homed", RunId: job.RunId,
            X: -5, Z: -5, LimitsEnabled: true, LimitOpen: 0,
            MeasuredMaxX: 625, MeasuredMaxZ: 795));

        var rail = await farm.Rail();
        rail.IsHomed.Should().BeTrue();
        rail.MaxXmm.Should().Be(625);
        rail.MaxZmm.Should().Be(795);
    }

    // 2026-11-30 17:07 (+07): đặt gốc và báo mất gốc.
    [Fact]
    public async Task Set_zero_is_a_job_that_homes_the_rail_and_clears_the_error()
    {
        var farm = await Farm.CreateAsync("zero", homed: true);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "fault", Reason: "Kẹt"));
        (await farm.FarmAdmin.StatusAsync(farm.RailId)).ErrorReason.Should().Be("Kẹt");
        await farm.Device.JobForDeviceAsync(farm.DeviceCode);

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "limits", LimitsEnabled: false, LimitOpen: 0));
        await farm.FarmAdmin.SetZeroAsync(farm.RailId);
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.Kind.Should().Be("setzero");
        (await farm.Rail()).IsHomed.Should().BeFalse();

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "homed", RunId: job.RunId, X: 0, Z: 0));
        var rail = await farm.Rail();
        rail.IsHomed.Should().BeTrue();
        rail.InError.Should().BeFalse();
        rail.CurrentKind.Should().BeNull();
        rail.LastHomedAt.Should().NotBeNull();
        (await farm.Db.RailCaptureRuns.SingleAsync(x => x.Kind == "setzero")).Phase.Should().Be("done");
    }

    [Fact]
    public async Task Set_zero_is_refused_while_offline_or_busy()
    {
        var farm = await Farm.CreateAsync("zeroff", homed: true);
        await farm.FarmAdmin.Awaiting(a => a.SetZeroAsync(farm.RailId)).Should().ThrowAsync<AppException>();

        await farm.Device.JobForDeviceAsync(farm.DeviceCode);
        await farm.FarmAdmin.JogAsync(farm.RailId, "x", 5);
        await farm.FarmAdmin.Awaiting(a => a.SetZeroAsync(farm.RailId)).Should().ThrowAsync<AppException>();
        (await farm.Rail()).CurrentKind.Should().Be("manual");
    }

    // 2026-11-30 22:52 (+07): chỉnh tay, tốc độ phần trăm.
    [Fact]
    public async Task Hand_mode_releases_only_when_the_board_says_so_and_blocks_motion()
    {
        var farm = await Farm.CreateAsync("hand", homed: true);
        await farm.Device.JobForDeviceAsync(farm.DeviceCode);

        await farm.FarmAdmin.SetManualModeAsync(farm.RailId, true);
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.Kind.Should().Be("release");
        (await farm.Rail()).IsHomed.Should().BeTrue();

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "released", RunId: job.RunId));
        var status = await farm.FarmAdmin.StatusAsync(farm.RailId);
        status.MotorsReleased.Should().BeTrue();
        status.Homed.Should().BeFalse();
        status.CurrentKind.Should().BeNull();
        (await farm.Db.RailCaptureRuns.SingleAsync(x => x.Kind == "release")).Phase.Should().Be("done");
        await farm.FarmAdmin.Awaiting(a => a.HomeAsync(farm.RailId)).Should().ThrowAsync<AppException>();
        await farm.FarmAdmin.Awaiting(a => a.JogAsync(farm.RailId, "x", 5)).Should().ThrowAsync<AppException>();

        await farm.FarmAdmin.SetManualModeAsync(farm.RailId, false);
        job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.Kind.Should().Be("hold");
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "locked", RunId: job.RunId));
        status = await farm.FarmAdmin.StatusAsync(farm.RailId);
        status.MotorsReleased.Should().BeFalse();
        status.Homed.Should().BeFalse();
        status.CurrentKind.Should().BeNull();
        (await farm.Db.RailCaptureRuns.SingleAsync(x => x.Kind == "hold")).Phase.Should().Be("done");
    }

    [Fact]
    public async Task Limit_switches_refuse_an_open_pin_and_change_only_after_esp_confirms()
    {
        var farm = await Farm.CreateAsync("limitui", homed: true);
        await farm.Device.JobForDeviceAsync(farm.DeviceCode);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "limits", LimitsEnabled: false, LimitOpen: 2));
        await farm.FarmAdmin.Awaiting(a => a.SetLimitSwitchesAsync(farm.RailId, "on"))
            .Should().ThrowAsync<AppException>();
        (await farm.Rail()).CurrentKind.Should().BeNull();

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "limits", LimitsEnabled: false, LimitOpen: 0));
        await farm.FarmAdmin.SetLimitSwitchesAsync(farm.RailId, "on");
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.Kind.Should().Be("limits_on");
        (await farm.FarmAdmin.StatusAsync(farm.RailId)).LimitsEnabled.Should().BeFalse();
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "limits_applied",
            RunId: job.RunId, LimitsEnabled: true, LimitOpen: 0));
        var status = await farm.FarmAdmin.StatusAsync(farm.RailId);
        status.LimitsEnabled.Should().BeTrue();
        status.CurrentKind.Should().BeNull();
        (await farm.Db.RailCaptureRuns.SingleAsync(x => x.Kind == "limits_on")).Phase.Should().Be("done");
    }

    [Fact]
    public async Task Set_zero_ends_hand_mode_and_board_reports_keep_the_mode_in_step()
    {
        var farm = await Farm.CreateAsync("handzero", homed: true);
        await farm.Device.JobForDeviceAsync(farm.DeviceCode);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "released"));
        (await farm.Rail()).MotorsReleased.Should().BeTrue();
        (await farm.Rail()).IsHomed.Should().BeFalse();

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "limits", LimitsEnabled: false, LimitOpen: 0));
        await farm.FarmAdmin.SetZeroAsync(farm.RailId);
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "homed", RunId: job.RunId, X: 0, Z: 0));
        (await farm.Rail()).MotorsReleased.Should().BeFalse();
        (await farm.Rail()).IsHomed.Should().BeTrue();

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "released"));
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "locked"));
        (await farm.Rail()).MotorsReleased.Should().BeFalse();
    }

    [Fact]
    public async Task Hand_mode_is_refused_while_offline_or_busy_and_an_old_release_is_dropped()
    {
        var farm = await Farm.CreateAsync("handold", homed: true);
        await farm.FarmAdmin.Awaiting(a => a.SetManualModeAsync(farm.RailId, true)).Should().ThrowAsync<AppException>();

        await farm.Device.JobForDeviceAsync(farm.DeviceCode);
        await farm.FarmAdmin.JogAsync(farm.RailId, "x", 5);
        await farm.FarmAdmin.Awaiting(a => a.SetManualModeAsync(farm.RailId, true)).Should().ThrowAsync<AppException>();
        await farm.FarmAdmin.CancelAsync(farm.RailId);

        await farm.FarmAdmin.SetManualModeAsync(farm.RailId, true);
        var rail = await farm.Rail();
        rail.CurrentLeasedAt = DateTime.UtcNow.AddMinutes(-1);
        await farm.Db.SaveChangesAsync();

        (await farm.Device.JobForDeviceAsync(farm.DeviceCode)).Should().BeNull();
        rail = await farm.Rail();
        rail.CurrentKind.Should().BeNull();
        rail.IsHomed.Should().BeTrue();
        rail.MotorsReleased.Should().BeFalse();
    }

    [Fact]
    public async Task Speed_is_a_percentage_and_a_slow_move_gets_more_time()
    {
        var farm = await Farm.CreateAsync("speed", homed: true);
        await farm.FarmAdmin.Awaiting(a => a.SetCaptureAsync(farm.RailId, 101, 300, false, 0))
            .Should().ThrowAsync<AppException>();
        await farm.FarmAdmin.SetCaptureAsync(farm.RailId, 1, 300, false, 0);
        await farm.Device.JobForDeviceAsync(farm.DeviceCode);
        await farm.FarmAdmin.JogAsync(farm.RailId, "z", 500);
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.SpeedPercent.Should().Be(1);

        var run = await farm.Db.RailCaptureRuns.SingleAsync(x => x.FinishedAt == null);
        run.StartedAt = DateTime.UtcNow.AddMinutes(-10);
        await farm.Db.SaveChangesAsync();
        // còn trong thời gian cho phép: khung vẫn bận
        await farm.FarmAdmin.Awaiting(a => a.StartNextAsync(farm.RailId)).Should().ThrowAsync<AppException>();
        (await farm.Rail()).CurrentKind.Should().Be("manual");

        run.StartedAt = DateTime.UtcNow.AddHours(-2);
        await farm.Db.SaveChangesAsync();
        // quá hạn: bỏ việc và mất gốc, nên lần gọi này báo chưa về gốc
        await farm.FarmAdmin.Awaiting(a => a.StartNextAsync(farm.RailId)).Should().ThrowAsync<AppException>();
        (await farm.Rail()).CurrentKind.Should().BeNull();
        (await farm.Rail()).IsHomed.Should().BeFalse();
    }

    [Fact]
    public async Task Lost_origin_report_unhomes_the_rail_and_drops_a_capture_still_moving()
    {
        var farm = await Farm.CreateAsync("unhome", homed: true);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "unhomed", Reason: "Mạch mất gốc"));

        var rail = await farm.Rail();
        rail.IsHomed.Should().BeFalse();
        rail.CurrentKind.Should().BeNull();
        var run = await farm.Db.RailCaptureRuns.SingleAsync();
        run.Phase.Should().Be("failed");
        run.Reason.Should().Be("Mạch mất gốc");
        (await farm.Db.RailCaptureRequests.SingleAsync()).Status.Should().Be("failed");
    }

    [Fact]
    public async Task Lost_origin_report_keeps_a_manual_move_and_a_stopped_capture()
    {
        var farm = await Farm.CreateAsync("keepjob", homed: true);
        await farm.FarmAdmin.JogAsync(farm.RailId, "x", 5);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "unhomed"));
        (await farm.Rail()).CurrentKind.Should().Be("manual");
        await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "moved", null);

        var other = await Farm.CreateAsync("keepshot", homed: true);
        await other.Manager.RequestCaptureAsync(other.RailId, other.Boxes[0]);
        await other.FarmAdmin.StartNextAsync(other.RailId);
        await other.Device.ReportFromDeviceAsync(other.DeviceCode, "stopped", other.Boxes[0]);
        await other.Device.ReportAsync(new RailReport(other.DeviceCode, "unhomed"));
        var rail = await other.Rail();
        rail.IsHomed.Should().BeFalse();
        rail.CurrentPhase.Should().Be("stopped");
    }

    // 2026-12-01 10:33 (+07): đưa camera tới một điểm.
    [Fact]
    public async Task Move_to_point_sends_both_coordinates_and_finishes_with_moved()
    {
        var farm = await Farm.CreateAsync("goto", homed: true);
        var before = await farm.Rail();
        var x = before.MaxXmm - 20;
        var z = before.MaxZmm - 30;

        await farm.FarmAdmin.MoveToAsync(farm.RailId, x, z);
        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.Kind.Should().Be("goto");
        job.X.Should().Be(x);
        job.Z.Should().Be(z);
        job.Axis.Should().BeNull();
        job.IssuedAt.Should().NotBeNull();

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "moved", RunId: job.RunId, X: x, Z: z));
        var rail = await farm.Rail();
        rail.CurrentKind.Should().BeNull();
        rail.IsHomed.Should().BeTrue();
        rail.TargetXmm.Should().BeNull();
        rail.TargetZmm.Should().BeNull();
        rail.PositionXmm.Should().Be(x);
        rail.PositionZmm.Should().Be(z);
        var run = await farm.Db.RailCaptureRuns.SingleAsync();
        run.Kind.Should().Be("goto");
        run.Phase.Should().Be("done");
    }

    [Fact]
    public async Task Move_to_point_needs_the_origin_the_limits_and_a_free_rail()
    {
        var unhomed = await Farm.CreateAsync("gotounhomed");
        await unhomed.FarmAdmin.Awaiting(a => a.MoveToAsync(unhomed.RailId, 20, 20))
            .Should().ThrowAsync<AppException>().WithMessage("BR-74");

        var farm = await Farm.CreateAsync("gotolimit", homed: true);
        var rail = await farm.Rail();
        // 2026-12-01 23:12 (+07): vùng an toàn tính cả mép (0..Max), nên điểm ngoài vùng phải vượt quá Max.
        await farm.FarmAdmin.Awaiting(a => a.MoveToAsync(farm.RailId, rail.MaxXmm + 1, 20))
            .Should().ThrowAsync<AppException>().WithMessage("BR-75");
        await farm.FarmAdmin.Awaiting(a => a.MoveToAsync(farm.RailId, 20, -1))
            .Should().ThrowAsync<AppException>().WithMessage("BR-75");
        await farm.Manager.Awaiting(a => a.MoveToAsync(farm.RailId, 20, 20))
            .Should().ThrowAsync<AppException>();
        (await farm.Rail()).CurrentKind.Should().BeNull();

        await farm.FarmAdmin.MoveToAsync(farm.RailId, 20, 20);
        await farm.FarmAdmin.Awaiting(a => a.MoveToAsync(farm.RailId, 30, 30))
            .Should().ThrowAsync<AppException>().WithMessage("BR-78");
    }

    [Fact]
    public async Task Lost_origin_drops_a_waiting_move_to_point()
    {
        var farm = await Farm.CreateAsync("gotolost", homed: true);
        await farm.FarmAdmin.MoveToAsync(farm.RailId, 20, 20);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "unhomed", Reason: "Mạch mất gốc"));

        var rail = await farm.Rail();
        rail.CurrentKind.Should().BeNull();
        rail.TargetXmm.Should().BeNull();
        (await farm.Db.RailCaptureRuns.SingleAsync()).Phase.Should().Be("failed");
    }

    [Fact]
    public async Task Job_carries_what_the_kiosk_needs()
    {
        var farm = await Farm.CreateAsync("job", homed: true);
        var camera = new Device
        {
            DeviceCode = "CAM-job", FarmingAreaId = farm.AreaId, DeviceType = "camera",
            SnapshotUrl = "http://10.0.0.9/capture", StreamUrl = "rtsp://10.0.0.9/live"
        };
        farm.Db.Add(camera);
        await farm.Db.SaveChangesAsync();
        await farm.Admin.UpdateRailAsync(farm.RailId, farm.ControllerId, "RAY-job", null, camera.Id);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);

        var job = (await farm.Device.JobForDeviceAsync(farm.DeviceCode))!;
        job.BoxCode.Should().Be("job-0");
        job.X.Should().Be(100);
        job.Retries.Should().Be(2);
        job.Attempts.Should().Be(0);
        job.CameraSnapshotUrl.Should().Be(camera.SnapshotUrl);
        job.CameraStreamUrl.Should().Be(camera.StreamUrl);
        job.RunId.Should().Be((await farm.Db.RailCaptureRuns.SingleAsync()).Id);
    }

    [Fact]
    public async Task Reports_for_another_run_or_box_are_refused_but_a_fault_is_always_taken()
    {
        var farm = await Farm.CreateAsync("stale", homed: true, boxes: 2);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);

        await farm.Device.Awaiting(d => d.ReportAsync(
                new RailReport(farm.DeviceCode, "stopped", farm.Boxes[0], RunId: Guid.NewGuid())))
            .Should().ThrowAsync<AppException>();
        await farm.Device.Awaiting(d => d.ReportFromDeviceAsync(farm.DeviceCode, "stopped", farm.Boxes[1]))
            .Should().ThrowAsync<AppException>();
        (await farm.Rail()).CurrentPhase.Should().NotBe("stopped");

        await farm.Device.ReportAsync(
            new RailReport(farm.DeviceCode, "fault", RunId: Guid.NewGuid(), Reason: "Chạm công tắc giới hạn"));
        (await farm.Rail()).InError.Should().BeTrue();
        (await farm.Db.RailCaptureRuns.SingleAsync()).Reason.Should().Be("Chạm công tắc giới hạn");
    }

    [Fact]
    public async Task Limit_switch_telemetry_is_saved_and_a_trip_faults_the_rail()
    {
        var farm = await Farm.CreateAsync("limits", homed: true);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "limits",
            LimitsEnabled: true, LimitOpen: 0));
        (await farm.Rail()).LimitsEnabled.Should().BeTrue();
        (await farm.Rail()).LimitOpen.Should().Be(0);

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "fault",
            Reason: "Công tắc biên phải tác động hoặc dây hở", LimitsEnabled: true, LimitOpen: 2));
        var rail = await farm.Rail();
        rail.LimitOpen.Should().Be(2);
        rail.InError.Should().BeTrue();
        rail.IsHomed.Should().BeFalse();
        var status = await farm.FarmAdmin.StatusAsync(farm.RailId);
        status.LimitsEnabled.Should().BeTrue();
        status.LimitOpen.Should().Be(2);
        status.ErrorReason.Should().Contain("biên phải");

        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "limits",
            LimitsEnabled: true, LimitOpen: 0));
        rail = await farm.Rail();
        rail.LimitOpen.Should().Be(0);
        rail.InError.Should().BeFalse();
        rail.FaultReason.Should().BeNull();
    }

    [Fact]
    public async Task Delayed_picture_uses_capture_time_and_not_the_replacement_crab()
    {
        var farm = await Farm.CreateAsync("shot", homed: true);
        var box = farm.Boxes[0];
        await farm.Manager.RequestCaptureAsync(farm.RailId, box);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);
        var run = await farm.Db.RailCaptureRuns.SingleAsync();
        await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "stopped", box);
        var captured = DateTime.UtcNow.AddSeconds(-1);
        var first = Guid.NewGuid();
        farm.Db.CrabBoxAllocations.AddRange(
            new CrabBoxAllocation { CrabId = first, BoxId = box, StartTime = captured.AddHours(-1), EndTime = captured.AddMilliseconds(500) },
            new CrabBoxAllocation { CrabId = Guid.NewGuid(), BoxId = box, StartTime = captured.AddMilliseconds(500) });
        await farm.Db.SaveChangesAsync();
        var ticket = await farm.Device.PrepareImageAsync(farm.DeviceCode, box, run.Id, capturedAtUtc: captured);
        ticket.CrabId.Should().Be(first);
        await farm.Device.Awaiting(d => d.PrepareImageAsync(farm.DeviceCode, box, run.Id, default, run.StartedAt.AddMinutes(-1)))
            .Should().ThrowAsync<AppException>();
        await farm.Device.Awaiting(d => d.PrepareImageAsync(farm.DeviceCode, box, run.Id, default, DateTime.UtcNow.AddMinutes(1)))
            .Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task Picture_is_taken_only_for_a_stopped_run_and_a_resend_returns_the_same_picture()
    {
        var farm = await Farm.CreateAsync("shot", homed: true);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);
        var run = (await farm.Db.RailCaptureRuns.SingleAsync()).Id;

        await farm.Device.Awaiting(d => d.PrepareImageAsync(farm.DeviceCode, farm.Boxes[0], run))
            .Should().ThrowAsync<AppException>();
        await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "stopped", farm.Boxes[0]);
        var ticket = await farm.Device.PrepareImageAsync(farm.DeviceCode, farm.Boxes[0], run);
        ticket.ExistingMediaId.Should().BeNull();
        ticket.DeviceId.Should().Be(farm.ControllerId);

        var media = await farm.AddMedia(farm.Boxes[0]);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "image", farm.Boxes[0], media, run));
        (await farm.Device.PrepareImageAsync(farm.DeviceCode, farm.Boxes[0], run)).ExistingMediaId.Should().Be(media);
        // gửi lại tin báo cũ không lỗi
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "image", farm.Boxes[0], media, run));
    }

    // 2026-12-03 18:05 (+07): danh sách lượt chụp phải trả mã ảnh cho cả quản trị viên trại, để giao diện không báo "Chưa có ảnh".
    [Fact]
    public async Task Run_history_shows_the_picture_id_to_the_farm_admin_too()
    {
        var farm = await Farm.CreateAsync("pic", homed: true);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);
        var run = (await farm.Db.RailCaptureRuns.SingleAsync()).Id;
        await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "stopped", farm.Boxes[0]);
        var media = await farm.AddMedia(farm.Boxes[0]);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "image", farm.Boxes[0], media, run));

        (await farm.FarmAdmin.RunsAsync(farm.RailId)).Should().ContainSingle().Which.MediaAssetId.Should().Be(media);
        (await farm.Manager.RunsAsync(farm.RailId)).Should().ContainSingle().Which.MediaAssetId.Should().Be(media);
    }

    [Fact]
    public async Task Run_history_identifies_the_crab_in_the_picture_after_it_moves()
    {
        var farm = await Farm.CreateAsync("moved-picture", homed: true, boxes: 2);
        var originalBox = farm.Boxes[0];
        var nextBox = farm.Boxes[1];
        await farm.Manager.RequestCaptureAsync(farm.RailId, originalBox);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);
        var runId = (await farm.Db.RailCaptureRuns.SingleAsync()).Id;
        await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "stopped", originalBox);
        var mediaId = await farm.AddMedia(originalBox);
        var crab = new Crab { Code = "CRAB-IN-PICTURE", BoxId = nextBox, Status = CrabStatus.Alive };
        farm.Db.Crabs.Add(crab);
        var media = await farm.Db.MediaAssets.SingleAsync(x => x.Id == mediaId);
        media.CrabId = crab.Id;
        media.CapturedAtUtc = DateTime.UtcNow.AddSeconds(-1);
        await farm.Db.SaveChangesAsync();
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "image", originalBox, mediaId, runId));

        var view = (await farm.Manager.RunsAsync(farm.RailId)).Single();
        view.AiCrabCode.Should().Be("CRAB-IN-PICTURE");
        view.AiCrabMoved.Should().BeTrue();
        view.AiCurrentBoxCode.Should().NotBeNullOrWhiteSpace();
        view.CapturedAtUtc.Should().Be(media.CapturedAtUtc);
    }

    // 2026-12-03 19:00 (+07): quản trị hệ thống xem camera khung để chụp ảnh huấn luyện; vai trò khác thì không.
    [Fact]
    public async Task Only_the_system_administrator_may_open_the_platform_camera_view()
    {
        var farm = await Farm.CreateAsync("plat", homed: true);
        await farm.Admin.EnsurePlatformAsync(farm.RailId);
        await FluentActions.Awaiting(() => farm.FarmAdmin.EnsurePlatformAsync(farm.RailId)).Should().ThrowAsync<AppException>();
        await FluentActions.Awaiting(() => farm.Admin.EnsurePlatformAsync(Guid.NewGuid())).Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task A_late_picture_closes_the_gap_and_completes_the_request()
    {
        var farm = await Farm.CreateAsync("late", homed: true);
        var request = await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);
        var run = (await farm.Db.RailCaptureRuns.SingleAsync()).Id;
        await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "stopped", farm.Boxes[0]);
        await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "lost", farm.Boxes[0]);
        (await farm.Manager.GetCaptureAsync(request)).Status.Should().Be("failed");

        (await farm.Device.PrepareImageAsync(farm.DeviceCode, farm.Boxes[0], run)).ExistingMediaId.Should().BeNull();
        var media = await farm.AddMedia(farm.Boxes[0]);
        await farm.Device.ReportAsync(new RailReport(farm.DeviceCode, "image", farm.Boxes[0], media, run));

        var view = await farm.Manager.GetCaptureAsync(request);
        view.Status.Should().Be("done");
        view.MediaAssetId.Should().Be(media);
        var saved = await farm.Db.RailCaptureRuns.SingleAsync();
        saved.Phase.Should().Be("done");
        saved.Gap.Should().BeFalse();
    }

    [Fact]
    public async Task A_cancelled_run_does_not_take_a_picture()
    {
        var farm = await Farm.CreateAsync("nolate", homed: true);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);
        var run = (await farm.Db.RailCaptureRuns.SingleAsync()).Id;
        await farm.FarmAdmin.CancelAsync(farm.RailId);

        await farm.Device.Awaiting(d => d.PrepareImageAsync(farm.DeviceCode, farm.Boxes[0], run))
            .Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task Retries_cells_layout_and_one_rail_per_box_are_enforced()
    {
        var farm = await Farm.CreateAsync("rules", boxes: 2);
        await farm.FarmAdmin.Awaiting(d => d.SetCaptureAsync(farm.RailId, 40, 300, false, 3))
            .Should().ThrowAsync<AppException>().WithMessage("BR-75");
        await farm.FarmAdmin.Awaiting(d => d.MoveSlotAsync(farm.RailId, farm.Boxes[0], 3, 0))
            .Should().ThrowAsync<AppException>().WithMessage("BR-87");
        await farm.FarmAdmin.Awaiting(d => d.MoveSlotAsync(farm.RailId, farm.Boxes[0], 0, 2))
            .Should().ThrowAsync<AppException>().WithMessage("BR-87");
        await farm.FarmAdmin.Awaiting(d => d.SetLayoutAsync(farm.RailId, 3, 1))
            .Should().ThrowAsync<AppException>().WithMessage("BR-87");

        var device = new Device { DeviceCode = "RailCam-rules-2", FarmingAreaId = farm.AreaId, DeviceType = "esp32" };
        farm.Db.Add(device);
        await farm.Db.SaveChangesAsync();
        var second = await farm.Admin.RegisterAsync(farm.AreaId, device.Id, "RAY-rules-2", null, null);
        await farm.FarmAdmin.Awaiting(d => d.AssignSlotAsync(second, farm.Boxes[0], 0, 0))
            .Should().ThrowAsync<AppException>().WithMessage("BR-87");
    }

    [Fact]
    public async Task Removing_a_box_cancels_its_waiting_request_but_not_while_it_is_being_captured()
    {
        var farm = await Farm.CreateAsync("remove", homed: true, boxes: 2);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[0]);
        await farm.FarmAdmin.StartNextAsync(farm.RailId);
        await farm.Manager.RequestCaptureAsync(farm.RailId, farm.Boxes[1]);

        await farm.FarmAdmin.Awaiting(d => d.RemoveSlotAsync(farm.RailId, farm.Boxes[0]))
            .Should().ThrowAsync<AppException>().WithMessage("BR-78");
        await farm.FarmAdmin.RemoveSlotAsync(farm.RailId, farm.Boxes[1]);

        (await farm.Db.RailBoxSlots.CountAsync()).Should().Be(1);
        (await farm.Db.RailCaptureRequests.SingleAsync(x => x.BoxId == farm.Boxes[1])).Status.Should().Be("cancelled");
        var audit = await farm.Db.OperationLogs.Where(x => x.EntityId == farm.RailId).ToListAsync();
        audit.Should().Contain(x => x.Details!.Contains($"box {farm.Boxes[1]}: cell=0,1") && x.Details.EndsWith("=> -"));
    }

    [Fact]
    public async Task Audit_keeps_old_and_new_limits_and_stops()
    {
        var farm = await Farm.CreateAsync("audit");
        await farm.FarmAdmin.SetLimitsAsync(farm.RailId, 900, 700);
        await farm.FarmAdmin.ConfirmStopAsync(farm.RailId, farm.Boxes[0], 150.5m, 120);

        var details = (await farm.Db.OperationLogs.Where(x => x.EntityId == farm.RailId).ToListAsync())
            .Select(x => x.Details!).ToList();
        details.Should().Contain(x => x.Contains("max=800x600") && x.Contains("max=900x700"));
        details.Should().Contain(x => x.Contains("stop=100,100") && x.Contains("stop=150.5,120"));
    }

    [Fact]
    public void Corners_fill_a_two_tier_three_column_rack()
    {
        var rig = new RailRig();
        rig.SetLimits(RailRole.FarmAdmin, 900, 600);
        var cells = new[] { (0, 0), (0, 2), (1, 0), (1, 1), (1, 2) };
        var ids = cells.ToDictionary(x => x, _ => Guid.NewGuid());
        foreach (var (tier, column) in cells)
            rig.AssignSlot(RailRole.FarmAdmin, new RailSlot { BoxId = ids[(tier, column)], Tier = tier, Column = column });
        rig.ConfirmStop(RailRole.FarmAdmin, ids[(0, 0)], 100, 400);
        rig.ConfirmStop(RailRole.FarmAdmin, ids[(0, 2)], 500, 410);
        rig.ConfirmStop(RailRole.FarmAdmin, ids[(1, 0)], 110, 100);

        rig.FillFromCorners(RailRole.FarmAdmin, tiers: 2, columns: 3).Ok.Should().BeTrue();

        var middle = rig.Slots.Single(x => x.BoxId == ids[(1, 1)]);
        middle.StopX.Should().Be(310);
        middle.StopZ.Should().Be(105);
    }

    [Fact]
    public async Task History_filters_and_names_the_box()
    {
        var farm = await Farm.CreateAsync("hist", homed: true, boxes: 2);
        foreach (var box in farm.Boxes)
        {
            await farm.Manager.RequestCaptureAsync(farm.RailId, box);
            await farm.FarmAdmin.StartNextAsync(farm.RailId);
            await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "stopped", box);
            await farm.Device.ReportFromDeviceAsync(farm.DeviceCode, "image", box);
        }

        (await farm.Manager.RunsAsync(farm.RailId)).Should().HaveCount(2);
        var one = await farm.Manager.RunsAsync(farm.RailId, filter: new RailRunFilter(BoxId: farm.Boxes[1]));
        one.Should().ContainSingle().Which.BoxCode.Should().Be("hist-1");
        (await farm.Manager.RunsAsync(farm.RailId, filter: new RailRunFilter(Phase: "gap"))).Should().BeEmpty();
        (await farm.Manager.RunsAsync(farm.RailId, filter: new RailRunFilter(To: DateTime.UtcNow.AddDays(-1))))
            .Should().BeEmpty();
        (await farm.Manager.RunsAsync(farm.RailId, filter: new RailRunFilter(Take: 1))).Should().HaveCount(1);
    }

    [Fact]
    public async Task Only_an_unused_rail_can_be_deleted()
    {
        var farm = await Farm.CreateAsync("del", homed: true);
        await farm.Manager.Awaiting(d => d.DeleteRailAsync(farm.RailId)).Should().ThrowAsync<AppException>();
        await farm.Admin.DeleteRailAsync(farm.RailId);
        (await farm.Db.CameraRails.CountAsync()).Should().Be(0);
        (await farm.Db.RailBoxSlots.CountAsync()).Should().Be(0);

        var used = await Farm.CreateAsync("used", homed: true);
        await used.Manager.RequestCaptureAsync(used.RailId, used.Boxes[0]);
        await used.FarmAdmin.StartNextAsync(used.RailId);
        await used.FarmAdmin.CancelAsync(used.RailId);
        await used.Admin.Awaiting(d => d.DeleteRailAsync(used.RailId))
            .Should().ThrowAsync<AppException>().Where(x => x.StatusCode == 409);
    }

    private sealed record Farm(
        AppDbContext Db, Guid AreaId, Guid ControllerId, string DeviceCode, Guid RailId,
        Guid AdminId, Guid FarmAdminId, Guid ManagerId, IReadOnlyList<Guid> Boxes)
    {
        public RailDesk Admin => Desk(AdminId);
        public RailDesk FarmAdmin => Desk(FarmAdminId);
        public RailDesk Manager => Desk(ManagerId);
        /// <summary>Đường gọi của kiosk: không có người dùng đăng nhập.</summary>
        public RailDesk Device => new(new UnitOfWork(Db));

        public Task<CameraRail> Rail() => Db.CameraRails.SingleAsync(x => x.Id == RailId);

        public async Task<Guid> AddMedia(Guid boxId)
        {
            var media = new MediaAsset { Category = "image", BoxId = boxId, FileName = "a.jpg", StorageKey = Guid.NewGuid().ToString() };
            Db.Add(media);
            await Db.SaveChangesAsync();
            return media.Id;
        }

        private RailDesk Desk(Guid userId) => new(new UnitOfWork(Db), new FixedUser(userId));

        public static async Task<Farm> CreateAsync(string mark, bool homed = false, int boxes = 1)
        {
            var db = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var area = new FarmingArea { Code = "AREA-" + mark, Name = mark };
            var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-" + mark, Name = mark };
            var device = new Device { DeviceCode = "RailCam-" + mark, FarmingAreaId = area.Id, DeviceType = "esp32" };
            var admin = Person(UserRole.SystemAdministrator, "qtht-" + mark);
            var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt-" + mark);
            area.Administrators.Add(farmAdmin);
            var manager = Person(UserRole.FarmManager, "qlt-" + mark);
            manager.OwningFarmAdministratorId = farmAdmin.Id;
            var boxRows = Enumerable.Range(0, boxes)
                .Select(i => new Box { FarmingRowId = row.Id, Code = mark + "-" + i }).ToList();
            db.AddRange(area, row, device, admin, farmAdmin, manager);
            db.AddRange(boxRows);
            db.FarmManagerAssignments.Add(new FarmManagerAssignment
            {
                ManagerUserId = manager.Id,
                FarmingAreaId = area.Id,
                AssignedByUserId = farmAdmin.Id
            });
            await db.SaveChangesAsync();

            var farm = new Farm(db, area.Id, device.Id, device.DeviceCode, Guid.Empty,
                admin.Id, farmAdmin.Id, manager.Id, boxRows.Select(x => x.Id).ToList());
            var railId = await farm.Admin.RegisterAsync(area.Id, device.Id, "RAY-" + mark, null, null);
            farm = farm with { RailId = railId };
            var controller = await farm.Rail();
            controller.LimitsEnabled = true;
            controller.LimitOpen = 0;
            await db.SaveChangesAsync();
            await farm.FarmAdmin.SetLimitsAsync(railId, 800, 600);
            for (var i = 0; i < boxRows.Count; i++)
            {
                await farm.FarmAdmin.AssignSlotAsync(railId, boxRows[i].Id, 0, i);
                await farm.FarmAdmin.ConfirmStopAsync(railId, boxRows[i].Id, 100 + i * 40, 100);
            }
            if (homed)
            {
                var rail = await farm.Rail();
                rail.IsHomed = true;
                rail.LastHomedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            return farm;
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
