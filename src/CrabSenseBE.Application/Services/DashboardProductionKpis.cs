using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

/// <summary>Operational KPIs use physical box occupancy and the same event locations as the dashboard charts.</summary>
internal sealed partial class DashboardProductionKpis(IUnitOfWork uow, HashSet<Guid> allowed, DateTime now)
{
    private sealed record Window(DateTime? Start, DateTime End, bool Partial);
    private sealed record Stay(Guid Id, DateTime Start, DateTime? End, CrabStatus Status,
        string Code, Guid LotId, Guid AreaId, Guid BoxId, string BoxCode, string? RowCode);
    private sealed record Member(Stay Stay, CrabStatus Status, bool Alive, DashboardCardRowDto? Molt,
        DashboardCardRowDto? Harvest, DashboardCardRowDto? Death, DashboardCardRowDto? HarvestMolt)
    {
        public bool Survived => Alive || Harvest != null;
        public bool Before => HarvestMolt?.OccurredAt <= Harvest?.OccurredAt;
        public bool Review => HarvestMolt?.OccurredAt > Harvest?.OccurredAt;
    }
    private sealed record Population(ILookup<Guid, Stay> Stays, ILookup<Guid, Change> History,
        ILookup<Guid, DashboardCardRowDto> Molts, ILookup<Guid, DashboardCardRowDto> Deaths,
        ILookup<Guid, DashboardCardRowDto> Harvests);
    private sealed record Change(Guid Id, DateTime At, CrabStatus? Before, CrabStatus After, Guid Key);

    private static bool IsLiving(CrabStatus status) =>
        status is CrabStatus.Alive or CrabStatus.Molting or CrabStatus.Quarantined;

    private static CrabStatus StatusAt(IEnumerable<Change> history, DateTime instant, CrabStatus fallback) =>
        history.LastOrDefault(h => h.At < instant)?.After
        ?? history.FirstOrDefault(h => h.At >= instant)?.Before
        ?? fallback;

    private (string Type, Window Current, Window? Previous) Windows(DateTime? start, DateTime? end)
    {
        if (start is null && end is null) return ("all", new(null, now, false), null);
        if (start is not DateTime from || end is not DateTime until || from >= now || until <= from
            || from.Year < 2 || from.TimeOfDay != TimeSpan.FromHours(17))
            throw AppException.BadRequest("Khoảng thời gian KPI không hợp lệ.");

        // A calendar day starts at 17:00 UTC on the preceding day in Vietnam.
        var local = from.AddHours(7);
        var week = local.DayOfWeek == DayOfWeek.Monday && until == from.AddDays(7);
        var month = local.Day == 1 && until == local.AddMonths(1).AddHours(-7);
        if (!week && !month)
            throw AppException.BadRequest("Chọn trọn tuần từ thứ Hai hoặc trọn tháng theo giờ Việt Nam.");

        var previous = week ? from.AddDays(-7) : local.AddMonths(-1).AddHours(-7);
        var partial = now < until;
        // Closed months use the full preceding calendar month. An open month compares equal elapsed time,
        // capped at the end of the previous month (e.g. March 31 against February).
        var previousEnd = partial && now - from < from - previous ? previous + (now - from) : from;
        return (week ? "week" : "month", new(from, partial ? now : until, partial),
            new(previous, previousEnd, previousEnd < from));
    }

    public async Task<ProductionKpisDto> ReadAsync(Guid? areaId, Guid? lotId, DateTime? start,
        DateTime? end, CancellationToken ct)
    {
        var (type, current, previous) = Windows(start, end);
        var data = await LoadAsync(areaId, lotId, previous?.Start, current.End, ct);
        return new(areaId, lotId, type, "Asia/Ho_Chi_Minh", now,
            Summarize(current, Members(data, current)),
            previous == null ? null : Summarize(previous, Members(data, previous)));
    }

