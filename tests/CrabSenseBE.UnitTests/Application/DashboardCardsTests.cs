using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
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
    public async Task Scopes_non_sensor_alerts_and_device_states_without_counting_probes()
    {
        await using var db = Create();
        var (area, row, _) = AddArea(db, "A");
        var (other, _, _) = AddArea(db, "B");
        db.AddRange(
            new Alert { FarmingAreaId = area.Id, IncidentType = "kiosk_disconnect", Severity = AlertSeverity.Critical },
            new Alert { FarmingAreaId = area.Id, IncidentType = "crab_molting" },
            new Alert { FarmingAreaId = area.Id, Status = AlertStatus.Acknowledged },
            new Alert { FarmingAreaId = area.Id, Status = AlertStatus.InProgress },
            new Alert { FarmingAreaId = area.Id, Status = AlertStatus.Recovered },
            new Alert { FarmingAreaId = other.Id },
            new Device { FarmingAreaId = area.Id, Status = DeviceStatus.Online },
            new Device { FarmingRowId = row.Id, Status = DeviceStatus.Offline },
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
