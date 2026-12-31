using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

internal sealed partial class DashboardProductionKpis
{
    // Analytics may request arbitrary calendar dates. Keep its date picker, but use
    // the exact same membership, event selection and evidence rules as the six cards.
    internal async Task<KpiCalculationResult> ReportAsync(Guid? lotId, DateTime? start, DateTime until,
        CancellationToken ct, bool summaryOnly)
    {
        var data = await LoadAsync(null, lotId, start, until, ct);
        var period = new Window(start, until, until == now);
        var members = Members(data, period).ToArray();
        var s = Summarize(period, members);
        var summary = new DashboardKpiSummaryDto(s.SurvivalRate, s.MoltingRate, s.HarvestRate,
            s.MortalityRate, s.TotalHarvestWeightKg, 0m, s.MoltingAmongHarvestedRate);
        var result = new KpiCalculationResult(summary, s.TotalCrabs, members.Count(m => m.Alive),
            s.DeadCrabs, s.HarvestedCrabs, members.Count(m => m.Alive && m.Status == CrabStatus.Molting),
            s.MoltedCrabs, s.SurvivalCrabs, s.MissingCrabs, [], [], [], s.PendingReconciliationCount, s.MissingWeightCount);
        if (summaryOnly) return result;

        var harvestIds = members.Where(m => m.Harvest != null).Select(m => m.Harvest!.EventId).ToArray();
        var moltIds = members.Where(m => m.Molt != null).Select(m => m.Molt!.EventId).ToArray();
        List<CrabHarvestHistory> harvests = harvestIds.Length == 0 ? [] :
            await uow.CrabHarvestHistories.Query().Where(h => harvestIds.Contains(h.Id)).ReadListAsync(ct);
        List<MoltingRecord> molts = moltIds.Length == 0 ? [] :
            await uow.MoltingRecords.Query().Where(m => moltIds.Contains(m.Id)).ReadListAsync(ct);

        // No additional database reads for the daily series. Closed days are exclusive at midnight.
        var dates = data.Stays.SelectMany(g => g.Select(stay => stay.Start))
            .Concat(new[] { data.Molts, data.Harvests, data.Deaths }
                .SelectMany(lookup => lookup.SelectMany(g => g.Select(e => e.OccurredAt!.Value))))
            .Where(at => (!start.HasValue || at >= start) && at < until)
            .Select(at => at.AddHours(7).Date).Distinct().Order();
        var trend = new List<KpiDailyCalculation>();
        foreach (var date in dates)
        {
            ct.ThrowIfCancellationRequested();
            var from = date.AddHours(-7);
            var end = from.AddDays(1);
            var day = new Window(from, end > until ? until : end, end > until);
            var rows = Members(data, day).ToArray();
            if (rows.Length == 0) continue;
            var daily = Summarize(day, rows);
            trend.Add(new(date, daily.TotalCrabs, rows.Count(m => m.Alive), daily.DeadCrabs,
                daily.HarvestedCrabs, daily.MoltedCrabs, daily.SurvivalCrabs, daily.MissingCrabs,
                daily.TotalHarvestWeightKg, daily.SurvivalRate, daily.MortalityRate, daily.HarvestRate,
                daily.MoltingRate, daily.MoltingAmongHarvestedRate));
        }
        return result with { HarvestRecords = harvests, MoltingRecords = molts, Trend = trend };
    }
}
