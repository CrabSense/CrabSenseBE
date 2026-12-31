using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DashboardCardsTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 18, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Midnight = Now.AddHours(-1); // 00:00 ngày 27/12 tại Việt Nam
    private static readonly DashboardKpiSummaryDto Kpi = new(null, null, null, null, 0, 0, null);

    private static AppDbContext Create() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static (FarmingArea Area, FarmingRow Row, Box Box) AddArea(AppDbContext db, string name)
    {
        var area = new FarmingArea { Code = name, Name = name };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = name };
        var box = new Box { FarmingRowId = row.Id, Code = name, Status = "empty" };
        db.AddRange(area, row, box);
        return (area, row, box);
    }

    [Fact]
    public async Task Counts_only_current_living_crabs_and_boxes_ready_for_stocking()
    {
        await using var db = Create();
        var (area, row, first) = AddArea(db, "A");
        var (_, _, outside) = AddArea(db, "B");
        Box Extra(string code) => new() { FarmingRowId = row.Id, Code = code, Status = "empty" };
        var second = Extra("B2");
        var third = Extra("B3");
        var held = Extra("Held");
        held.StockingHoldExpiresAt = Now.AddMinutes(2);
        var maintenance = Extra("Maintenance");
        maintenance.Status = "maintenance";
        db.AddRange(second, third, held, maintenance, Extra("Free"));
        var crab = new Crab { BoxId = first.Id, Code = "C1", StockedAt = Midnight, MoltedAt = Midnight };
        var other = new Crab { BoxId = second.Id, Code = "C2", StockedAt = Midnight, MoltedAt = Midnight };
        var legacy = new Crab { BoxId = third.Id, Code = "C3", StockedAt = Midnight, MoltedAt = Midnight };
        db.AddRange(crab, other, legacy,
            new Crab { BoxId = first.Id, StockedAt = Midnight, Status = CrabStatus.Dead },
            new Crab { BoxId = outside.Id, StockedAt = Midnight },
            new Crab { PlannedStockingBoxId = held.Id, StockedAt = Midnight },
            new MoltingRecord { CrabId = crab.Id, BoxId = first.Id, MoltTime = Midnight },
            new MoltingRecord { CrabId = crab.Id, BoxId = first.Id, MoltTime = Now },
            new MoltingRecord { CrabId = other.Id, BoxId = second.Id, MoltTime = Midnight, IsVoided = true });
        await db.SaveChangesAsync();
        var cards = new DashboardCards(new UnitOfWork(db), [area.Id], Now);
        var d = await cards.OverviewAsync(UserRole.FarmAdministrator, Kpi, default);
        Assert.Equal((3, 2, 1), (d.LivingCrabs, d.MoltedCrabs, d.UnmoltedCrabs));
        Assert.Equal((6, 3, 1), (d.TotalBoxes, d.OccupiedBoxes, d.AvailableBoxes));
        Assert.Equal(50d, d.OccupancyRate);
        Assert.Equal(1, d.MoltedToday);
        Assert.Equal(Now, Assert.Single((await cards.PageAsync("molting", 1, default)).Items).OccurredAt);
        Assert.Null(d.IotOnlinePercentage);
        Assert.Equal(3, (await cards.PageAsync("crabs", 1, default)).Items.Count);
        Assert.Single((await cards.PageAsync("boxes", 1, default)).Items, b => b.State == "available");
        var blocked = await cards.PageAsync("boxes", 1, default, "unavailable");
        Assert.Equal(2, blocked.TotalCount);
        Assert.Equal(new[] { "held", "maintenance" }, blocked.Items.Select(x => x.ReasonCode));
        Assert.Equal(d.TotalBoxes, blocked.StateCounts!.Values.Sum());
        Assert.Equal(d.OccupiedBoxes, blocked.StateCounts["occupied"]);
        Assert.Equal(d.AvailableBoxes, blocked.StateCounts["available"]);
        var molted = await cards.PageAsync("crabs", 1, default, "molted");
        Assert.Equal(d.MoltedCrabs, molted.TotalCount);
        Assert.Equal(d.LivingCrabs, molted.StateCounts!.Values.Sum());
        Assert.Equal(d.MoltedToday, (await cards.PageAsync("molting", 1, default)).TotalCount);
    }

    [Fact]
    public async Task Filters_scoped_rows_and_codes_before_paging_and_never_invents_positions()
    {
        await using var db = Create();
        var (area, row, box) = AddArea(db, "A");
        var (_, hidden, _) = AddArea(db, "B");
        var next = new FarmingRow { FarmingAreaId = area.Id, Code = "NEXT" };
        db.AddRange(next, new Box { Code = "Box-00", FarmingRowId = next.Id, Status = "empty" });
        db.AddRange(Enumerable.Range(1, 11).Select(i => new Box
        {
            FarmingRowId = row.Id, Code = $"Box-{i:D2}", Status = "empty", TierNumber = 2, ColumnNumber = i
        }));
        await db.SaveChangesAsync();
        var cards = new DashboardCards(new UnitOfWork(db), [area.Id], Now);
        var filter = new DashboardCardFilters { Search = " BOX- ", RowId = row.Id, Sort = "desc", PageSize = 10 };
        var first = await cards.PageAsync("boxes", 1, default, "available", filter);
        var last = await cards.PageAsync("boxes", 2, default, "available", filter);
        Assert.Equal((10, 11, true, 2), (first.PageSize, first.TotalCount, first.HasMore, first.RowOptions!.Count));
        Assert.All(first.RowOptions, r => Assert.Equal(area.Id, r.AreaId));
        Assert.Equal(11, first.StateCounts!["available"]);
        Assert.Equal("Box-11", first.Items[0].Code);
        Assert.False(last.HasMore);
        var match = Assert.Single(last.Items);
        Assert.Equal("Box-01", match.Code);
        Assert.Equal(row.Id, match.RowId);
        Assert.Equal(2, match.TierNumber);
        Assert.Equal(1, match.ColumnNumber);
        Assert.Null((await cards.PageAsync("boxes", 1, default)).Items.Single(b => b.Id == box.Id).TierNumber);
        foreach (var invalid in new DashboardCardFilters[] { new() { RowId = hidden.Id },
            new() { PageSize = 500 }, new() { Search = new string('X', 81) }, new() { Sort = "bad" } })
            await Assert.ThrowsAsync<AppException>(() => cards.PageAsync("boxes", 1, default, filters: invalid));
        await Assert.ThrowsAsync<AppException>(() => cards.PageAsync("boxes", 1, default, "online"));
        await Assert.ThrowsAsync<AppException>(() => cards.PageAsync("stocking", 1, default, "available"));
        Assert.Empty((await cards.PageAsync("crabs", 1, default, filters: filter)).Items);
        await Assert.ThrowsAsync<AppException>(() => cards.PageAsync("crabs", 1, default, filters: new() { RowId = hidden.Id }));
    }

    [Fact]
    public async Task Inventory_pairs_current_crabs_with_boxes_and_scopes_their_history_and_filters()
    {
        await using var db = Create();
        var (area, row, box) = AddArea(db, "BOX-14");
        var (_, _, hidden) = AddArea(db, "PRIVATE");
        box.IsOccupied = true;
        box.Status = "active";
        var lot = new CrabLot { LotCode = "LOT-TEST" };
        var crab = new Crab { BoxId = box.Id, Code = "CRAB-14", CrabLotId = lot.Id,
            WeightGram = 200, InitialWeightGram = 180, Condition = CrabCondition.Weak, StockedAt = Midnight };
        db.AddRange(lot, crab,
            new CrabBoxAllocation { BoxId = hidden.Id, CrabId = crab.Id, StartTime = Midnight, EndTime = Midnight.AddMinutes(2) },
            new CrabBoxAllocation { BoxId = box.Id, CrabId = crab.Id, StartTime = Midnight.AddMinutes(2) },
            new Box { FarmingRowId = row.Id, Code = "HELD", Status = "empty", StockingHoldExpiresAt = Now.AddMinutes(3) });
        await db.SaveChangesAsync();
        var cards = new DashboardCards(new UnitOfWork(db), [area.Id], Now);
        var filter = new DashboardCardFilters { RowId = row.Id, Search = "box-14", CrabLotId = lot.Id, Condition = "Weak" };
        var list = await cards.PageAsync("crabs", 1, default, "unmolted", filter);
        Assert.Equal(lot.Id, Assert.Single(list.LotOptions!).Id);
        Assert.Equal(box.Id, Assert.Single(list.Items).BoxId);
        Assert.Single((await cards.PageAsync("crabs", 1, default, filters: new() { Search = "test" })).Items);
        Assert.Empty((await cards.PageAsync("crabs", 1, default, filters: new() { Condition = "Normal" })).Items);
        var boxes = await cards.PageAsync("boxes", 1, default, filters: new() { Search = "crab-14" });
        var match = Assert.Single(boxes.Items);
        Assert.Null(match.ReviewReason);
        Assert.Equal(1, match.BoxCapacity);
        Assert.Equal(crab.Id, match.CurrentCrab!.Id);
        Assert.Equal(200, match.CurrentCrab.WeightGram);
        var held = await cards.PageAsync("boxes", 1, default, filters: new() { Reason = "held" });
        Assert.Equal(1, held.ReasonCounts!["held"]);
        Assert.Equal("HELD", Assert.Single(held.Items).Code);
        var detail = await cards.InventoryDetailAsync("crabs", crab.Id, null, "scope", default);
        Assert.Equal("BOX-14", Assert.Single(detail.History).BoxCode);
        Assert.Equal(match.CurrentCrab, detail.Item.CurrentCrab);
        await Assert.ThrowsAsync<AppException>(() => cards.InventoryDetailAsync("boxes", hidden.Id, null, "scope", default));
        await Assert.ThrowsAsync<AppException>(() => cards.PageAsync("boxes", 1, default, filters: new() { Condition = "Normal" }));
        await Assert.ThrowsAsync<AppException>(() => cards.PageAsync("crabs", 1, default, filters: new() { CrabLotId = Guid.NewGuid() }));
    }

    [Fact]
    public async Task Conflicting_occupancy_is_explained_without_assigning_a_random_crab_or_freeing_a_box()
    {
        await using var db = Create();
        var (area, row, box) = AddArea(db, "occupied");
        box.IsOccupied = true;
        box.Status = "active";
        var pending = new Box { FarmingRowId = row.Id, Code = "pending", Status = "active" };
        var flag = new Box { FarmingRowId = row.Id, Code = "flag", IsOccupied = true };
        db.AddRange(pending, flag, new Crab { BoxId = pending.Id, Status = CrabStatus.PendingDeath, StockedAt = Midnight },
            new Crab { BoxId = box.Id, Code = "first", StockedAt = Midnight },
            new Crab { BoxId = box.Id, Code = "second", StockedAt = Midnight });
        await db.SaveChangesAsync();
        var cards = new DashboardCards(new UnitOfWork(db), [area.Id], Now);
        var boxes = await cards.PageAsync("boxes", 1, default);
        Assert.Equal(3, boxes.StateCounts!["occupied"]);
        Assert.All(boxes.Items, item => Assert.Null(item.CurrentCrab));
        Assert.Equal("duplicate", boxes.Items.Single(i => i.Id == box.Id).ReviewReason);
        Assert.Equal("pendingDeath", boxes.Items.Single(i => i.Id == pending.Id).ReviewReason);
        Assert.Equal("boxMismatch", boxes.Items.Single(i => i.Id == flag.Id).ReviewReason);
        Assert.Equal(2, (await cards.PageAsync("crabs", 1, default)).TotalCount);
    }

    [Fact]
    public async Task Uses_event_box_and_Vietnam_day_for_transfers_harvest_and_confirmed_deaths()
    {
        await using var db = Create();
        var (a, _, ba) = AddArea(db, "A");
        var (b, _, bb) = AddArea(db, "B");
        var lot = new CrabLot { LotCode = "shared" };
        var first = new Crab { Status = CrabStatus.Harvested, CrabLotId = lot.Id, StockedAt = Midnight.AddHours(-2) };
        var other = new Crab { Status = CrabStatus.Dead, CrabLotId = lot.Id, StockedAt = Midnight };
        var movedAt = Midnight.AddMinutes(10);
        var before = new CrabBoxAllocation { CrabId = first.Id, BoxId = ba.Id, StartTime = Midnight, EndTime = movedAt };
        first.InitialBoxAllocationId = before.Id;
        db.AddRange(lot, first, other, before,
            new CrabBoxAllocation { CrabId = first.Id, BoxId = bb.Id, StartTime = movedAt, EndTime = Now },
            new CrabBoxAllocation { CrabId = other.Id, BoxId = ba.Id, StartTime = Midnight.AddSeconds(-1), EndTime = Now },
            new MoltingRecord { CrabId = first.Id, BoxId = ba.Id, MoltTime = Midnight },
            new MoltingRecord { CrabId = other.Id, BoxId = ba.Id, MoltTime = Now.AddSeconds(1) },
            new CrabHarvestHistory { CrabId = first.Id, HarvestedAt = Now, WeightGram = 250 },
            new CrabMortalityRecord { CrabId = other.Id, BoxId = ba.Id, MortalityDate = Now },
            new CrabMortalityRecord { CrabId = first.Id, BoxId = ba.Id, MortalityDate = Now, ConfirmationStatus = "Pending" });
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var left = await new DashboardCards(uow, [a.Id], Now).OverviewAsync(UserRole.FarmAdministrator, Kpi, default);
        var right = await new DashboardCards(uow, [b.Id], Now).OverviewAsync(UserRole.FarmAdministrator, Kpi, default);
        var all = await new DashboardCards(uow, [a.Id, b.Id], Now).OverviewAsync(UserRole.FarmAdministrator, Kpi, default);
        Assert.Equal((1, 1, 1, 0, 1), (left.StockedToday, left.StockedLotsToday, left.MoltedToday, left.HarvestedToday, left.DeathsToday));
        Assert.Equal((0, 0, 1, 0), (right.StockedToday, right.MoltedToday, right.HarvestedToday, right.DeathsToday));
        Assert.Equal(0.25m, right.HarvestWeightTodayKg);
        var harvest = await new DashboardCards(uow, [b.Id], Now).PageAsync("harvest", 1, default);
        var harvested = Assert.Single(harvest.Items);
        Assert.Equal(bb.Code, harvested.BoxCode);
        Assert.Equal(lot.LotCode, harvested.LotCode);
        Assert.Equal(250m, harvested.WeightGram);
        Assert.Equal((1, 1, 1, 1), (all.StockedToday, all.MoltedToday, all.HarvestedToday, all.DeathsToday));
        Assert.Equal(0, all.LivingCrabs);
    }

    [Fact]
    public async Task Device_pages_are_stable_and_do_not_repeat_the_last_row()
    {
        await using var db = Create();
        var (area, _, _) = AddArea(db, "A");
        db.AddRange(Enumerable.Range(1, 26).Select(i => new Device
        {
            FarmingAreaId = area.Id, DeviceCode = i.ToString("D2")
        }));
        await db.SaveChangesAsync();
        var cards = new DashboardCards(new UnitOfWork(db), [area.Id], Now);
        var first = await cards.PageAsync("devices", 1, default);
        var second = await cards.PageAsync("devices", 2, default);
        Assert.True(first.HasMore);
        Assert.False(second.HasMore);
        Assert.Equal(25, first.Items.Count);
        Assert.Equal("26", Assert.Single(second.Items).Code);
        Assert.Equal(26, first.Items.Concat(second.Items).DistinctBy(d => d.Id).Count());
    }

    [Fact]
    public async Task Disconnect_sweep_matches_incident_details_and_never_counts_rechecks_as_new_outages()
    {
        await using var db = Create();
        var (area, row, _) = AddArea(db, "A");
        var (other, _, _) = AddArea(db, "B");
        var admin = new AppUser { Role = UserRole.FarmAdministrator };
        area.Administrators.Add(admin);
        var now = DateTime.UtcNow;
        var kiosk = new FarmKiosk { FarmingAreaId = area.Id, Status = "Offline", Code = "K", LastSeenAt = now.AddMinutes(-4) };
        Device Board(string name) => new() { FarmingRowId = row.Id, DeviceCode = "waterbench-" + name,
            KioskId = kiosk.Id, FirmwareVersion = "waterbench-wifi-onboarding", LastSeenAt = now.AddHours(-1) };
        var master = Board("master-A");
        var extra = Board("slave-C");
        db.AddRange(admin, kiosk, master, Board("slave-B"), extra,
            new FarmKiosk { FarmingAreaId = area.Id, Code = "New", Status = "Offline" },
            new WaterBenchStation { KioskId = kiosk.Id, MasterHardwareId = "A", SlaveHardwareId = "B" });
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var actor = Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == admin.Id);
        var service = new AlertService(uow, Mock.Of<INotificationService>(), actor);
        Assert.Equal(4, (await service.CheckDisconnectsAsync()).Data);
        var cards = new DashboardCards(uow, [area.Id], DateTime.UtcNow);
        var initial = await cards.OverviewAsync(admin.Role, Kpi, default);
        var boards = initial.AlertGroups.Single(g => g.Kind == "waterbench");
        Assert.Equal((3, 3, 3), (boards.Count, boards.AcknowledgeableCount, boards.UpstreamOfflineCount));
        Assert.Equal("Master", boards.Items.First().Source!.BoardRole);
        Assert.Equal(2, boards.Items.Count(i => i.Source!.StationLinked == true));
        var unmatched = boards.Items.Single(i => i.Source!.StationLinked == false);
        Assert.Equal(extra.Id, unmatched.Source!.SourceId);
        var detail = (await service.GetByIdAsync(unmatched.Id)).Data!;
        Assert.Equal(unmatched.Source, detail.Source);
        Assert.Equal("monitoring", detail.Source!.NavigationTarget);
        Assert.Equal("upstream_kiosk_offline", detail.Source.SourceReasonCode);
        var incident = await db.Set<Alert>().SingleAsync(a => a.Id == unmatched.Id);
        incident.SourceId = extra.Id.ToString();
        await db.SaveChangesAsync();
        await service.AcknowledgeAsync(incident.Id, new(null));
        var acceptedAt = incident.AcknowledgedAt;
        Assert.Equal(0, (await service.CheckDisconnectsAsync()).Data);
        Assert.All(db.Set<Alert>(), a => Assert.Equal(1, a.OccurrenceCount));
        var current = await cards.OverviewAsync(admin.Role, Kpi, default);
        Assert.Equal((4, 1, 3), (current.OperationalOpenAlerts, current.AcknowledgedAlerts, current.AcknowledgeableAlerts));
        var filter = new AlertWindow { SourceKind = "waterbench", IncidentStatus = "Acknowledged", PageSize = 1 };
        var accepted = Assert.Single((await service.QueryAsync(true, area.Id, null, null, filter, default)).Data!);
        Assert.Equal(incident.Id, accepted.Id);
        Assert.Equal("already_acknowledged", accepted.Source!.AcknowledgeBlockedReason);
        kiosk.LastSeenAt = DateTime.UtcNow;
        extra.FarmingRowId = null;
        extra.FarmingAreaId = other.Id;
        extra.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await service.CheckDisconnectsAsync();
        Assert.Equal(AlertStatus.Recovered, db.Set<Alert>().Single(a => a.SourceType == "Kiosk").Status);
        Assert.Equal((AlertStatus.Acknowledged, acceptedAt), (incident.Status, incident.AcknowledgedAt));
        var moved = (await service.GetByIdAsync(unmatched.Id)).Data!;
        Assert.Null(moved.Source!.SourceId);
        Assert.Null(moved.Source.NavigationTarget);
        Assert.True(moved.RequiresSourceVerification);
    }

    [Fact]
    public async Task Sweep_respects_controller_policy_and_authenticated_negative_peer_event()
    {
        await using var db = Create();
        var (area, _, _) = AddArea(db, "A");
        var now = DateTime.UtcNow;
        var board = new Device { DeviceCode = "waterbench-master-1", FirmwareVersion = "waterbench-wifi-onboarding",
            FarmingAreaId = area.Id, LastSeenAt = now.AddMinutes(-20) };
        db.AddRange(board, new DeviceMonitoringPolicy { SourceType = "controller", SourceId = board.Id, TimeoutSeconds = 1800 });
        await db.SaveChangesAsync();
        var service = new AlertService(new UnitOfWork(db), Mock.Of<INotificationService>(), Mock.Of<ICurrentUserService>());
        Assert.Equal(0, (await service.CheckDisconnectsAsync()).Data);
        db.Add(new ControllerEvent { Kind = DeviceConnectionPolicy.PeerLoss, DeviceId = board.Id, CreatedAt = now });
        await db.SaveChangesAsync();
        Assert.Equal(1, (await service.CheckDisconnectsAsync()).Data);
        var alert = Assert.Single(db.Set<Alert>());
        Assert.Equal(DeviceConnectionPolicy.PeerLoss,
            (await AlertSource.ResolveAsync(new UnitOfWork(db), [alert], default))[alert.Id].Reason);
        board.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(0, (await service.CheckDisconnectsAsync()).Data);
        Assert.Equal(AlertStatus.Recovered, alert.Status);
    }

    [Fact]
    public async Task Groups_scoped_incidents_and_revalidates_sources_before_acknowledgement()
    {
        await using var db = Create();
        var (area, row, _) = AddArea(db, "A");
        var (other, _, _) = AddArea(db, "B");
        var admin = new AppUser { Role = UserRole.FarmAdministrator };
        area.Administrators.Add(admin);
        var kiosk = new FarmKiosk { FarmingAreaId = area.Id, Status = "Offline", Code = "K" };
        var outage = new Alert { FarmingAreaId = area.Id, IncidentType = "kiosk_disconnect",
            SourceType = "Kiosk", SourceId = kiosk.Id.ToString("N"), Severity = AlertSeverity.Critical };
        Alert Offline(Guid id) => new() { FarmingAreaId = area.Id, IncidentType = "device_disconnect",
            SourceType = "Device", SourceId = id.ToString(), Severity = AlertSeverity.Critical };
        var missing = Offline(Guid.NewGuid());
        var moved = new Device { FarmingAreaId = other.Id, Name = "Outside" };
        var outside = new Alert { FarmingAreaId = other.Id };
        db.AddRange(admin, kiosk, outage, moved, Offline(moved.Id), missing, outside,
            new Alert { FarmingAreaId = area.Id, Status = AlertStatus.Resolved });
        foreach (var suffix in new[] { "master-1", "slave-1", "slave-2" })
        {
            var board = new Device { FarmingRowId = row.Id, DeviceCode = "waterbench-" + suffix };
            db.AddRange(board, Offline(board.Id));
        }
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var cards = new DashboardCards(uow, [area.Id], Now);
        var before = await cards.OverviewAsync(admin.Role, Kpi, default);
        Assert.Equal((6, 6, 6, 4, 2), (before.OpenAlerts, before.CriticalAlerts, before.NewAlerts,
            before.AcknowledgeableAlerts, before.UnverifiedSourceAlerts));
        Assert.Equal(new[] { "kiosk", "waterbench", "verify" }, before.AlertGroups.Select(g => g.Kind));
        var boards = before.AlertGroups[1];
        Assert.Equal((3, 1, 2), (boards.Count, boards.MasterCount, boards.SlaveCount));
        Assert.All(before.AlertGroups[2].Items, i => { Assert.False(i.CanAcknowledge); Assert.Null(i.SourceLabel); });

        var actor = Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == admin.Id);
        var service = new AlertService(uow, Mock.Of<INotificationService>(), actor);
        var listed = (await service.GetAlertsAsync(true, area.Id)).Data!.ToList();
        Assert.Equal(2, listed.Count(a => a.RequiresSourceVerification));
        Assert.Equal(4, listed.Count(a => a.CanAcknowledge));
        await Assert.ThrowsAsync<AppException>(() => service.AcknowledgeAsync(outside.Id, new(null)));
        var error = await Assert.ThrowsAsync<AppException>(() => service.AcknowledgeAsync(missing.Id, new(null)));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal(AlertStatus.Active, missing.Status);
        await service.AcknowledgeAsync(outage.Id, new(null));
        Assert.Equal(admin.Id, outage.AcknowledgedBy);
        var after = await cards.OverviewAsync(admin.Role, Kpi, default);
        Assert.Equal((6, 5, 3), (after.OpenAlerts, after.NewAlerts, after.AcknowledgeableAlerts));
        Assert.False(Assert.Single(after.AlertGroups[0].Items).CanAcknowledge);

        var revoked = await db.Set<Device>().FirstAsync(d => d.DeviceCode == "waterbench-master-1");
        revoked.EdgeState = "Revoked";
        await db.SaveChangesAsync();
        var master = boards.Items.Single(i => i.SourceLabel == revoked.DeviceCode);
        var stale = await Assert.ThrowsAsync<AppException>(() => service.AcknowledgeAsync(master.Id, new(null)));
        Assert.Equal(409, stale.StatusCode);
    }

    [Fact]
    public async Task Counts_every_incident_even_when_preview_is_limited_and_rejects_conflicting_sensor_scope()
    {
        await using var db = Create();
        var (area, row, _) = AddArea(db, "A");
        var (other, _, _) = AddArea(db, "B");
        var device = new Device { FarmingRowId = row.Id };
        var probe = new Sensor { DeviceId = device.Id, SensorCode = "pH", IsActive = true };
        db.AddRange(device, probe);
        db.AddRange(Enumerable.Range(1, 12).Select(i => new Alert { FarmingAreaId = area.Id,
            SourceType = "Sensor", SensorId = probe.Id, SourceId = probe.Id.ToString("N"),
            IncidentType = "threshold_violation", OccurrenceCount = i }));
        await db.SaveChangesAsync();
        var cards = new DashboardCards(new UnitOfWork(db), [area.Id], Now);
        var before = await cards.OverviewAsync(UserRole.FarmAdministrator, Kpi, default);
        var group = Assert.Single(before.AlertGroups);
        Assert.Equal(("threshold", 12, 10, 12), (group.Kind, group.Count, group.Items.Count, before.AcknowledgeableAlerts));
        probe.FarmingAreaId = other.Id;
        await db.SaveChangesAsync();
        var after = await cards.OverviewAsync(UserRole.FarmAdministrator, Kpi, default);
        Assert.Equal((12, 12, 0), (after.OpenAlerts, after.UnverifiedSourceAlerts, after.AcknowledgeableAlerts));
    }

    [Fact]
    public async Task Matches_tank_rail_and_capture_incidents_to_their_actual_source_type_and_area()
    {
        await using var db = Create();
        var (area, _, box) = AddArea(db, "A");
        var (_, _, outside) = AddArea(db, "B");
        var media = new MediaAsset { BoxId = box.Id };
        var rail = new CameraRail { FarmingAreaId = area.Id, Code = "Rail" };
        var water = new WaterSystem { FarmingAreaId = area.Id };
        var tank = new RasComponent { WaterSystemId = water.Id, Code = "Tank" };
        db.AddRange(media, rail, water, tank);
        Alert Incident(string type, string source, Guid id) => new() { FarmingAreaId = area.Id,
            SourceType = source, SourceId = id.ToString("N"), IncidentType = type };
        db.AddRange(Incident("rail_capture_failed", "Box", box.Id), Incident("rail_ai_failed", "MediaAsset", media.Id),
            Incident("rail_lost", "CameraRail", rail.Id), Incident("tank_empty", "RasComponent", tank.Id),
            Incident("rail_capture_failed", "Box", outside.Id));
        await db.SaveChangesAsync();
        var cards = new DashboardCards(new UnitOfWork(db), [area.Id], Now);
        var overview = await cards.OverviewAsync(UserRole.FarmAdministrator, Kpi, default);
        Assert.Equal((5, 1, 4), (overview.OpenAlerts, overview.UnverifiedSourceAlerts, overview.AcknowledgeableAlerts));
        Assert.Equal(3, overview.AlertGroups.Single(g => g.Kind == "camera").Count);
        Assert.Equal(tank.Code, Assert.Single(overview.AlertGroups.Single(g => g.Kind == "tank").Items).SourceLabel);
    }

    [Fact]
    public async Task Scopes_non_sensor_alerts_and_device_states_without_counting_probes()
    {
        await using var db = Create();
        var (area, row, _) = AddArea(db, "A");
        var (other, _, _) = AddArea(db, "B");
        var kiosk = new FarmKiosk { FarmingAreaId = area.Id, Code = "K1", Status = "Offline" };
        db.AddRange(kiosk,
            new Alert { FarmingAreaId = area.Id, IncidentType = "kiosk_disconnect", Severity = AlertSeverity.Critical,
                SourceType = "Kiosk", SourceId = kiosk.Id.ToString("N") },
            new Alert { FarmingAreaId = area.Id, IncidentType = "crab_molting" },
            new Alert { FarmingAreaId = area.Id, Status = AlertStatus.Acknowledged },
            new Alert { FarmingAreaId = area.Id, Status = AlertStatus.InProgress },
            new Alert { FarmingAreaId = area.Id, Status = AlertStatus.Recovered },
            new Alert { FarmingAreaId = other.Id },
            new Device { FarmingAreaId = area.Id, Status = DeviceStatus.Online, LastSeenAt = Now },
            new Device { FarmingRowId = row.Id, Status = DeviceStatus.Offline, LastSeenAt = Now.AddHours(-1) },
            new Device { FarmingAreaId = area.Id, Status = DeviceStatus.Maintenance },
            new Device { FarmingAreaId = area.Id, Status = DeviceStatus.Error },
            new Device { FarmingAreaId = other.Id, FarmingRowId = row.Id },
            new Device { FarmingAreaId = area.Id, EdgeState = "Revoked" });
        await db.SaveChangesAsync();
        var cards = new DashboardCards(new UnitOfWork(db), [area.Id], Now);
        var d = await cards.OverviewAsync(UserRole.FarmAdministrator, Kpi, default);
        Assert.Equal((4, 1, 1), (d.OpenAlerts, d.CriticalAlerts, d.AcknowledgeableAlerts));
        Assert.Equal((4, 1, 1, 1, 1), (d.TotalDevices, d.OnlineDevices, d.OfflineDevices, d.MaintenanceDevices, d.UnknownDevices));
        Assert.Equal(25d, d.IotOnlinePercentage);
        Assert.Equal(4, (await cards.PageAsync("devices", 1, default)).Items.Count);
        await Assert.ThrowsAsync<AppException>(() => cards.PageAsync("unknown", 1, default));
    }
}
