using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DashboardProductionKpiTests
{
    private static readonly DateTime March = new(2024, 2, 29, 17, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime April = new(2024, 3, 31, 17, 0, 0, DateTimeKind.Utc);
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Box AddBox(AppDbContext db, FarmingArea area)
    {
        var row = new FarmingRow { FarmingAreaId = area.Id };
        var box = new Box { FarmingRowId = row.Id };
        db.AddRange(row, box);
        return box;
    }

    private static Crab Stock(AppDbContext db, Box box, DateTime at, Guid lot)
    {
        var crab = new Crab { CrabLotId = lot, StockedAt = at.AddHours(-1), Status = CrabStatus.Alive };
        var stay = new CrabBoxAllocation { BoxId = box.Id, CrabId = crab.Id, StartTime = at };
        crab.InitialBoxAllocationId = stay.Id;
        db.AddRange(crab, stay);
        return crab;
    }

    [Fact]
    public async Task Uses_physical_allocations_scoped_by_area_and_lot_and_excludes_pending_deaths()
    {
        await using var db = Db();
        var a = new FarmingArea();
        var b = new FarmingArea();
        var lot = new CrabLot { Quantity = 50 };
        db.AddRange(a, b, lot, new CrabLotArea { FarmingAreaId = a.Id, CrabLotId = lot.Id },
            new CrabLotArea { FarmingAreaId = b.Id, CrabLotId = lot.Id });
        var box = AddBox(db, a);
        var outside = Stock(db, AddBox(db, b), March, lot.Id);
        var inside = Stock(db, box, March, lot.Id);
        Stock(db, box, March, Guid.NewGuid());
        db.AddRange(new Crab { CrabLotId = lot.Id, StockedAt = March },
            new MoltingRecord { CrabId = outside.Id, BoxId = box.Id, MoltTime = March },
            new MoltingRecord { CrabId = inside.Id, BoxId = box.Id, MoltTime = March, IsVoided = true },
            new CrabMortalityRecord { CrabId = inside.Id, BoxId = box.Id, MortalityDate = March, ConfirmationStatus = "Pending" });
        await db.SaveChangesAsync();
        var service = new DashboardProductionKpis(new UnitOfWork(db), [a.Id, b.Id], March.AddDays(11));
        var page = await service.ReadAsync(a.Id, lot.Id, March, April, default);
        Assert.Equal((1, 0, 0), (page.Current.TotalCrabs, page.Current.MoltedCrabs, page.Current.DeadCrabs));
        Assert.Equal(0m, page.Current.TotalHarvestWeightKg);
        Assert.Null(page.Current.MoltingAmongHarvestedRate);
        Assert.Equal(0, page.Previous!.TotalCrabs);
        Assert.Null(page.Previous.SurvivalRate);
        Assert.Null(page.Previous.TotalHarvestWeightKg);
        Assert.Equal(new DateTime(2024, 2, 11, 17, 0, 0, DateTimeKind.Utc), page.Previous.EndUtcExclusive);
        var all = await service.ReadAsync(null, null, null, null, default);
        Assert.Null(all.Previous);
        Assert.Equal(3, all.Current.TotalCrabs);
    }

    [Fact]
    public async Task Late_observation_stays_unresolved_and_prior_molt_qualifies_across_periods()
    {
        await using var db = Db();
        var area = new FarmingArea();
        db.Add(area);
        var box = AddBox(db, area);
        var first = Stock(db, box, March.AddDays(-2), Guid.NewGuid());
        var second = Stock(db, box, March, first.CrabLotId);
        var dead = Stock(db, box, March, first.CrabLotId);
        var missing = Stock(db, box, March, first.CrabLotId);
        db.AddRange(new MoltingRecord { CrabId = first.Id, BoxId = box.Id, MoltTime = March.AddMinutes(-1) },
            new MoltingRecord { CrabId = second.Id, BoxId = box.Id, MoltTime = March.AddSeconds(27), Source = "harvest-assignment" },
            new MoltingRecord { CrabId = second.Id, BoxId = box.Id, MoltTime = March.AddSeconds(51) },
            new CrabHarvestHistory { CrabId = first.Id, HarvestedAt = March, WeightGram = 330 },
            new CrabHarvestHistory { CrabId = first.Id, HarvestedAt = March.AddMinutes(1), WeightGram = 210 },
            new CrabHarvestHistory { CrabId = second.Id, HarvestedAt = March },
            new CrabMortalityRecord { CrabId = dead.Id, BoxId = box.Id, MortalityDate = March },
            new CrabStatusHistory { CrabId = missing.Id, ChangedAt = March.AddMinutes(2), OldStatus = CrabStatus.Alive, NewStatus = CrabStatus.Missing });
        await db.SaveChangesAsync();
        var service = new DashboardProductionKpis(new UnitOfWork(db), [area.Id], April.AddHours(1));
        var p = await service.ReadAsync(null, null, March, April, default);
        Assert.Equal(4, p.Current.TotalCrabs);
        Assert.Equal(1, p.Current.MissingCrabs);
        Assert.Equal(50m, p.Current.SurvivalRate);
        Assert.Equal(25m, p.Current.MortalityRate);
        Assert.Equal(50m, p.Current.HarvestRate);
        Assert.Equal(25m, p.Current.MoltingRate);
        Assert.Equal(1, p.Current.MoltedBeforeHarvestCount);
        Assert.Equal(1, p.Current.PendingReconciliationCount);
        Assert.Null(p.Current.MoltingAmongHarvestedRate);
        Assert.Null(p.Current.TotalHarvestWeightKg);
        Assert.Equal(210m, p.Current.AverageHarvestWeightGram);
        Assert.Equal(1, p.Current.MissingWeightCount);
        Assert.Equal(100m, p.Previous!.MoltingRate);
        Assert.Equal(March, p.Previous.EndUtcExclusive);

        var late = await service.DetailsAsync(area.Id, null, March, April,
            new("moltingAmongHarvestedRate", Status: "review"), default);
        Assert.Equal(p.Current, late.Summary);
        var row = Assert.Single(late.Items);
        Assert.Equal(second.Id, row.CrabId);
        Assert.Equal("harvest-assignment", row.Source);
        Assert.Equal(27, (row.MoltedAt - row.HarvestedAt)!.Value.TotalSeconds);
        Assert.False(row.Included);
        Assert.Single((await service.DetailsAsync(null, null, March, April,
            new("totalHarvestWeightKg", Status: "unweighed"), default)).Items);
        var prior = await service.DetailsAsync(null, null, March, April,
            new("moltingRate", Period: "previous"), default);
        Assert.Equal(p.Previous, prior.Summary);
        Assert.Equal(first.Id, Assert.Single(prior.Items).CrabId);
        var report = await new KpiCalculationService(new UnitOfWork(db))
            .CalculateAsync([area.Id], March, April, null, default, farmCalendar: true);
        Assert.Equal(1, report.PendingReconciliationCount);
        Assert.Equal(1, report.MissingWeightCount);
        Assert.Null(report.Summary.MoltingAmongHarvestedRate);
        Assert.Null(report.Summary.TotalHarvestWeightKg);
        Assert.Equal(p.Current.SurvivalRate, report.Summary.SurvivalRate);
        Assert.Equal(p.Current.TotalCrabs, report.TotalCrabs);
    }

    [Fact]
    public async Task Kpi_drawer_uses_unique_members_and_only_verified_harvest_links()
    {
        await using var db = Db();
        var area = new FarmingArea { Code = "A" };
        var lot = new CrabLot { LotCode = "LOT-B" };
        var box = AddBox(db, area);
        box.Code = "BOX-A";
        var voucher = new HarvestVoucher { FarmingAreaId = area.Id, VoucherCode = "HAR-01",
            Status = HarvestStatus.Completed, ExecutionCompletedAt = March.AddDays(1) };
        db.AddRange(area, lot, voucher, new CrabLotArea { FarmingAreaId = area.Id, CrabLotId = lot.Id });
        for (int n = 1; n <= 3; n++)
        {
            var crab = Stock(db, box, March, lot.Id);
            crab.Code = $"CRAB-{n}";
            var line = new HarvestLine { HarvestVoucherId = voucher.Id, BoxId = box.Id, CrabId = crab.Id,
                WeightGram = n * 10, Result = n == 3 ? "failed" : "passed" };
            db.AddRange(line, new CrabHarvestHistory { CrabId = crab.Id, HarvestLineId = line.Id,
                HarvestedAt = March.AddHours(1), WeightGram = n * 10 });
        }
        await db.SaveChangesAsync();
        var service = new DashboardProductionKpis(new UnitOfWork(db), [area.Id], April.AddHours(1));
        var summary = (await service.ReadAsync(area.Id, lot.Id, March, April, default)).Current;
        Assert.Equal(.060m, summary.TotalHarvestWeightKg);
        Assert.Equal(0m, summary.MoltingAmongHarvestedRate);
        foreach (var metric in new[] { "survivalRate", "moltingRate", "harvestRate", "mortalityRate",
            "totalHarvestWeightKg", "moltingAmongHarvestedRate" })
        {
            var result = await service.DetailsAsync(area.Id, lot.Id, March, April,
                new(metric, Search: " har-01 ", PageSize: 1), default);
            Assert.Equal(summary, result.Summary);
            Assert.Equal(2, result.TotalCount);
            Assert.True(result.HasMore);
            Assert.Equal("CRAB-1", Assert.Single(result.Items).CrabCode);
            var next = await service.DetailsAsync(area.Id, lot.Id, March, April, result.Filter with { Page = 2 }, default);
            Assert.False(next.HasMore);
            Assert.Equal("CRAB-2", Assert.Single(next.Items).CrabCode);
        }
        voucher.FarmingAreaId = Guid.NewGuid();
        await db.SaveChangesAsync();
        var unlinked = await service.DetailsAsync(null, null, null, null, new("harvestRate"), default);
        Assert.Equal(0, unlinked.VoucherCount);
        Assert.All(unlinked.Items, item => Assert.Null(item.Voucher));
    }

    [Fact]
    public async Task Midnight_review_is_not_a_molt_in_the_earlier_week_and_closed_crabs_do_not_carry_over()
    {
        await using var db = Db();
        var area = new FarmingArea();
        db.Add(area);
        var box = AddBox(db, area);
        var monday = new DateTime(2024, 3, 3, 17, 0, 0, DateTimeKind.Utc);
        var crab = Stock(db, box, monday.AddDays(-1), Guid.NewGuid());
        var at = monday.AddSeconds(-12);
        db.AddRange(new CrabHarvestHistory { CrabId = crab.Id, HarvestedAt = at, WeightGram = 143 },
            new CrabStatusHistory { CrabId = crab.Id, OldStatus = CrabStatus.Alive, NewStatus = CrabStatus.Harvested, ChangedAt = at },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = monday.AddSeconds(3), Source = "harvest-assignment" });
        await db.SaveChangesAsync();
        var service = new DashboardProductionKpis(new UnitOfWork(db), [area.Id], monday.AddDays(10));
        var page = await service.ReadAsync(null, null, monday, monday.AddDays(7), default);
        Assert.Equal(0, page.Current.TotalCrabs);
        Assert.Equal(0, page.Previous!.MoltedCrabs);
        Assert.Equal(1, page.Previous.PendingReconciliationCount);
        Assert.Null(page.Previous.MoltingAmongHarvestedRate);
        Assert.Equal(.143m, page.Previous.TotalHarvestWeightKg);
        var closed = await service.ReadAsync(null, null, monday.AddDays(-7), monday, default);
        Assert.Equal(page.Previous, closed.Current);
    }

    [Fact]
    public async Task Open_month_caps_at_shorter_previous_month_and_iso_week_crosses_new_year()
    {
        await using var db = Db();
        var service = new DashboardProductionKpis(new UnitOfWork(db), [], April.AddHours(-4));
        var month = await service.ReadAsync(null, null, March, April, default);
        Assert.Equal(new DateOnly(2024, 2, 29), month.Previous!.ToDate);
        Assert.True(month.Current.IsPartial);
        Assert.False(month.Previous.IsPartial);
        var monday = new DateTime(2023, 12, 31, 17, 0, 0, DateTimeKind.Utc);
        var week = await service.ReadAsync(null, null, monday, monday.AddDays(7), default);
        Assert.Equal("week", week.PeriodType);
        Assert.Equal(new DateOnly(2023, 12, 25), week.Previous!.FromDate);
        Assert.Equal(new DateOnly(2024, 1, 7), week.Current.ToDate);
    }
}
