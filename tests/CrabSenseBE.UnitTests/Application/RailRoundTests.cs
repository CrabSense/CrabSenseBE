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

public class RailRoundTests
{
    [Fact]
    public async Task A_rack_round_skips_empty_boxes_and_keeps_completed_boxes_after_homing()
    {
        var rig = await Ready("recovery", boxes: 3);
        await using var db = rig.Db;
        var rail = await db.CameraRails.SingleAsync();
        rail.FarmingRowId = await db.FarmingRows.Select(x => x.Id).SingleAsync();
        var now = DateTime.UtcNow;
        rail.LastHomedAt = now.AddSeconds(-30);
        var localOpen = now.AddMinutes(-2).AddHours(7);
        rail.ScheduleRound = RailRig.ManualRound + localOpen.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
        db.AddRange(new[] { 0, 2 }.Select(i => new Crab { BoxId = rig.Boxes[i], Status = CrabStatus.Alive }));
        db.Add(new RailCaptureRun
        {
            CameraRailId = rail.Id, Kind = "scheduled", Phase = "done", BoxId = rig.Boxes[0],
            StartedAt = now.AddMinutes(-1), FinishedAt = now.AddSeconds(-45), MediaAssetId = Guid.NewGuid()
        });
        await db.SaveChangesAsync();
        var desk = Desk(rig, rig.AdminId);
        await desk.RunRailAsync(rail.Id, now);
        rail.CurrentKind.Should().Be("scheduled");
        rail.CurrentBoxId.Should().Be(rig.Boxes[2]);
        (await db.RailCaptureRuns.CountAsync(x => x.Kind == "scheduled" && x.BoxId == rig.Boxes[0])).Should().Be(1);
        (await db.RailCaptureRuns.CountAsync(x => x.BoxId == rig.Boxes[1])).Should().Be(0);

        var current = await db.RailCaptureRuns.SingleAsync(x => x.FinishedAt == null);
        current.StartedAt = now.AddMinutes(-6);
        rail.CurrentPhase = "received";
        rail.ScheduleRound = RailRig.ManualRound + now.AddHours(7).AddMinutes(-16)
            .ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
        await db.SaveChangesAsync();

        await desk.ReportAsync(new RailReport(rig.DeviceCode, "limit_wait", rig.Boxes[2], RunId: current.Id,
            X: 80, Z: 75, LimitsEnabled: true, LimitOpen: 8));
        await desk.RunRailAsync(rail.Id, DateTime.UtcNow.AddSeconds(1));

        rail.CurrentPhase.Should().Be("limit_wait");
        rail.IsHomed.Should().BeTrue();
        current.FinishedAt.Should().BeNull();
        (await db.RailCaptureRequests.CountAsync()).Should().Be(0);
        await desk.ReportAsync(new RailReport(rig.DeviceCode, "limit_continue", rig.Boxes[2], RunId: current.Id,
            X: 80, Z: 75, LimitsEnabled: true, LimitOpen: 0));
        rail.CurrentPhase.Should().Be("received");
        (await db.RailCaptureRuns.SingleAsync(x => x.FinishedAt == null)).Id.Should().Be(current.Id);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task Idle_tick_only_reads_the_last_run_if_eligible_to_return_home(bool homed, int expected)
    {
        var rig = await Ready("idle", home: homed);
        var now = At(2026, 11, 28, 8, 0);
        var boxId = await rig.Db.Boxes.Select(b => b.Id).SingleAsync();
        for (var i = 1; i <= 300; i++)
        {
            var at = now.AddMinutes(-i);
            rig.Db.Add(new RailCaptureRun
            {
                CameraRailId = rig.RailId, BoxId = boxId, StartedAt = at, FinishedAt = at,
                Kind = "immediate", Phase = "done"
            });
            rig.Db.Add(new RailCaptureRequest
            {
                CameraRailId = rig.RailId, BoxId = boxId, RequestedAt = at, ExpiresAt = at, Status = "done"
            });
        }
        await rig.Db.SaveChangesAsync();
        rig.Db.ChangeTracker.Clear();

        await Desk(rig, rig.AdminId).RunRailAsync(rig.RailId, now);

        var loaded = rig.Db.ChangeTracker.Entries<RailCaptureRun>().ToList();
        loaded.Should().HaveCount(expected);
        if (homed) loaded.Single().Entity.StartedAt.Should().Be(now.AddMinutes(-1));
        rig.Db.ChangeTracker.Entries<RailCaptureRequest>().Should().BeEmpty();
    }

    [Fact]
    public void Cluster_merges_overlap_keeps_midnight_and_splits_a_touch()
    {
        var overlap = new[]
        {
            Schedule(8 * 60),
            Schedule(8 * 60 + 10)
        };
        RailDesk.OpenCluster(overlap, At(2026, 11, 28, 8, 15))!.Key.Should().Be("2026-11-28:480");

        var touch = new[]
        {
            Schedule(8 * 60),
            Schedule(8 * 60 + 15)
        };
        RailDesk.OpenCluster(touch, At(2026, 11, 28, 8, 10))!.Key.Should().Be("2026-11-28:480");
        RailDesk.OpenCluster(touch, At(2026, 11, 28, 8, 15))!.Key.Should().Be("2026-11-28:495");

        var saturdayNight = new[] { Schedule(23 * 60 + 50, "0000010") };
        RailDesk.OpenCluster(saturdayNight, At(2026, 11, 29, 0, 2))!.Key.Should().Be("2026-11-28:1430");
        RailDesk.OpenCluster(saturdayNight, At(2026, 11, 29, 0, 6)).Should().BeNull();
        RailDesk.OpenCluster(new[] { Schedule(23 * 60 + 50, "0000001") }, At(2026, 11, 29, 0, 2)).Should().BeNull();
    }

    [Fact]
    public async Task Closed_rail_records_the_window_then_gaps_once()
    {
        var rig = await Ready("gap", home: false);
        await Desk(rig, rig.AdminId).AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await Desk(rig, rig.AdminId).RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        (await rig.Db.CameraRails.SingleAsync()).ScheduleRound.Should().Be("2026-11-28:480");
        (await rig.Db.CameraRails.SingleAsync()).CurrentKind.Should().BeNull();

        await Desk(rig, rig.AdminId).RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 16));
        (await rig.Db.CameraRails.SingleAsync()).ScheduleRound.Should().Be("gap:2026-11-28:480");
        (await rig.Db.RailCaptureRuns.CountAsync(x => x.Phase == "gap")).Should().Be(1);
        (await rig.Db.RailCaptureRequests.CountAsync(x => x.Status == "makeup-waiting")).Should().Be(1);
        (await rig.Db.Alerts.CountAsync(a => a.IncidentType == "capture_gap")).Should().Be(0);

