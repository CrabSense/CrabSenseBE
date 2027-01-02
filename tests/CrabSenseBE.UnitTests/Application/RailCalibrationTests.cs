using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public class RailCalibrationTests : IDisposable
{
    [Theory]
    [InlineData(5, 119, 124, true)]
    [InlineData(5, 119, 0, false)]
    [InlineData(7, 119, 124, false)]
    [InlineData(2, 119, 124, false)]
    public void Point_move_can_leave_home_switches_but_cannot_move_into_an_open_edge(
        int mask, int targetX, int targetZ, bool allowed)
    {
        var home = new CameraRail
        {
            FarmingRowId = Guid.NewGuid(), IsHomed = true, LimitOpen = mask,
            PositionXmm = 0, PositionZmm = 0, TargetXmm = targetX, TargetZmm = targetZ
        };
        Assert.Equal(allowed, RailDesk.LeavesOpenLimits(home));
    }

    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FarmKiosk kiosk = new() { Code = "K1", Status = "Online", LastSeenAt = DateTime.UtcNow };
    private readonly Device board = new()
    {
        DeviceType = "esp32-rail", DeviceCode = "RailCam-CAL", MacAddress = "10:20:30:40:AA:11",
        Status = DeviceStatus.Online, EdgeState = "Approved", LastSeenAt = DateTime.UtcNow
    };
    private readonly CameraRail rail = new() { Code = "A1", TierCount = 3, ColumnCount = 5, LimitsEnabled = true, LimitOpen = 0 };
    private readonly AppUser admin = new() { Role = UserRole.FarmAdministrator, IsActive = true };
    private readonly RailBoxSlot[] slots;
    private RailDesk Owner(IConfiguration? configuration = null) => new(new UnitOfWork(db),
        Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == admin.Id), configuration: configuration);
    private RailDesk Kiosk => new(new UnitOfWork(db));

    public RailCalibrationTests()
    {
        var area = new FarmingArea { Name = "Khu A", Code = "A" };
        area.Administrators.Add(admin);
        var row = new FarmingRow { Name = "Kệ A", Code = "KA", FarmingAreaId = area.Id, TierCount = 3, ColumnCount = 5 };
        rail.FarmingAreaId = kiosk.FarmingAreaId = area.Id;
        board.FarmingAreaId = area.Id;
        rail.KioskId = board.KioskId = kiosk.Id;
        rail.ControllerDeviceId = board.Id;
        rail.FarmingRowId = row.Id;
        db.AddRange(area, row, admin, kiosk, board, rail);
        slots = Enumerable.Range(0, 15).Select(i =>
        {
            var box = new Box { Code = $"B{i+1}", FarmingRowId = row.Id, TierNumber = i / 5 + 1, ColumnNumber = i % 5 + 1 };
            db.Add(box);
            return new RailBoxSlot { CameraRailId = rail.Id, BoxId = box.Id, Tier = i / 5, Column = i % 5 };
        }).ToArray();
        db.AddRange(slots);
        db.SaveChanges();
    }

    private async Task<RailGridCalibration> Home()
    {
        await Owner().HomeAsync(rail.Id);
        Assert.False(rail.IsHomed);
        Assert.True(rail.SchedulePaused);
        var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
        Assert.Equal("home", job!.Kind);
        Assert.NotNull(job.RunId);
        await Kiosk.ReportAsync(new(board.DeviceCode, "homed", RunId: job.RunId, X: 0, Z: 0));
        Assert.True(rail.IsHomed);
        await Owner().SetLimitsAsync(rail.Id, 1800, 900);
        return new(3, 5, rail.LastHomedAt!.Value, new(100, 150), new(1500, 154), new(102, 750));
    }

    [Fact]
    public async Task CalibrateAndVisitEveryBoxWithoutChangingSlotsOrTakingPhotos()
    {
        var cells = slots.Select(s => (s.Id, s.BoxId, s.Tier, s.Column)).ToArray();
        await Owner().CalibrateGridAsync(rail.Id, await Home());
        Assert.Equal("Calibrated", (await Owner().StatusAsync(rail.Id)).CalibrationStatus);
        foreach (var (id, box, tier, column) in cells)
        {
            var slot = await db.RailBoxSlots.AsNoTracking().SingleAsync(s => s.Id == id);
            Assert.Equal((box, tier, column, "valid"), (slot.BoxId, slot.Tier, slot.Column, slot.StopStatus));
            Assert.Equal(100 + column * 350m + tier, slot.StopXmm);
            Assert.Equal(150 + tier * 300m + column, slot.StopZmm);
            await Owner().MoveToBoxAsync(rail.Id, box);
            var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
            Assert.Equal("goto", job!.Kind);
            Assert.Equal((slot.StopXmm, slot.StopZmm), (job.X, job.Z));
            await Kiosk.ReportAsync(new(board.DeviceCode, "moved", RunId: job.RunId, X: job.X, Z: job.Z));
            Assert.Equal((job.X, job.Z), (rail.PositionXmm, rail.PositionZmm));
        }
        Assert.Empty(db.MediaAssets);
        Assert.Equal(16, await db.RailCaptureRuns.CountAsync(r => r.Phase == "done"));
        await Owner().MoveToAsync(rail.Id, 802.5m, 452);
        var tweak = await Kiosk.JobForDeviceAsync(board.DeviceCode);
        await Kiosk.ReportAsync(new(board.DeviceCode, "moved", RunId: tweak!.RunId, X: tweak.X, Z: tweak.Z));
        await Owner().ConfirmStopAsync(rail.Id, slots[7].BoxId, 802.5m, 452);
        Assert.Equal(802.5m, slots[7].StopXmm);
        await Assert.ThrowsAsync<AppException>(() => Owner().ConfirmStopAsync(rail.Id, slots[0].BoxId, 802.5m, 452));
        await Owner().ClearStopAsync(rail.Id, slots[7].BoxId);
        Assert.Equal("Partial", rail.CalibrationStatus);
        Assert.Equal(15, await db.RailBoxSlots.CountAsync());
        await Assert.ThrowsAsync<AppException>(() => Owner().MoveToBoxAsync(rail.Id, slots[7].BoxId));
    }

    [Fact]
    public async Task RejectsOfflineDisabledBusyAndUnconfirmedMotion()
    {
        var config = new ConfigurationManager { ["EdgeSync:ControlDisabled"] = "true" };
        Assert.True((await Owner(config).StatusAsync(rail.Id)).ControlDisabled);
        await Assert.ThrowsAsync<AppException>(() => Owner(config).HomeAsync(rail.Id));
        kiosk.LastSeenAt = DateTime.UtcNow.AddMinutes(-10);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => Owner().HomeAsync(rail.Id));
        kiosk.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => Owner().MoveToAsync(rail.Id, 100, 100));
        Assert.Null(rail.CurrentKind);
        await Owner().HomeAsync(rail.Id);
        await Assert.ThrowsAsync<AppException>(() => Owner().HomeAsync(rail.Id));
        await Assert.ThrowsAsync<AppException>(() => Owner().MarkHomedAsync(rail.Id));
        var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
        await Assert.ThrowsAsync<AppException>(() => Kiosk.ReportAsync(new(board.DeviceCode, "homed", X: 0, Z: 0)));
        await Assert.ThrowsAsync<AppException>(() => Kiosk.ReportAsync(new(board.DeviceCode, "homed", RunId: Guid.NewGuid(), X: 0, Z: 0)));
        await Kiosk.ReportAsync(new(board.DeviceCode, "homed", RunId: job!.RunId, X: 80, Z: 0));
        Assert.False(rail.IsHomed);
        Assert.True(rail.InError);
        await Home();
        await Owner().MoveToAsync(rail.Id, 123, 456);
        var move = await Kiosk.JobForDeviceAsync(board.DeviceCode);
        await Kiosk.ReportAsync(new(board.DeviceCode, "moved", RunId: move!.RunId, X: 123, Z: 400));
        Assert.False(rail.IsHomed);
        Assert.Equal("fault", (await db.RailCaptureRuns.SingleAsync(r => r.Id == move.RunId)).Phase);
    }

    [Fact]
    public async Task InvalidGridOrStaleSlotDoesNotWriteAnyCoordinates()
    {
        var grid = await Home();
        foreach (var bad in new[] { grid with { Tiers = 4 }, grid with { UpperLeft = null },
            grid with { LastHomedAt = default }, grid with { LowerRight = new(90, 150) },
            grid with { UpperLeft = new(-1, 750) }, grid with { LowerRight = new(1800, 150) } })
            await Assert.ThrowsAsync<AppException>(() => Owner().CalibrateGridAsync(rail.Id, bad));
        slots[0].Tier = 2;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => Owner().CalibrateGridAsync(rail.Id, grid));
        Assert.All(await db.RailBoxSlots.AsNoTracking().ToListAsync(), s => Assert.Null(s.StopXmm));
        Assert.Equal("Unverified", rail.CalibrationStatus);
    }

    [Fact]
    public async Task MachineProgressAndArrivalUsePositiveRightAndUpForLinkedRows()
    {
        await Home();
        await Owner().MoveToAsync(rail.Id, 200, 250);
        var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);

        await Kiosk.ReportMachineAsync(new(board.DeviceCode, "position", RunId: job!.RunId, X: -50, Z: -125));
        Assert.Equal((50m, 125m), (rail.PositionXmm!.Value, rail.PositionZmm!.Value));

        await Kiosk.ReportMachineAsync(new(board.DeviceCode, "moved", RunId: job.RunId, X: -200, Z: -250));
        Assert.Equal((200m, 250m), (rail.PositionXmm!.Value, rail.PositionZmm!.Value));
        Assert.True(rail.IsHomed);
        Assert.Null(rail.CurrentKind);
    }

    [Fact]
    public async Task LinkedRailAcceptsCompletionOfTheActiveRelativeJog()
    {
        await Home();
        await Owner().JogAsync(rail.Id, "x", -217);
        var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
        Assert.Equal("manual", job!.Kind);
        Assert.NotNull(job.RunId);

        await Assert.ThrowsAsync<AppException>(() => Kiosk.ReportMachineAsync(
            new(board.DeviceCode, "moved", RunId: Guid.NewGuid(), X: -217, Z: 0)));
        await Kiosk.ReportMachineAsync(new(board.DeviceCode, "moved", RunId: job.RunId, X: -217, Z: 0));

        Assert.Null(rail.CurrentKind);
        Assert.True(rail.IsHomed);
        Assert.Equal(217m, rail.PositionXmm);
        Assert.Equal(0m, rail.PositionZmm);
    }

    [Fact]
    public async Task LimitStopEndsMotionAndKeepsConfirmedOrigin()
    {
        await Home();
        var homedAt = rail.LastHomedAt;
        await Owner().MoveToAsync(rail.Id, 200, 250);
        var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);

        await Kiosk.ReportMachineAsync(new(board.DeviceCode, "limit_stopped",
            RunId: job!.RunId, X: -50, Z: -125, Reason: "Biên trên", LimitOpen: 8));

        Assert.Equal((50m, 125m), (rail.PositionXmm!.Value, rail.PositionZmm!.Value));
        Assert.True(rail.IsHomed);
        Assert.Equal(homedAt, rail.LastHomedAt);
        Assert.Null(rail.CurrentKind);
        Assert.Equal("Biên trên", rail.FaultReason);
    }

    [Fact]
    public async Task ExpiredCommandCannotRunAfterReconnect()
    {
        await Owner().HomeAsync(rail.Id);
        rail.CurrentLeasedAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        Assert.Null(await Kiosk.JobForDeviceAsync(board.DeviceCode));
        Assert.Null(rail.CurrentKind);
        Assert.False(rail.IsHomed);
    }

    [Fact]
    public async Task CancelledMotionAndLateProgressCannotSupplyANewCalibrationPoint()
    {
        await Home();
        await Kiosk.ReportAsync(new(board.DeviceCode, "position", X: 98, Z: 33));
        Assert.Equal(0m, rail.PositionXmm);
        await Owner().MoveToAsync(rail.Id, 200, 250);
        var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
        await Owner().CancelAsync(rail.Id);
        Assert.False(rail.IsHomed);
        await Assert.ThrowsAsync<AppException>(() => Kiosk.ReportAsync(
            new(board.DeviceCode, "moved", RunId: job!.RunId, X: 200, Z: 250)));
        await Assert.ThrowsAsync<AppException>(() => Owner().ConfirmStopAsync(rail.Id, slots[0].BoxId, 0, 0));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(1, 5)]
    public async Task OnlyDistinctReferencesAreRequiredForShortRacks(int tiers, int columns)
    {
        var grid = await Home();
        var row = await db.FarmingRows.SingleAsync();
        row.TierCount = rail.TierCount = tiers;
        row.ColumnCount = rail.ColumnCount = columns;
        var outside = slots.Where(s => s.Tier >= tiers || s.Column >= columns).ToList();
        db.RailBoxSlots.RemoveRange(outside);
        db.Boxes.RemoveRange((await db.Boxes.ToListAsync()).Where(b => outside.Any(s => s.BoxId == b.Id)));
        await db.SaveChangesAsync();
        await Owner().CalibrateGridAsync(rail.Id, grid with
        {
            Tiers = tiers, Columns = columns, UpperLeft = tiers > 1 ? grid.UpperLeft : null,
            LowerRight = columns > 1 ? grid.LowerRight : null
        });
        var stops = await db.RailBoxSlots.AsNoTracking().ToListAsync();
        Assert.Equal(tiers * columns, stops.Count);
        Assert.All(stops, s => Assert.Equal("valid", s.StopStatus));
        Assert.Equal((100m, 150m), (stops.Single(s => s.Tier == 0 && s.Column == 0).StopXmm!.Value,
            stops.Single(s => s.Tier == 0 && s.Column == 0).StopZmm!.Value));
    }

    private RailPreviewTarget PreviewTarget(int i)
        => new(slots[i].BoxId, i / 5, i % 5, slots[i].StopXmm!.Value, slots[i].StopZmm!.Value,
            rail.LastHomedAt!.Value, slots.Length);

    [Fact]
    public void PreviewMoltIsTemporaryAndCannotFollowAnotherUserRunOrCrab()
    {
        var now = DateTime.UtcNow;
        var preview = new RailPreviewStore(() => now);
        var crab = Guid.NewGuid();
        var target = new RailPreviewTarget(Guid.NewGuid(), 1, 2, 430, 210, now, 15);
        var pair = new RailPreviewPair(target.BoxId, Guid.NewGuid(), Guid.NewGuid(), now, [1], [2]);
        preview.MarkDelivered(rail.Id, admin.Id, pair.PreviousRunId, target, pair.Previous, crab);
        preview.MarkDelivered(rail.Id, admin.Id, pair.CurrentRunId, target, pair.Current, crab);
        var result = new PreviewMoltResult("stillMolt", new("molt", .99m, 2), new("molt", .99m, 2), "test");
        preview.RecordComparison(rail.Id, admin.Id, pair, result with { Decision = "review" });
        Assert.Empty(preview.MoltPreviews(admin.Id));
        preview.RecordComparison(rail.Id, admin.Id, pair, result);
        preview.MarkDelivered(rail.Id, admin.Id, pair.CurrentRunId, target, pair.Current, crab);
        Assert.Equal(crab, preview.MoltPreviews(admin.Id)[target.BoxId].CrabId);
        Assert.Empty(preview.MoltPreviews(Guid.NewGuid()));
        now += AiMoltingCycle.Window;
        Assert.Empty(preview.MoltPreviews(admin.Id));
        var next = Guid.NewGuid();
        preview.MarkDelivered(rail.Id, admin.Id, next, target, [3], Guid.NewGuid());
        preview.RecordComparison(rail.Id, admin.Id, pair, result);
        Assert.Empty(preview.MoltPreviews(admin.Id));
        Assert.Null(preview.MatchedTarget(rail.Id, admin.Id, pair with
        {
            PreviousRunId = pair.CurrentRunId, CurrentRunId = next, Previous = pair.Current, Current = [3]
        }));
    }

    [Fact]
    public void PreviewComparisonIsScopedToOperatorRailAndLatestTwoMatchingVisits()
    {
        var preview = new RailPreviewStore();
        var user = Guid.NewGuid();
        var target = new RailPreviewTarget(Guid.NewGuid(), 1, 2, 430, 210, DateTime.UtcNow, 15);
        var pair = new RailPreviewPair(target.BoxId, Guid.NewGuid(), Guid.NewGuid(), target.LastHomedAt, [1], [2]);

        preview.MarkDelivered(rail.Id, user, pair.PreviousRunId, target, pair.Previous);
        Assert.Null(preview.MatchedTarget(rail.Id, user, pair));
        preview.MarkDelivered(rail.Id, user, pair.CurrentRunId, target, pair.Current);
        Assert.Equal(target, preview.MatchedTarget(rail.Id, user, pair));
        Assert.Null(preview.MatchedTarget(rail.Id, Guid.NewGuid(), pair));
        Assert.Null(preview.MatchedTarget(Guid.NewGuid(), user, pair));

        var third = pair with { PreviousRunId = pair.CurrentRunId, CurrentRunId = Guid.NewGuid(), Previous = pair.Current, Current = [3] };
        preview.MarkDelivered(rail.Id, user, third.CurrentRunId, target, third.Current);
        Assert.Null(preview.MatchedTarget(rail.Id, user, pair));
        Assert.Equal(target, preview.MatchedTarget(rail.Id, user, third));

        var moved = third with { PreviousRunId = third.CurrentRunId, CurrentRunId = Guid.NewGuid(), Previous = third.Current, Current = [4] };
        preview.MarkDelivered(rail.Id, user, moved.CurrentRunId, target with { Column = 3 }, moved.Current);
        Assert.Null(preview.MatchedTarget(rail.Id, user, moved));
    }

    [Fact]
    public async Task TwoPreviewScansReportOnlyTheMatchingOneBasedBoxesInTheSimulation()
    {
        rail.SettleMs = 0;
        await Owner().CalibrateGridAsync(rail.Id, await Home());
        var store = new RailPreviewStore();
        var detector = new Mock<ICrabMoltingDetectionClient>();
        detector.Setup(d => d.ComparePreviewAsync(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((byte[] before, byte[] after, CancellationToken _) =>
                after[2] is 0 or 7 or 14
                    ? new PreviewMoltResult("newMolt", new("normal", .99m, 1), new("molt", .98m, 2), "fixture")
                    : new PreviewMoltResult("normal", new("normal", .99m, 1), new("normal", .97m, 1), "fixture"));
        var service = new FarmingService(new UnitOfWork(db), Mock.Of<IBoxQrService>(), Mock.Of<IPublicImageStorage>(),
            Mock.Of<ICurrentUserService>(u => u.UserId == admin.Id && u.IsAuthenticated), railPreviews: store);
        foreach (var slot in slots)
            db.Add(new Crab { BoxId = slot.BoxId, StockedAt = DateTime.UtcNow.AddDays(-1), Status = CrabStatus.Alive });
        await db.SaveChangesAsync();
        var first = new Dictionary<Guid, (Guid Run, byte[] Jpeg)>();
        for (byte pass = 0; pass < 2; pass++)
        for (byte i = 0; i < slots.Length; i++)
        {
            var target = PreviewTarget(i);
            var visit = await Owner().StartPreviewAsync(rail.Id, target, store);
            var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
            await Kiosk.ReportAsync(new(board.DeviceCode, "moved", RunId: job!.RunId, X: job.X, Z: job.Z));
            Assert.Equal("waiting", (await Owner().ReadPreviewAsync(rail.Id, visit.RunId, store)).Phase);
            Assert.True(store.OnJobPoll(rail.Id, true));
            byte[] jpeg = [0xff, 0xd8, i, pass, 0xff, 0xd9];
            Assert.True(store.Put(rail.Id, jpeg));
            Assert.Equal("ready", (await Owner().ReadPreviewAsync(rail.Id, visit.RunId, store)).Phase);
            if (pass == 0) first[target.BoxId] = (visit.RunId, jpeg);
            else
            {
                var before = first[target.BoxId];
                await Owner().ComparePreviewsAsync(rail.Id,
                    new(target.BoxId, before.Run, visit.RunId, target.LastHomedAt, before.Jpeg, jpeg),
                    store, detector.Object, CancellationToken.None);
            }
        }
        var boxes = (await service.GetBoxesAsync(new BoxFilter())).Data!.Items.ToList();
        Assert.Equal(15, boxes.Count);
        Assert.Equal(new[] { "B1", "B8", "B15" }, boxes.Where(b => b.HasMoltAlert)
            .OrderBy(b => b.TierNumber).Select(b => b.Code));
        Assert.Empty(db.MediaAssets);
        Assert.Empty(db.Alerts);
    }

    [Fact]
    public async Task PreviewFifteenStopsRequiresFreshIdleFramesAndCreatesNoMedia()
    {
        rail.SettleMs = 0;
        await Owner().CalibrateGridAsync(rail.Id, await Home());
        var preview = new RailPreviewStore();
        preview.Ask(rail.Id);
        foreach (var i in new[] { 0, 1, 2, 3, 4, 9, 8, 7, 6, 5, 10, 11, 12, 13, 14 })
        {
            var target = PreviewTarget(i);
            var visit = await Owner().StartPreviewAsync(rail.Id, target, preview);
            Task<RailPreviewStep> Read() => Owner().ReadPreviewAsync(rail.Id, visit.RunId, preview);
            var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
            Assert.Equal("goto", job!.Kind);
            Assert.Null(job.BoxId);
            Assert.Equal(visit.RunId, job.RunId);
            Assert.Equal((target.X, target.Z), (job.X!.Value, job.Z!.Value));
            Assert.Equal("moving", (await Read()).Phase);
            preview.Put(rail.Id, [1, 2, 3]);
            await Kiosk.ReportAsync(new(board.DeviceCode, "moved", RunId: job.RunId, X: job.X, Z: job.Z));
            Assert.Equal("waiting", (await Read()).Phase);
            preview.OnJobPoll(rail.Id, false);
            preview.Put(rail.Id, [4, 5, 6]);
            Assert.Equal("waiting", (await Read()).Phase);
            Assert.True(preview.OnJobPoll(rail.Id, true));
            byte[] jpeg = [0xff, 0xd8, (byte)i, 0xff, 0xd9];
            Assert.True(preview.Put(rail.Id, jpeg));
            var frame = await Read();
            Assert.Equal("ready", frame.Phase);
            Assert.Equal(target.BoxId, frame.BoxId);
            Assert.Equal(Convert.ToBase64String(jpeg), frame.JpegBase64);
            Assert.NotNull(frame.TakenAt);
        }
        Assert.Empty(db.MediaAssets);
        Assert.Empty(db.RailCaptureRequests);
        Assert.Equal(15, db.RailCaptureRuns.Count(r => r.Kind == "goto" && r.Phase == "done" && r.MediaAssetId == null));
    }

    [Fact]
    public async Task PreviewStopsOnChangedRackOrWrongPositionAndCancelsOnlyItsOwnRun()
    {
        await Owner().CalibrateGridAsync(rail.Id, await Home());
        var preview = new RailPreviewStore();
        var target = PreviewTarget(0);
        Task<RailPreviewStep> Start(RailPreviewTarget t) => Owner().StartPreviewAsync(rail.Id, t, preview);
        await Assert.ThrowsAsync<AppException>(() => Start(target with { Count = 14 }));
        await Assert.ThrowsAsync<AppException>(() => Start(target with { X = 1 }));
        await Assert.ThrowsAsync<AppException>(() => Start(target with { LastHomedAt = DateTime.MinValue }));
        slots[14].Paused = true;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => Start(target));
        slots[14].Paused = false;
        await db.SaveChangesAsync();
        var first = await Start(target);
        await Owner().EndPreviewAsync(rail.Id, first.RunId, preview);
        Assert.Null(rail.CurrentKind);
        var second = await Start(target);
        await Owner().EndPreviewAsync(rail.Id, first.RunId, preview);
        var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
        Assert.Equal(second.RunId, job!.RunId);
        await Kiosk.ReportAsync(new(board.DeviceCode, "moved", RunId: job.RunId, X: 0, Z: 0));
        await Assert.ThrowsAsync<AppException>(() => Owner().ReadPreviewAsync(rail.Id, second.RunId, preview));
        Assert.False(preview.Wanted(rail.Id));
    }

    [Fact]
    public async Task OneShotPreviewWaitsForSettlingAndDoesNotKeepAskingForPictures()
    {
        rail.SettleMs = 500;
        await Owner().CalibrateGridAsync(rail.Id, await Home());
        var preview = new RailPreviewStore();
        var visit = await Owner().StartPreviewAsync(rail.Id, PreviewTarget(0), preview);
        var job = await Kiosk.JobForDeviceAsync(board.DeviceCode);
        await Kiosk.ReportAsync(new(board.DeviceCode, "moved", RunId: job!.RunId, X: job.X, Z: job.Z));
        Task<RailPreviewStep> Read() => Owner().ReadPreviewAsync(rail.Id, visit.RunId, preview);
        Assert.Equal("settling", (await Read()).Phase);
        Assert.False(preview.AnyWanted);
        var run = await db.RailCaptureRuns.FindAsync(visit.RunId);
        run!.FinishedAt = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        Assert.Equal("waiting", (await Read()).Phase);
        await Assert.ThrowsAsync<AppException>(() => Owner().StartPreviewAsync(rail.Id, PreviewTarget(1), preview));
        Assert.True(preview.AnyWanted);
        Assert.False(preview.Put(rail.Id, [0xff, 0xd8, 42, 0xff, 0xd9]));
        Assert.True(preview.OnJobPoll(rail.Id, true));
        Assert.True(preview.Put(rail.Id, [0xff, 0xd8, 12, 0xff, 0xd9]));
        Assert.False(preview.AnyWanted);
        Assert.Null(preview.Latest(rail.Id));
        Assert.Equal("ready", (await Read()).Phase);
        await Assert.ThrowsAsync<AppException>(Read);
        Assert.False(preview.OnJobPoll(rail.Id, true));
    }

    public void Dispose() => db.Dispose();
}
