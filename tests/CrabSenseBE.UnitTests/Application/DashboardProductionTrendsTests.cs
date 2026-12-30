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

public sealed class DashboardProductionTrendsTests
{
    // 00:30 on March 1 in Vietnam, February 29 UTC.
    private static readonly DateTime Now = new(2024, 2, 29, 17, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime Midnight = Now.AddMinutes(-30);
    private static AppDbContext Create() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static (FarmingArea Area, Box Box) AddBox(AppDbContext db, string code)
    {
        var area = new FarmingArea { Code = code };
        var row = new FarmingRow { FarmingAreaId = area.Id };
        var box = new Box { Code = code, FarmingRowId = row.Id };
        db.AddRange(area, row, box);
        return (area, box);
    }

    [Fact]
    public async Task Analytics_farm_calendar_matches_chart_midnight_and_preserves_UTC_default()
    {
        await using var db = Create();
        var crab = new Crab { StockedAt = Midnight.AddDays(-2), Status = CrabStatus.Alive };
        db.AddRange(crab, new MoltingRecord { CrabId = crab.Id, MoltTime = Midnight.AddMinutes(1) });
        await db.SaveChangesAsync();
        var date = Midnight.AddHours(7);
        var (from, to) = new ReportCalendar(true).Bounds(date, date);
        Assert.Equal(Midnight, from);
        Assert.Equal(Midnight.AddDays(1), to);
        var kpi = new KpiCalculationService(new UnitOfWork(db));
        var farm = await kpi.CalculateAsync(null, from, to, null, default, farmCalendar: true);
        Assert.Equal(date, Assert.Single(farm.Trend).Date);
        Assert.Equal(1, farm.MoltedCrabs);
        var utc = new ReportCalendar(false).Bounds(date, date);
        Assert.Equal(date, utc.Start);
        var standard = await kpi.CalculateAsync(null, utc.Start, utc.End, null, default);
        Assert.Equal(0, standard.MoltedCrabs);
    }

    [Fact]
    public async Task Vietnam_midnight_uses_event_location_and_matches_today_even_after_harvest()
    {
        await using var db = Create();
        var (a, first) = AddBox(db, "A");
        var (b, second) = AddBox(db, "B");
        var crab = new Crab { Status = CrabStatus.Harvested, StockedAt = Now.AddDays(-90) };
        var other = new Crab { Status = CrabStatus.Dead, CrabLotId = crab.CrabLotId };
        db.AddRange(crab, other,
            new CrabBoxAllocation { BoxId = second.Id, CrabId = crab.Id, StartTime = Midnight, EndTime = Now },
            new MoltingRecord { CrabId = crab.Id, BoxId = first.Id, MoltTime = Midnight.AddMinutes(-1) },
            new MoltingRecord { CrabId = crab.Id, BoxId = first.Id, MoltTime = Midnight.AddDays(-1), CompletedAt = Midnight },
            new MoltingRecord { CrabId = crab.Id, BoxId = first.Id, MoltTime = Now },
            new MoltingRecord { CrabId = other.Id, BoxId = first.Id, MoltTime = Now, IsVoided = true },
            new MoltingRecord { CrabId = other.Id, BoxId = first.Id, MoltTime = Now, Result = "failed" },
            new MoltingRecord { CrabId = other.Id, BoxId = first.Id, MoltTime = Now.AddSeconds(1) },
            new Alert { FarmingAreaId = a.Id, IncidentType = "crab_molting" },
            new CrabMortalityRecord { CrabId = other.Id, BoxId = first.Id, MortalityDate = Now },
            new CrabMortalityRecord { CrabId = crab.Id, BoxId = first.Id, MortalityDate = Now, ConfirmationStatus = "Pending" },
            new CrabHarvestHistory { CrabId = crab.Id, HarvestedAt = Midnight, WeightGram = 125 },
            new CrabHarvestHistory { CrabId = crab.Id, HarvestedAt = Now, WeightGram = 210 });
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var trends = new DashboardProductionTrends(uow, [a.Id, b.Id], Now);
        var left = await trends.ReadAsync(a.Id, "7d", default);
        Assert.Equal(new DateOnly(2024, 2, 24), left.FromDate);
        Assert.Equal(new DateOnly(2024, 3, 1), left.ToDate);
        Assert.Equal(1, left.Points[^2].MoltedCount);
        Assert.Equal(1, left.Points[^1].MoltedCount);
        Assert.Equal((2, 0, 1), (left.Summary.MoltedCount, left.Summary.HarvestedCount, left.Summary.DeathCount));
        var all = await trends.ReadAsync(null, "30d", default);
        var details = await trends.DetailsAsync(null, new("30d", new DateOnly(2024, 3, 1)), default);
        Assert.Equal(3, details.TotalCount);
        Assert.Equal(210m, Assert.Single(details.Items, e => e.Category == "harvest").WeightGram);
        Assert.Equal(second.Id, Assert.Single(details.Items, e => e.Category == "harvest").BoxId);
        Assert.Equal(first.Id, Assert.Single(details.Items, e => e.Category == "molting").BoxId);
        Assert.Equal(Now, Assert.Single(details.Items, e => e.Category == "molting").OccurredAt);
        Assert.Equal(0, details.VoucherCount);
        Assert.Equal(all.Summary, (await trends.DetailsAsync(null, new(), default)).Summary);
        var today = all.Points[^1];
        var cards = await new DashboardCards(uow, [a.Id, b.Id], Now)
            .OverviewAsync(UserRole.FarmAdministrator, new(null, null, null, null, 0, 0, null), default);
        Assert.Equal((cards.MoltedToday, cards.HarvestedToday, cards.DeathsToday, cards.HarvestWeightTodayKg),
            (today.MoltedCount, today.HarvestedCount, today.DeathCount, today.HarvestWeightKg));
        Assert.Equal(0.21m, today.HarvestWeightKg);
        Assert.Equal(1, all.Summary.HarvestDays);
    }

    [Fact]
    public async Task Calendar_months_roll_up_daily_counts_and_preserve_partial_weights()
    {
        await using var db = Create();
        var (area, box) = AddBox(db, "A");
        var first = new DateTime(2023, 3, 31, 17, 0, 0, DateTimeKind.Utc);
        var crab = new Crab { StockedAt = first.AddDays(-1) };
        db.AddRange(crab,
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = first.AddTicks(-1) },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = first },
            new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = first.AddDays(1) });
        foreach (var weight in new decimal?[] { 11, 200, 210, null })
        {
            var c = new Crab { Status = CrabStatus.Harvested };
            var line = new HarvestLine { CrabId = c.Id, BoxId = box.Id };
            db.AddRange(c, line, new CrabHarvestHistory { CrabId = c.Id, HarvestLineId = line.Id,
                HarvestedAt = weight == null ? Now : Now.AddDays(-2), WeightGram = weight });
        }
        await db.SaveChangesAsync();
        var year = await new DashboardProductionTrends(new UnitOfWork(db), [area.Id], Now)
            .ReadAsync(null, "12m", default);
        Assert.Equal(12, year.Points.Count);
        Assert.Equal(new DateOnly(2023, 4, 1), year.FromDate);
        Assert.Equal(2, year.Points[0].MoltedCount);
        Assert.Equal(0.421m, year.Points[^2].HarvestWeightKg);
        Assert.Null(year.Points[^1].HarvestWeightKg);
        Assert.Equal((4, 1, 2), (year.Summary.HarvestedCount, year.Summary.MissingWeightCount, year.Summary.HarvestDays));
        Assert.Equal(140.33m, year.Summary.AverageWeightGram);
        Assert.Null(year.Summary.HarvestWeightKg);
        var reader = new DashboardProductionTrends(new UnitOfWork(db), [area.Id], Now);
        Assert.Equal(140.33m, year.Points[^2].AverageWeightGram);
        Assert.Equal(1, year.Points[^2].HarvestDays);
        var feb = await reader.DetailsAsync(area.Id, new("12m", new(2024, 2, 1), "harvest"), default);
        Assert.Equal(new DateOnly(2024, 2, 29), feb.ToDate);
        Assert.Equal(3, feb.TotalCount);
        Assert.Equal(.421m, feb.Summary.HarvestWeightKg);
        var march = await reader.DetailsAsync(area.Id, new("12m", new(2024, 3, 1)), default);
        Assert.Equal(new DateOnly(2024, 3, 1), march.ToDate);
        Assert.Null(march.Summary.HarvestWeightKg);
        Assert.Null(march.Summary.AverageWeightGram);
        Assert.Equal(1, march.Summary.MissingWeightCount);
        Assert.Equal(year.Summary, (await reader.DetailsAsync(area.Id, new("12m"), default)).Summary);
    }

    [Fact]
    public async Task Details_reconcile_before_filtering_and_reject_unverified_voucher_links()
    {
        await using var db = Create();
        var (a, box) = AddBox(db, "BOX-01");
        var (b, _) = AddBox(db, "BOX-02");
        var voucher = new HarvestVoucher { FarmingAreaId = a.Id, VoucherCode = "HAR-01",
            Status = HarvestStatus.Completed, ExecutionCompletedAt = Now };
        db.Add(voucher);
        var lot = new CrabLot { LotCode = "LOT-04" };
        db.Add(lot);
        foreach (var n in new[] { 1, 2, 3 })
        {
            var crab = new Crab { Code = $"C-{n}", CrabLotId = lot.Id };
            var line = new HarvestLine { HarvestVoucherId = voucher.Id, BoxId = box.Id, CrabId = crab.Id,
                WeightGram = n * 20, Result = n == 3 ? "failed" : "passed" };
            db.AddRange(crab, line,
                new CrabHarvestHistory { CrabId = crab.Id, HarvestLineId = line.Id,
                    HarvestedAt = Now.AddMinutes(-2), WeightGram = line.WeightGram },
                new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, Source = "harvest-assignment",
                    MoltTime = Now.AddMinutes(n == 1 ? -1 : -3), WeightAfterGram = n * 20 });
        }
        await db.SaveChangesAsync();
        var reader = new DashboardProductionTrends(new UnitOfWork(db), [a.Id, b.Id], Now);
        var all = await reader.DetailsAsync(null, new(), default);
        Assert.Equal(6, all.TotalCount);
        Assert.Equal(1, all.VoucherCount);
        Assert.Equal(2, all.Items.Count(i => i.ReviewAgainstUtc.HasValue));
        Assert.All(all.Items.Where(i => i.ReviewAgainstUtc.HasValue), i => Assert.Equal("C-1", i.CrabCode));
        Assert.All(all.Items.Where(i => i.CrabCode == "C-3"), i => Assert.Null(i.Voucher));
        Assert.Equal(all.Summary, (await reader.ReadAsync(null, "30d", default)).Summary);
        var query = new ProductionDetailFilter(Category: "harvest", Search: " har-01 ", PageSize: 1);
        var first = await reader.DetailsAsync(a.Id, query, default);
        Assert.Equal(2, first.TotalCount);
        Assert.Equal(all.Summary, first.Summary);
        Assert.True(first.HasMore);
        Assert.Equal("C-1", Assert.Single(first.Items).CrabCode);
        var next = await reader.DetailsAsync(a.Id, query with { Page = 2 }, default);
        Assert.False(next.HasMore);
        Assert.Equal("C-2", Assert.Single(next.Items).CrabCode);
        foreach (var term in new[] { "c-", "box-01", "lot-04" })
            Assert.Equal(6, (await reader.DetailsAsync(a.Id, new(Search: term), default)).TotalCount);
        Assert.Empty((await reader.DetailsAsync(b.Id, new(), default)).Items);
        voucher.FarmingAreaId = b.Id;
        await db.SaveChangesAsync();
        Assert.Empty((await reader.DetailsAsync(null, query, default)).Items);
        Assert.Equal(0, (await reader.DetailsAsync(null, new(), default)).VoucherCount);
    }

    [Fact]
    public async Task Empty_scope_fills_zero_days_and_rejects_unassigned_areas_and_unknown_ranges()
    {
        await using var db = Create();
        var (a, box) = AddBox(db, "A");
        var crab = new Crab();
        db.AddRange(crab, new MoltingRecord { CrabId = crab.Id, BoxId = box.Id, MoltTime = Now });
        await db.SaveChangesAsync();
        var reader = new DashboardProductionTrends(new UnitOfWork(db), [], Now);
        var trend = await reader.ReadAsync(null, "30d", default);
        Assert.Equal(30, trend.Points.Count);
        Assert.All(trend.Points, p => Assert.Equal((0, 0, 0), (p.MoltedCount, p.HarvestedCount, p.DeathCount)));
        Assert.Equal(0m, trend.Summary.HarvestWeightKg);
        Assert.Null(trend.Summary.AverageWeightGram);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => reader.ReadAsync(a.Id, "7d", default))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => reader.ReadAsync(null, "all", default))).StatusCode);
    }
}
