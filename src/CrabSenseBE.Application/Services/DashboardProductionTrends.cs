using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

/// <summary>Daily operational counts use the same event locations and eligibility as the dashboard cards.</summary>
internal sealed partial class DashboardProductionTrends(IUnitOfWork uow, HashSet<Guid> allowed, DateTime now)
{
    private sealed class Day
    {
        public int Molted;
        public int Deaths;
        public int Harvested;
        public int Missing;
        public decimal Grams;

        public void Harvest(decimal? weight)
        {
            Harvested++;
            if (weight is decimal grams) Grams += grams;
            else Missing++;
        }
    }

    private sealed record Window(DateTime Start, DateTime End, bool Monthly)
    {
        public DateTime FromUtc => Start.AddHours(-7);
        public DateTime UntilUtc => End.AddDays(1).AddHours(-7);
        public Dictionary<DateTime, Day> Days() => Enumerable.Range(0, (End - Start).Days + 1)
            .ToDictionary(i => Start.AddDays(i), _ => new Day());
    }

    private Window Period(Guid? areaId, string range, DateOnly? date = null)
    {
        if (areaId.HasValue && !allowed.Contains(areaId.Value)) throw AppException.Forbidden();
        var today = now.AddHours(7).Date;
        var start = range switch
        {
            "7d" => today.AddDays(-6),
            "30d" => today.AddDays(-29),
            "12m" => today.AddDays(1 - today.Day).AddMonths(-11),
            _ => throw AppException.BadRequest("Khoảng thời gian phải là 7d, 30d hoặc 12m.")
        };
        var monthly = range == "12m";
        if (date == null) return new(start, today, monthly);
        var selected = date.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        if (selected < start || selected > today || monthly && selected.Day != 1)
            throw AppException.BadRequest("Mốc thời gian không thuộc biểu đồ.");
        var end = monthly ? selected.AddMonths(1).AddDays(-1) : selected;
        return new(selected, end > today ? today : end, monthly);
    }

    private static ProductionSummaryDto Summarize(IEnumerable<Day> days)
    {
        var total = 0;
        var missing = 0;
        var molted = 0;
        var dead = 0;
        var harvestDays = 0;
        decimal grams = 0;
        foreach (var day in days)
        {
            molted += day.Molted;
            dead += day.Deaths;
            total += day.Harvested;
            if (day.Harvested > 0) harvestDays++;
            missing += day.Missing;
            grams += day.Grams;
        }
        // A partial sum is not a total. Only the mean can use the subset of weighed crabs.
        return new(molted, total, dead, missing == 0 ? grams / 1000m : null,
            total == missing ? null : decimal.Round(grams / (total - missing), 2), harvestDays, missing);
    }

    public async Task<ProductionTrendsDto> ReadAsync(Guid? areaId, string range, CancellationToken ct)
    {
        var window = Period(areaId, range);
        var days = window.Days();
        var cards = new DashboardCards(uow, areaId is Guid id ? [id] : allowed, now);
        // Deduplicate each event type per crab per local day, before rolling up to months.
        foreach (var kind in new[] { "molting", "mortality" })
        {
            var counts = await cards.ProductionRows(kind, window.FromUtc)
                .GroupBy(e => e.OccurredAt!.Value.AddHours(7).Date)
                .Select(g => new { Date = g.Key, Count = g.Select(e => e.Id).Distinct().Count() })
                .ReadListAsync(ct);
            foreach (var count in counts)
            {
                if (kind == "molting") days[count.Date].Molted = count.Count;
                else days[count.Date].Deaths = count.Count;
            }
        }

        var harvests = await cards.ProductionRows("harvest", window.FromUtc)
            .GroupBy(e => new { Date = e.OccurredAt!.Value.AddHours(7).Date, e.Id })
            .Select(g => new
            {
                g.Key.Date,
                Weight = g.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.BoxCode).ThenBy(e => e.EventId)
                    .Select(e => e.WeightGram).First()
            }).ReadListAsync(ct);
        foreach (var harvest in harvests) days[harvest.Date].Harvest(harvest.Weight);

        var points = days.GroupBy(pair => window.Monthly ? pair.Key.AddDays(1 - pair.Key.Day) : pair.Key, pair => pair.Value)
            .OrderBy(g => g.Key).Select(g =>
            {
                var s = Summarize(g);
                return new ProductionPointDto(DateOnly.FromDateTime(g.Key), s.MoltedCount, s.HarvestedCount,
                    s.DeathCount, s.HarvestWeightKg, s.MissingWeightCount)
                    { AverageWeightGram = s.AverageWeightGram, HarvestDays = s.HarvestDays };
            }).ToArray();
        return new(areaId, range, window.Monthly ? "month" : "day", "Asia/Ho_Chi_Minh",
            DateOnly.FromDateTime(window.Start), DateOnly.FromDateTime(window.End), now, Summarize(days.Values), points);
    }
}
