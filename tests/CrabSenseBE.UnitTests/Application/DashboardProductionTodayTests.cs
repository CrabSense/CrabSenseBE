using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DashboardProductionTodayTests
{
    private static readonly DateTime Midnight = new(2026, 12, 16, 17, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = Midnight.AddHours(16);
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static (Guid Area, Box Box, Crab Crab) Seed(AppDbContext db, string code, DateTime at)
    {
        var area = new FarmingArea { Code = code };
        var row = new FarmingRow { FarmingAreaId = area.Id };
        var box = new Box { Code = $"BOX-{code}", FarmingRowId = row.Id };
        var lot = new CrabLot { LotCode = $"LOT-{code}" };
        var crab = new Crab { Code = $"C-{code}", CrabLotId = lot.Id, InitialWeightGram = 124 };
        var entry = new CrabBoxAllocation { BoxId = box.Id, CrabId = crab.Id, StartTime = at };
        crab.InitialBoxAllocationId = entry.Id;
        db.AddRange(area, row, box, lot, crab, entry, new CrabLotArea { CrabLotId = lot.Id, FarmingAreaId = area.Id });
        return (area.Id, box, crab);
    }

    [Fact]
    public async Task First_allocation_only_at_midnight_and_only_authorized_lots_are_searchable()
    {
        await using var db = Db();
        var (a, box, crab) = Seed(db, "A", Midnight);
        var (b, _, other) = Seed(db, "B", Midnight.AddSeconds(-1));
        db.Add(new CrabBoxAllocation { CrabId = other.Id, BoxId = box.Id, StartTime = Midnight.AddHours(1) });
        await db.SaveChangesAsync();
        var service = new DashboardCards(new UnitOfWork(db), [a], Now);
        var page = await service.ProductionTodayAsync(a, [a], new("stocking", Search: " box-a "), default);
        Assert.Equal(new DateOnly(2026,12,17), page.Date);
        Assert.Equal((1,1,1),(page.Summary.TotalCrabs,page.Summary.BoxCount,page.Summary.LotCount));
        Assert.Equal(crab.Id, Assert.Single(page.Items).CrabId);
        Assert.Equal(124m, page.Items[0].WeightGram);
        Assert.Null(page.Items[0].StockingSummary);
        var hidden = await service.ProductionTodayAsync(a, [a], new("stocking", other.CrabLotId), default);
        Assert.Empty(hidden.Items);
        Assert.Equal(page.Summary, hidden.Summary);
        Assert.DoesNotContain(hidden.Lots, l => l.Id == other.CrabLotId);
        await Assert.ThrowsAsync<AppException>(() => service.ProductionTodayAsync(b, [a], new("stocking"), default));
        var tomorrow = new DashboardCards(new UnitOfWork(db), [a,b], Midnight.AddDays(1));
        Assert.Empty((await tomorrow.ProductionTodayAsync(null, [a,b], new("stocking"), default)).Items);
    }

    [Fact]
    public async Task Review_preserves_both_clocks_and_an_earlier_valid_observation_wins()
    {
        await using var db = Db();
        var (area, box, crab) = Seed(db, "A", Midnight.AddDays(-1));
        var at = Midnight.AddHours(1);
        db.AddRange(new CrabHarvestHistory { CrabId = crab.Id, HarvestedAt = at, WeightGram = 210 },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = at.AddSeconds(-2), IsVoided = true },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, Source = "harvest-assignment", MoltTime = at.AddSeconds(20) });
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var reader = new DashboardCards(uow, [area], Now);
        foreach (var kind in new[] { "harvest", "molting" })
        {
            var page = await reader.ProductionTodayAsync(area, [area], new(kind, Status: "review"), default);
            var item = Assert.Single(page.Items);
            Assert.Equal(20, item.TimeDifferenceSeconds);
            Assert.Equal(at, item.HarvestedAt);
            Assert.Equal(1, page.Summary.PendingReconciliationCount);
            Assert.Null(item.Voucher);
        }
        db.Add(new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = Midnight.AddMinutes(-1) });
        await db.SaveChangesAsync();
        var valid = await reader.ProductionTodayAsync(area, [area], new("molting", Status: "valid", Source:"harvest-assignment"), default);
        Assert.Equal(Midnight.AddMinutes(-1), Assert.Single(valid.Items).EarlierMoltAt);
        Assert.Equal(0, valid.Summary.PendingReconciliationCount);
        var chart = await new DashboardProductionTrends(uow,[area],Now).DetailsAsync(area, new(), default);
        Assert.All(chart.Items, e => Assert.Null(e.ReviewAgainstUtc));
    }

    [Fact]
    public async Task Weight_incomplete_and_voucher_scope_remain_correct_under_search_and_pagination()
    {
        await using var db = Db();
        var (a, box, crab) = Seed(db, "A", Midnight);
        var (b, _, _) = Seed(db, "B", Midnight);
        var other = new Crab { Code = "C-OTHER", CrabLotId = crab.CrabLotId };
        db.Add(other);
        foreach (var c in new[] { crab, other })
        {
            var v = new HarvestVoucher { FarmingAreaId = c == crab ? a : b, VoucherCode = c == crab ? "HAR-A" : "HAR-B",
                Status = HarvestStatus.Completed, ExecutionCompletedAt = Now };
            var l = new HarvestLine { CrabId = c.Id, BoxId = box.Id, HarvestVoucherId = v.Id,
                Result = "passed", Grade = "XL", CarapaceWidthMm = 70 };
            db.AddRange(v,l,new CrabHarvestHistory { CrabId = c.Id, HarvestLineId = l.Id,
                WeightGram = c == crab ? 210 : null, HarvestedAt = Now });
        }
        await db.SaveChangesAsync();
        var service = new DashboardCards(new UnitOfWork(db), [a], Now);
        var first = await service.ProductionTodayAsync(a, [a], new("harvest", PageSize:1), default);
        Assert.True(first.HasMore);
        Assert.Equal(1, first.Summary.MissingWeightCount);
        Assert.Null(first.Summary.TotalWeightKg);
        Assert.Equal(210m, first.Summary.AverageWeightGram);
        Assert.Equal("HAR-A", Assert.Single(first.Vouchers).Code);
        var second = await service.ProductionTodayAsync(a, [a], new("harvest", Page:2, PageSize:1), default);
        Assert.Null(Assert.Single(second.Items).Voucher);
        Assert.Null(second.Items[0].Grade);
        var filtered = await service.ProductionTodayAsync(a, [a], new("harvest", Search:"har-a"), default);
        Assert.Equal(70m, Assert.Single(filtered.Items).CarapaceWidthMm);
        Assert.Equal(first.Summary, filtered.Summary);
    }

    [Fact]
    public async Task Direct_molt_after_midnight_compares_with_yesterdays_harvest_but_does_not_recount_it()
    {
        await using var db = Db();
        var (a, box, crab) = Seed(db, "A", Midnight.AddHours(-3));
        db.AddRange(new CrabHarvestHistory { CrabId = crab.Id, HarvestedAt = Midnight.AddSeconds(-10), WeightGram = 130 },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = Midnight.AddSeconds(10), Source = "harvest-direct" });
        await db.SaveChangesAsync();
        var service = new DashboardCards(new UnitOfWork(db), [a], Now);
        var result = await service.ProductionTodayAsync(a, [a], new("molting", Source:"harvest-direct"), default);
        Assert.Equal(1, result.Summary.HarvestObservationCount);
        Assert.Equal(20, Assert.Single(result.Items).TimeDifferenceSeconds);
        var harvest = await service.ProductionTodayAsync(a, [a], new("harvest"), default);
        Assert.Equal(0, harvest.Summary.TotalCrabs);
        Assert.Equal(0m, harvest.Summary.TotalWeightKg);
    }

    [Fact]
    public async Task Death_uses_mortality_date_and_excludes_pending_cases()
    {
        await using var db = Db();
        var (a, box, crab) = Seed(db, "A", Midnight);
        foreach (var (when, state) in new[] { (Midnight,"Confirmed"), (Now,"Pending"), (Midnight.AddSeconds(-1),"Confirmed") })
            db.Add(new CrabMortalityRecord { CrabId = crab.Id, BoxId = box.Id, MortalityDate = when,
                ConfirmationStatus = state, ConfirmedAt = Now, Cause = MortalityCause.Unknown, WeightGram = 125 });
        await db.SaveChangesAsync();
        var service = new DashboardCards(new UnitOfWork(db),[a],Now);
        var result = await service.ProductionTodayAsync(a, [a], new("mortality", Cause:"Unknown"), default);
        Assert.Equal(Midnight, Assert.Single(result.Items).OccurredAt);
        Assert.Equal(Now, result.Items[0].ConfirmedAt);
        Assert.Equal(1, result.Summary.UnknownCauseCount);
        Assert.Equal(.125m, result.Summary.TotalWeightKg);
    }
}