    private async Task<Population> LoadAsync(Guid? areaId, Guid? lotId, DateTime? start, DateTime cutoff,
        CancellationToken ct)
    {
        if (areaId.HasValue && !allowed.Contains(areaId.Value)) throw AppException.Forbidden();
        if (lotId == Guid.Empty) throw AppException.BadRequest("Mã lô cua không hợp lệ.");
        HashSet<Guid> scope = areaId is Guid id ? [id] : allowed;
        if (lotId is Guid lot)
        {
            var links = await uow.CrabLotAreas.FindAsync(link => link.CrabLotId == lot, ct);
            scope = links.Select(link => link.FarmingAreaId).Where(scope.Contains).ToHashSet();
            if (scope.Count == 0 || await uow.CrabLots.GetByIdAsync(lot, ct) == null)
                throw AppException.NotFound("CrabLot");
        }

        var cards = new DashboardCards(uow, scope, now);
        var earliest = start ?? DateTime.MinValue;
        var stays = await (from a in uow.CrabBoxAllocations.Query()
                           join b in cards.Boxes() on a.BoxId equals b.Id
                           join c in uow.Crabs.Query() on a.CrabId equals c.Id
                           where (!lotId.HasValue || c.CrabLotId == lotId) && a.StartTime < cutoff
                               && (a.EndTime == null || (a.EndTime >= earliest && a.EndTime >= a.StartTime))
                           select new Stay(c.Id, a.StartTime, a.EndTime, c.Status, c.Code,
                               c.CrabLotId, b.AreaId, b.Id, b.Code, b.RowCode)).ReadListAsync(ct);
        var byCrab = stays.OrderByDescending(s => s.Start).ThenBy(s => s.BoxId).ToLookup(s => s.Id);
        var ids = byCrab.Select(g => g.Key).ToArray();

        // Load just the two windows once. Earlier successful molts can qualify a harvest in either window.
        // Keep the wider molt window for late observations. Bound each branch before combining.
        var events = ids.Length == 0 ? [] : await cards.TaggedRows("molting", DateTime.MinValue)
            .Where(e => ids.Contains(e.Row.Id) && e.Row.OccurredAt < now)
            .Concat(cards.TaggedRows("mortality", earliest)
                .Where(e => ids.Contains(e.Row.Id) && e.Row.OccurredAt < cutoff))
            .Concat(cards.TaggedRows("harvest", earliest)
                .Where(e => ids.Contains(e.Row.Id) && e.Row.OccurredAt < cutoff))
            .ReadListAsync(ct);
        var byKind = events.ToLookup(e => e.Kind, e => e.Row);
        var molts = byKind["molting"].ToLookup(e => e.Id);
        var deaths = byKind["mortality"].ToLookup(e => e.Id);
        var harvests = byKind["harvest"].ToLookup(e => e.Id);
        List<Change> changes = ids.Length == 0 ? [] : await uow.CrabStatusHistories.Query()
            .Where(h => ids.Contains(h.CrabId))
            .Select(h => new Change(h.CrabId, h.ChangedAt, h.OldStatus, h.NewStatus, h.Id)).ReadListAsync(ct);
        var history = changes.OrderBy(h => h.At).ThenBy(h => h.Key).ToLookup(h => h.Id);

        return new(byCrab, history, molts, deaths, harvests);
    }

    // One entry per physical crab, even after transfers or repeated observations.
    private IEnumerable<Member> Members(Population data, Window window)
    {
        var from = window.Start ?? DateTime.MinValue;
        var until = window.End;
        bool InPeriod(DashboardCardRowDto row) => row.OccurredAt >= from && row.OccurredAt < until;
        DashboardCardRowDto? Latest(IEnumerable<DashboardCardRowDto> events) =>
            events.Where(InPeriod).OrderByDescending(e => e.OccurredAt).ThenBy(e => e.BoxCode)
                .ThenBy(e => e.EventId).FirstOrDefault();
        foreach (var group in data.Stays)
        {
            var id = group.Key;
            var harvest = Latest(data.Harvests[id]);
            var death = Latest(data.Deaths[id]);
            Stay? last = null;
            var entry = until;
            var present = false;
            foreach (var stay in group)
            {
                if (stay.Start >= until || stay.End < from ||
                    (stay.End == from && death == null && harvest == null)) continue;
                last ??= stay;
                entry = stay.Start;
                present |= stay.End == null || stay.End >= until;
            }
            if (last == null) continue;
            var history = data.History[id];
            if (entry < from && !IsLiving(StatusAt(history, from, CrabStatus.Alive))) continue;
            var status = StatusAt(history, until, until == now ? last.Status : CrabStatus.Alive);
            var alive = present && IsLiving(status) && death == null && harvest == null;
            var molts = data.Molts[id];
            // A prior valid observation wins. Otherwise keep the earliest late observation for review.
            var evidence = harvest == null ? null : DashboardCards.MoltForHarvest(molts, harvest);
            yield return new(last with { Start = entry }, status, alive, Latest(molts), harvest, death, evidence);
        }
    }

    private static ProductionKpiPeriodDto Summarize(Window window, IEnumerable<Member> members)
    {
        int total = 0, survived = 0, molted = 0, harvested = 0, dead = 0, missing = 0;
        int beforeHarvest = 0, pending = 0, unweighed = 0;
        decimal grams = 0;
        DateTime? first = null;
        foreach (var m in members)
        {
            total++;
            if (first == null || m.Stay.Start < first) first = m.Stay.Start;
            if (m.Survived) survived++;
            if (m.Status == CrabStatus.Missing) missing++;
            if (m.Death != null) dead++;
            if (m.Molt != null) molted++;
            if (m.Harvest == null) continue;
            harvested++;
            if (m.Harvest.WeightGram is decimal weight) grams += weight;
            else unweighed++;
            if (m.Before) beforeHarvest++;
            if (m.Review) pending++;
        }

        static decimal? Rate(int n, int d) => d == 0 ? null : decimal.Round(100m * n / d, 2);
        var weighed = harvested - unweighed;
        var firstDate = window.Start ?? first;
        return new(window.Start, window.End,
            firstDate.HasValue ? DateOnly.FromDateTime(firstDate.Value.AddHours(7)) : null,
            DateOnly.FromDateTime(window.End.AddTicks(-1).AddHours(7)), window.Partial,
            total, survived, molted, harvested, dead, missing, beforeHarvest, pending, unweighed,
            Rate(survived, total), Rate(molted, total), Rate(harvested, total), Rate(dead, total),
            unweighed == 0 && total > 0 ? grams / 1000m : null,
            weighed == 0 ? null : decimal.Round(grams / weighed, 2, MidpointRounding.AwayFromZero),
            pending > 0 ? null : Rate(beforeHarvest, harvested));
    }
}