        await Desk(rig, rig.AdminId).RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 20));
        (await rig.Db.RailCaptureRuns.CountAsync()).Should().Be(1);
        (await rig.Db.RailCaptureRequests.CountAsync(x => x.Status == "makeup-waiting")).Should().Be(1);
        (await rig.Db.Alerts.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Touching_clusters_gap_the_old_one_before_the_new_key()
    {
        var rig = await Ready("touch", boxes: 2);
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.AddScheduleAsync(rig.RailId, 8 * 60 + 15, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.MarkStoppedAsync(rig.RailId);
        await desk.AcceptImageAsync(rig.RailId, rig.Boxes[0]);

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 15));
        (await rig.Db.CameraRails.SingleAsync()).ScheduleRound.Should().Be("2026-11-28:495");
        var gap = await rig.Db.RailCaptureRuns.SingleAsync(x => x.Phase == "gap");
        gap.BoxId.Should().Be(rig.Boxes[1]);
        (await rig.Db.RailCaptureRequests.CountAsync(x => x.BoxId == rig.Boxes[1] && x.Status == "makeup-waiting")).Should().Be(1);
        (await rig.Db.Alerts.CountAsync(a => a.IncidentType == "capture_gap")).Should().Be(0);
        (await rig.Db.CameraRails.SingleAsync()).CurrentBoxId.Should().Be(rig.Boxes[0]);
    }

    [Fact]
    public async Task Paused_schedule_writes_no_gaps_and_a_missed_server_does_not_backfill()
    {
        var paused = await Ready("pause");
        await Desk(paused, paused.AdminId).AddScheduleAsync(paused.RailId, 8 * 60, "1111111");
        (await paused.Db.CameraRails.SingleAsync()).SchedulePaused = true;
        await paused.Db.SaveChangesAsync();
        await Desk(paused, paused.AdminId).RunRailAsync(paused.RailId, At(2026, 11, 28, 8, 0));
        await Desk(paused, paused.AdminId).RunRailAsync(paused.RailId, At(2026, 11, 28, 8, 16));
        (await paused.Db.CameraRails.SingleAsync()).ScheduleRound.Should().Be("gap:2026-11-28:480");
        (await paused.Db.RailCaptureRuns.CountAsync()).Should().Be(0);

        var quiet = await Ready("quiet");
        await Desk(quiet, quiet.AdminId).AddScheduleAsync(quiet.RailId, 8 * 60, "1111111");
        await Desk(quiet, quiet.AdminId).RunRailAsync(quiet.RailId, At(2026, 11, 28, 8, 16));
        (await quiet.Db.CameraRails.SingleAsync()).ScheduleRound.Should().BeNullOrEmpty();
        (await quiet.Db.RailCaptureRuns.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Reenabled_box_is_next_and_home_ignores_earlier_runs()
    {
        var rig = await Ready("back", boxes: 2);
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await Desk(rig, rig.ManagerId).PauseBoxAsync(rig.RailId, rig.Boxes[1], true, "tạm");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.MarkStoppedAsync(rig.RailId);
        await desk.AcceptImageAsync(rig.RailId, rig.Boxes[0]);
        await Desk(rig, rig.ManagerId).PauseBoxAsync(rig.RailId, rig.Boxes[1], false, null);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 2));
        (await rig.Db.CameraRails.SingleAsync()).CurrentBoxId.Should().Be(rig.Boxes[1]);

        await desk.MarkStoppedAsync(rig.RailId);
        await desk.AcceptImageAsync(rig.RailId, rig.Boxes[1]);
        await desk.HomeAsync(rig.RailId);
        await desk.MarkHomedAsync(rig.RailId);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 4));
        (await rig.Db.CameraRails.SingleAsync()).CurrentBoxId.Should().Be(rig.Boxes[0]);
    }

    // 2026-12-01 19:10 (+07): chạy lịch ngay và dừng lịch.
    [Fact]
    public async Task Run_now_visits_every_box_without_a_timetable_then_ends()
    {
        var rig = await Ready("now", boxes: 2);
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        await desk.RunScheduleNowAsync(rig.RailId, At(2026, 11, 28, 10, 0));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 10, 1));
        (await rig.Db.CameraRails.SingleAsync()).CurrentBoxId.Should().Be(rig.Boxes[0]);
        (await rig.Db.CameraRails.SingleAsync()).CurrentKind.Should().Be("scheduled");
        await desk.MarkStoppedAsync(rig.RailId);
        await desk.AcceptImageAsync(rig.RailId, rig.Boxes[0]);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 10, 2));
        (await rig.Db.CameraRails.SingleAsync()).CurrentBoxId.Should().Be(rig.Boxes[1]);
        await desk.MarkStoppedAsync(rig.RailId);
        await desk.AcceptImageAsync(rig.RailId, rig.Boxes[1]);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 10, 3));
        // 2026-12-03 17:50 (+07): xong vòng thì camera về (0, 0) rồi mới rảnh.
        (await rig.Db.CameraRails.SingleAsync()).CurrentKind.Should().Be("goto");
        await desk.ReportFromDeviceAsync(rig.DeviceCode, "moved", null);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 10, 4));
        (await rig.Db.CameraRails.SingleAsync()).CurrentKind.Should().BeNull();

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 10, 16));
        (await rig.Db.CameraRails.SingleAsync()).ScheduleRound.Should().StartWith("gap:now:");
        (await rig.Db.RailCaptureRuns.CountAsync(x => x.Phase == "gap")).Should().Be(0);
    }

    [Fact]
    public async Task Stop_schedule_ends_the_round_and_resume_does_not_reopen_it()
    {
        var rig = await Ready("halt", boxes: 2);
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.StopScheduleAsync(rig.RailId);

        var stopped = await rig.Db.CameraRails.SingleAsync();
        stopped.SchedulePaused.Should().BeTrue();
        stopped.CurrentKind.Should().BeNull();
        stopped.ScheduleRound.Should().Be("stopped:2026-11-28:480");
        (await rig.Db.RailCaptureRuns.SingleAsync()).Phase.Should().Be("cleared");

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 1));
        await desk.ResumeAsync(rig.RailId);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 2));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 16));
        (await rig.Db.CameraRails.SingleAsync()).CurrentKind.Should().BeNull();
        (await rig.Db.RailCaptureRuns.CountAsync()).Should().Be(1);

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 29, 8, 0));
        (await rig.Db.CameraRails.SingleAsync()).CurrentBoxId.Should().Be(rig.Boxes[0]);
    }

    [Fact]
    public async Task Run_now_works_again_after_stop_and_resume_and_is_refused_while_paused_or_busy()
    {
        var rig = await Ready("again");
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        await desk.RunScheduleNowAsync(rig.RailId, At(2026, 11, 28, 10, 0));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 10, 0));
        await ((Func<Task>)(() => desk.RunScheduleNowAsync(rig.RailId, At(2026, 11, 28, 10, 1))))
            .Should().ThrowAsync<AppException>().WithMessage("BR-78");

        await desk.StopScheduleAsync(rig.RailId);
        await ((Func<Task>)(() => desk.RunScheduleNowAsync(rig.RailId, At(2026, 11, 28, 10, 2))))
            .Should().ThrowAsync<AppException>().WithMessage(RailRig.PausedMessage);

        await desk.ResumeAsync(rig.RailId);
        await desk.RunScheduleNowAsync(rig.RailId, At(2026, 11, 28, 10, 3));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 10, 3));
        (await rig.Db.CameraRails.SingleAsync()).CurrentBoxId.Should().Be(rig.Boxes[0]);

        await ((Func<Task>)(() => Desk(rig, rig.ManagerId).StopScheduleAsync(rig.RailId)))
            .Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task Cancel_and_home_mark_a_moving_request_cancelled()
    {
        var rig = await Ready("can");
        await Desk(rig, rig.ManagerId).RequestCaptureAsync(rig.RailId, rig.Boxes[0]);
        await Desk(rig, rig.AdminId).StartNextAsync(rig.RailId);
        await Desk(rig, rig.AdminId).CancelAsync(rig.RailId);
        (await rig.Db.RailCaptureRequests.SingleAsync()).Status.Should().Be("cancelled");

        await Desk(rig, rig.ManagerId).RequestCaptureAsync(rig.RailId, rig.Boxes[0]);
        await Desk(rig, rig.AdminId).StartNextAsync(rig.RailId);
        await Desk(rig, rig.AdminId).HomeAsync(rig.RailId);
        await Desk(rig, rig.AdminId).MarkHomedAsync(rig.RailId);
        (await rig.Db.RailCaptureRequests.OrderBy(x => x.RequestedAt).LastAsync()).Status.Should().Be("cancelled");
        (await rig.Db.CameraRails.SingleAsync()).LastHomedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Lost_while_moving_keeps_history_releases_the_job_and_unhomes()
    {
        var rig = await Ready("lost");
        await Desk(rig, rig.ManagerId).RequestCaptureAsync(rig.RailId, rig.Boxes[0]);
        await Desk(rig, rig.AdminId).StartNextAsync(rig.RailId);
        await Desk(rig, rig.AdminId).MarkStoppedAsync(rig.RailId);
        await Desk(rig, rig.AdminId).AcceptImageAsync(rig.RailId, rig.Boxes[0]);
        await Desk(rig, rig.ManagerId).RequestCaptureAsync(rig.RailId, rig.Boxes[0]);
        await Desk(rig, rig.AdminId).StartNextAsync(rig.RailId);
        await Desk(rig, rig.AdminId).ReportFromDeviceAsync(rig.DeviceCode, "lost", rig.Boxes[0]);

        var asks = await rig.Db.RailCaptureRequests.ToListAsync();
        asks.Should().Contain(x => x.Status == "done");
        asks.Should().Contain(x => x.Status == "failed");
        var rail = await rig.Db.CameraRails.SingleAsync();
        rail.CurrentKind.Should().BeNull();
        rail.IsHomed.Should().BeFalse();
        (await rig.Db.RailCaptureRuns.SingleAsync(x => x.Phase == "lost")).Should().NotBeNull();
    }

    [Fact]
    public async Task Stopped_without_an_image_becomes_a_gap_after_five_minutes()
    {
        var rig = await Ready("stop");
        var minute = LocalMinute(DateTime.UtcNow);
        await Desk(rig, rig.AdminId).AddScheduleAsync(rig.RailId, minute, "1111111");
        await Desk(rig, rig.AdminId).RunRailAsync(rig.RailId);
        await Desk(rig, rig.AdminId).MarkStoppedAsync(rig.RailId);
        var rail = await rig.Db.CameraRails.SingleAsync();
        rail.CurrentStoppedAt = DateTime.UtcNow.AddMinutes(-6);
        await rig.Db.SaveChangesAsync();

        await Desk(rig, rig.AdminId).RunRailAsync(rig.RailId);
        rail = await rig.Db.CameraRails.SingleAsync();
        // 2026-12-03 17:50 (+07): lượt lỗi cũng kết thúc vòng, camera được đưa về (0, 0).
        rail.CurrentKind.Should().Be("goto");
        rail.IsHomed.Should().BeTrue();
        (await rig.Db.RailCaptureRuns.SingleAsync(x => x.Kind == "scheduled")).Phase.Should().Be("gap");
        (await rig.Db.Alerts.CountAsync(a => a.Message.Contains("sau khi dừng"))).Should().Be(1);
    }

    [Fact]
    public async Task A_request_saved_while_the_worker_is_writing_is_kept()
    {
        var rig = await Ready("race", home: false);
        var minute = LocalMinute(DateTime.UtcNow);
        await Desk(rig, rig.AdminId).AddScheduleAsync(rig.RailId, minute, "1111111");
        await using var other = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(rig.Name).Options);
        var desk = Desk(rig, rig.AdminId);
        desk.BeforePersistAsync = async ct =>
        {
            other.RailCaptureRequests.Add(new RailCaptureRequest
            {
                CameraRailId = rig.RailId,
                BoxId = rig.Boxes[0],
                RequestedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(5),
                Status = "waiting"
            });
            await other.SaveChangesAsync(ct);
        };
        await desk.RunRailAsync(rig.RailId);
        (await other.RailCaptureRequests.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_failed_rail_does_not_save_its_pending_work_with_the_next_rail()
    {
        var name = Guid.NewGuid().ToString();
        var first = await Ready("bad1", name);
        var second = await Ready("bad2", name);
        var minute = LocalMinute(DateTime.UtcNow);
        await Desk(first, first.AdminId).AddScheduleAsync(first.RailId, minute, "1111111");
        await Desk(second, second.AdminId).AddScheduleAsync(second.RailId, minute, "1111111");
        var seen = 0;
        var desk = Desk(first, first.AdminId);
        desk.BeforePersistAsync = _ =>
        {
            seen++;
            if (seen == 1)
            {
                first.Db.Alerts.Add(new Alert { Message = "dở", IncidentType = "capture_gap", SourceType = "CameraRail" });
                throw new InvalidOperationException("rail failed");
            }
            return Task.CompletedTask;
        };
        await desk.RunDueAsync();
        seen.Should().Be(2);
        (await first.Db.Alerts.CountAsync(a => a.Message == "dở")).Should().Be(0);
        (await first.Db.CameraRails.CountAsync(x => x.ScheduleRound != null && x.ScheduleRound.Contains(':'))).Should().Be(1);
    }

    // 2026-11-29 19:20 (+07): thêm các ca về cảnh báo trùng khóa và ghi hụt sớm hoặc ghi hụt oan.
    // Cơ sở dữ liệu trong bộ nhớ không kiểm chỉ mục duy nhất của Alerts, nên các ca này đếm số dòng.

    [Fact]
    public async Task Open_gap_alert_is_reused_until_it_is_resolved()
    {
        var rig = await Ready("one", home: false);
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 27, 8, 0));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 27, 8, 16));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 16));

        (await rig.Db.Alerts.CountAsync(a => a.IncidentType == "capture_gap")).Should().Be(0);
        (await rig.Db.RailCaptureRuns.CountAsync(x => x.Phase == "gap")).Should().Be(2);
        var waiting = await rig.Db.RailCaptureRequests.CountAsync(x => x.Status == "makeup-waiting");
        waiting.Should().BeGreaterThan(0);
        (await rig.Db.CameraRails.SingleAsync()).ScheduleRound.Should().Be("gap:2026-11-28:480");

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 20));
        (await rig.Db.RailCaptureRequests.CountAsync(x => x.Status == "makeup-waiting")).Should().Be(waiting);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 29, 8, 0));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 29, 8, 16));
        (await rig.Db.RailCaptureRuns.CountAsync(x => x.Phase == "gap")).Should().Be(3);
        (await rig.Db.RailCaptureRequests.CountAsync(x => x.Status == "makeup-waiting")).Should().BeGreaterThan(0);
        (await rig.Db.Alerts.CountAsync(a => a.IncidentType == "capture_gap")).Should().Be(0);
    }

    [Fact]
    public async Task Last_failed_capture_adds_to_the_open_gap_alert()
    {
        var rig = await Ready("fail");
        var desk = Desk(rig, rig.AdminId);
        await desk.SetCaptureAsync(rig.RailId, 40, 300, false, 0);
        for (var i = 0; i < 2; i++)
        {
            await Desk(rig, rig.ManagerId).RequestCaptureAsync(rig.RailId, rig.Boxes[0]);
            await desk.StartNextAsync(rig.RailId);
            await desk.ReportFromDeviceAsync(rig.DeviceCode, "fail", rig.Boxes[0]);
        }

        (await rig.Db.Alerts.SingleAsync()).OccurrenceCount.Should().Be(2);
        (await rig.Db.CameraRails.SingleAsync()).CurrentKind.Should().BeNull();
    }

    [Fact]
    public async Task Image_timeout_and_window_end_in_one_tick_share_one_alert()
    {
        var rig = await Ready("same", boxes: 2);
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.MarkStoppedAsync(rig.RailId);
        (await rig.Db.CameraRails.SingleAsync()).CurrentStoppedAt = At(2026, 11, 28, 8, 1);
        await rig.Db.SaveChangesAsync();

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 16));
        var alert = await rig.Db.Alerts.SingleAsync();
        alert.IncidentType.Should().Be("capture_gap");
        alert.OccurrenceCount.Should().Be(1);
        alert.Message.Contains("sau khi dừng").Should().BeTrue();
        alert.Message.Contains("hết cửa sổ").Should().BeFalse();
        (await rig.Db.RailCaptureRuns.CountAsync(x => x.Phase == "gap")).Should().Be(2);
    }

    [Fact]
    public async Task Disabling_the_schedule_inside_the_window_writes_no_gaps()
    {
        var rig = await Ready("off", home: false);
        var desk = Desk(rig, rig.AdminId);
        var id = await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.UpdateScheduleAsync(rig.RailId, id, 8 * 60, "1111111", false);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 5));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 20));

        (await rig.Db.CameraRails.SingleAsync()).ScheduleRound.Should().BeNullOrEmpty();
        (await rig.Db.RailCaptureRuns.CountAsync()).Should().Be(0);
        (await rig.Db.Alerts.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task An_earlier_overlapping_schedule_keeps_the_same_window()
    {
        var rig = await Ready("early", home: false);
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.AddScheduleAsync(rig.RailId, 7 * 60 + 50, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 5));
        (await rig.Db.CameraRails.SingleAsync()).ScheduleRound.Should().Be("2026-11-28:480");
        (await rig.Db.RailCaptureRuns.CountAsync()).Should().Be(0);

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 16));
        (await rig.Db.RailCaptureRuns.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Disabling_the_first_schedule_of_a_merged_window_does_not_repeat_boxes()
    {
        var rig = await Ready("merge", boxes: 2);
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        var first = await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.AddScheduleAsync(rig.RailId, 8 * 60 + 10, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        (await rig.Db.CameraRails.SingleAsync()).ScheduleRound.Should().Be("2026-11-28:480|25");
        await desk.MarkStoppedAsync(rig.RailId);
        await desk.AcceptImageAsync(rig.RailId, rig.Boxes[0]);

        await desk.UpdateScheduleAsync(rig.RailId, first, 8 * 60, "1111111", false);
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 12));
        (await rig.Db.CameraRails.SingleAsync()).CurrentBoxId.Should().Be(rig.Boxes[1]);
        await desk.MarkStoppedAsync(rig.RailId);
        await desk.AcceptImageAsync(rig.RailId, rig.Boxes[1]);

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 26));
        // 2026-12-03 17:50 (+07): thêm một lượt "goto" đưa camera về (0, 0); số lượt chụp vẫn là 2.
        (await rig.Db.RailCaptureRuns.CountAsync(x => x.Kind == "scheduled")).Should().Be(2);
        (await rig.Db.Alerts.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_box_captured_before_homing_is_not_recorded_as_missed()
    {
        var rig = await Ready("rehome", boxes: 2);
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.MarkStoppedAsync(rig.RailId);
        await desk.AcceptImageAsync(rig.RailId, rig.Boxes[0]);
        await PlaceHome(rig, At(2026, 11, 28, 8, 5));

        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 16));
        var gap = await rig.Db.RailCaptureRuns.SingleAsync(x => x.Phase == "gap");
        gap.BoxId.Should().Be(rig.Boxes[1]);
    }

    // 2026-11-29 19:21 (+07): cảnh báo khi mất liên lạc, và kiểm lại trường hợp kiosk im lặng.
    [Fact]
    public async Task Lost_report_raises_one_alert_that_is_reused()
    {
        var rig = await Ready("away");
        var desk = Desk(rig, rig.AdminId);
        await desk.ReportFromDeviceAsync(rig.DeviceCode, "lost", null);
        await desk.LostServerAsync(rig.RailId);

        var alert = await rig.Db.Alerts.SingleAsync();
        alert.IncidentType.Should().Be("rail_lost");
        alert.OccurrenceCount.Should().Be(2);
        alert.Message.Contains("tạm dừng").Should().BeTrue();
        (await rig.Db.CameraRails.SingleAsync()).SchedulePaused.Should().BeTrue();
    }

    [Fact]
    public async Task Lost_alert_stays_apart_from_the_open_gap_alert()
    {
        var rig = await Ready("apart", home: false);
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 16));
        await desk.LostServerAsync(rig.RailId);

        (await rig.Db.Alerts.CountAsync()).Should().Be(1);
        (await rig.Db.Alerts.SingleAsync()).IncidentType.Should().Be("rail_lost");
        (await rig.Db.RailCaptureRuns.CountAsync(x => x.Phase == "gap")).Should().Be(1);
        (await rig.Db.RailCaptureRequests.CountAsync(x => x.Status == "makeup-waiting")).Should().Be(1);
    }

    [Fact]
    public async Task A_silent_kiosk_still_ends_in_a_gap_alert()
    {
        var rig = await Ready("mute", boxes: 2);
        await PlaceHome(rig, At(2026, 11, 28, 7, 0));
        var desk = Desk(rig, rig.AdminId);
        await desk.AddScheduleAsync(rig.RailId, 8 * 60, "1111111");
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 0));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 6));
        await desk.RunRailAsync(rig.RailId, At(2026, 11, 28, 8, 16));

        // Hộp đang chụp dở là "không rõ", chỉ hộp chưa tới lượt mới ghi hụt.
        // Cảnh báo chỉ gửi sau khi lượt chụp bù cũng thất bại.
        (await rig.Db.Alerts.CountAsync(a => a.IncidentType == "capture_gap")).Should().Be(0);
        (await rig.Db.RailCaptureRuns.SingleAsync(x => x.Phase == "unknown")).BoxId.Should().Be(rig.Boxes[0]);
        (await rig.Db.RailCaptureRuns.SingleAsync(x => x.Phase == "gap")).BoxId.Should().Be(rig.Boxes[1]);
        (await rig.Db.RailCaptureRequests.CountAsync(x => x.Status == "makeup-waiting")).Should().BeGreaterThan(0);
    }

    // 2026-11-29 20:15 (+07): đặt thẳng trạng thái đã về gốc, không sinh lượt chạy.
    private static async Task PutHome(AppDbContext db)
    {
        var rail = await db.CameraRails.SingleAsync(x => !x.IsHomed);
        rail.IsHomed = true;
        rail.LastHomedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private static async Task PlaceHome(ReadyRig rig, DateTime at)
    {
        (await rig.Db.CameraRails.SingleAsync()).LastHomedAt = at;
        await rig.Db.SaveChangesAsync();
    }

    private static RailCaptureSchedule Schedule(int minute, string days = "1111111")
        => new() { Enabled = true, MinuteOfDay = minute, Days = days };

    private static int LocalMinute(DateTime utc)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone());
        return local.Hour * 60 + local.Minute;
    }

    private static DateTime At(int year, int month, int day, int hour, int minute)
        => TimeZoneInfo.ConvertTimeToUtc(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified), Zone());

    private static TimeZoneInfo Zone()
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

    private static async Task<ReadyRig> Ready(string mark, bool home = true, int boxes = 1)
        => await Ready(mark, Guid.NewGuid().ToString(), home, boxes);

    private static async Task<ReadyRig> Ready(string mark, string database, bool home = true, int boxes = 1)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(database).Options);
        var area = new FarmingArea { Code = "AREA-" + mark, Name = mark };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "DAY-" + mark, Name = mark };
        var device = new Device { DeviceCode = "RailCam-" + mark, FarmingAreaId = area.Id, DeviceType = "esp32" };
        var admin = Person(UserRole.SystemAdministrator, "qtht-" + mark);
        var farmAdmin = Person(UserRole.FarmAdministrator, "qtvt-" + mark);
        area.Administrators.Add(farmAdmin);
        var manager = Person(UserRole.FarmManager, "qlt-" + mark);
        manager.OwningFarmAdministratorId = farmAdmin.Id;
        var boxRows = Enumerable.Range(0, boxes).Select(i => new Box { FarmingRowId = row.Id, Code = mark + "-" + i }).ToList();
        db.AddRange(area, row, device, admin, farmAdmin, manager);
        db.AddRange(boxRows);
        db.FarmManagerAssignments.Add(new FarmManagerAssignment
        {
            ManagerUserId = manager.Id,
            FarmingAreaId = area.Id,
            AssignedByUserId = farmAdmin.Id
        });
        await db.SaveChangesAsync();
        var railId = await new RailDesk(new UnitOfWork(db), new FixedUser(admin.Id))
            .RegisterAsync(area.Id, device.Id, "RAY-" + mark);
        var rail = await db.CameraRails.SingleAsync(x => x.Id == railId);
        rail.LimitsEnabled = true;
        rail.LimitOpen = 0;
        await db.SaveChangesAsync();
        var desk = new RailDesk(new UnitOfWork(db), new FixedUser(farmAdmin.Id));
        await desk.SetLimitsAsync(railId, 800, 600);
        for (var i = 0; i < boxRows.Count; i++)
            await desk.AssignSlotAsync(railId, boxRows[i].Id, i / rail.ColumnCount, i % rail.ColumnCount);
        for (var i = 0; i < boxRows.Count; i++)
            await desk.ConfirmStopAsync(railId, boxRows[i].Id, 100 + i * 40, 100);
        if (home)
            await PutHome(db);
        await desk.ResumeAsync(railId);
        return new ReadyRig(db, database, farmAdmin.Id, manager.Id, railId, device.DeviceCode, boxRows.Select(x => x.Id).ToList());
    }

    private static RailDesk Desk(ReadyRig rig, Guid userId) => new(new UnitOfWork(rig.Db), new FixedUser(userId));

    private static AppUser Person(UserRole role, string name) => new()
    {
        Username = name,
        Email = name + "@trang.local",
        PasswordHash = "x",
        FullName = name,
        Role = role,
        IsActive = true
    };

    private sealed record ReadyRig(
        AppDbContext Db,
        string Name,
        Guid AdminId,
        Guid ManagerId,
        Guid RailId,
        string DeviceCode,
        IReadOnlyList<Guid> Boxes);

    private sealed class FixedUser(Guid userId) : ICurrentUserService
    {
        public Guid UserId => userId;
        public bool IsAuthenticated => true;
    }
}
