using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

internal sealed partial class DashboardCards
{
    // One crab per card per Vietnam day. Pick the row before applying any detail filters.
    private Task<List<DashboardCardRowDto>> DayRowsAsync(string category, CancellationToken ct) =>
        Today(category).GroupBy(e => e.Id)
            .Select(g => g.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.BoxCode)
                .ThenBy(e => e.EventId).First()).ReadListAsync(ct);

    internal static DashboardCardRowDto? MoltForHarvest(IEnumerable<DashboardCardRowDto> molts,
        DashboardCardRowDto harvest) =>
        molts.Where(m => m.OccurredAt <= harvest.OccurredAt).OrderByDescending(m => m.OccurredAt)
            .ThenBy(m => m.EventId).FirstOrDefault()
        ?? molts.OrderBy(m => m.OccurredAt).ThenBy(m => m.EventId).FirstOrDefault();

    private sealed record Pair(DashboardCardRowDto? Molt, DashboardCardRowDto? Harvest, DateTime? Earlier = null)
    {
        public bool Review => Earlier == null && Molt?.OccurredAt > Harvest?.OccurredAt;
    }

    // A staff observation during harvesting can be entered after midnight. Preserve both clocks.
    // Match within the authorized area. A valid earlier observation takes precedence.
    private async Task<Dictionary<Guid, Pair>> PairsAsync(string kind, List<DashboardCardRowDto> rows, CancellationToken ct)
    {
        if (rows.Count == 0 || kind is not ("molting" or "harvest")) return [];
        var ids = rows.Select(r => r.Id).ToArray();
        var harvests = kind == "harvest" ? rows :
            await ProductionRows("harvest", DateTime.MinValue).Where(h => ids.Contains(h.Id)).ReadListAsync(ct);
        var byCrab = harvests.OrderByDescending(h => h.OccurredAt).ThenBy(h => h.BoxCode).ThenBy(h => h.EventId)
            .ToLookup(h => (h.Id, h.AreaId));
        var withHarvest = harvests.Select(h => h.Id).Distinct().ToArray();
        List<DashboardCardRowDto> observations = withHarvest.Length == 0 ? [] :
            await ProductionRows("molting", DateTime.MinValue).Where(m => withHarvest.Contains(m.Id)).ReadListAsync(ct);
        var molts = observations.ToLookup(m => (m.Id, m.AreaId));
        return rows.ToDictionary(row => row.EventId, row =>
        {
            var key = (row.Id, row.AreaId);
            var harvest = byCrab[key].FirstOrDefault();
            var evidence = harvest == null ? null : MoltForHarvest(molts[key], harvest);
            // On the molt card retain the selected event's own timestamp, even with repeat observations.
            if (kind == "molting")
                return new Pair(row, harvest, evidence?.OccurredAt <= harvest?.OccurredAt && row.OccurredAt > harvest?.OccurredAt
                    ? evidence.OccurredAt : null);
            return new Pair(evidence, harvest);
        });
    }

    private static ProductionTodaySummaryDto SummarizeDay(string kind, List<DashboardCardRowDto> rows,
        Dictionary<Guid, Pair> pairs, IEnumerable<ProductionVoucherDto> vouchers)
    {
        var weighed = rows.Count(r => r.WeightGram.HasValue);
        var grams = rows.Sum(r => r.WeightGram ?? 0m);
        return new(rows.Count, rows.Select(r => r.LotId).Distinct().Count(),
            rows.Select(r => r.EventBoxId).Distinct().Count(), vouchers.Select(v => v.Id).Distinct().Count(),
            rows.Count(r => r.EventSource is "harvest-assignment" or "harvest-direct" or "harvest"),
            pairs.Values.Count(p => p.Review), rows.Count(r => r.DeathCause == MortalityCause.Unknown),
            kind == "molting" ? 0 : rows.Count - weighed,
            kind == "molting" || weighed != rows.Count ? null : grams / 1000m,
            weighed == 0 ? null : decimal.Round(grams / weighed, 2, MidpointRounding.AwayFromZero));
    }

    // Same one-crab-per-day rule as the drawer. The four branches run as one UNION ALL.
    private async Task<ILookup<string, DashboardCardRowDto>> TodayBatchAsync(CancellationToken ct)
    {
        // Keep the two branches with typed source/cause columns first. PostgreSQL
        // otherwise infers text for a leading pair of untyped NULLs in a UNION.
        var events = await TaggedRows("molting", _start)
            .Concat(TaggedRows("mortality", _start))
            .Concat(TaggedRows("stocking", _start))
            .Concat(TaggedRows("harvest", _start))
            .GroupBy(e => new { e.Kind, e.Row.Id })
            .Select(g => g.OrderByDescending(e => e.Row.OccurredAt).ThenBy(e => e.Row.BoxCode)
                .ThenBy(e => e.Row.EventId).First()).ReadListAsync(ct);
        return events.ToLookup(e => e.Kind, e => e.Row);
    }

    private async Task<ProductionTodaySummaryDto> DailySummaryAsync(string kind, CancellationToken ct,
        ILookup<string, DashboardCardRowDto>? batch)
    {
        var rows = batch == null ? await DayRowsAsync(kind, ct) : batch[kind].ToList();
        // No history, people or options queries during polling unless required by the card.
        Dictionary<Guid, Pair> pairs = kind == "molting" ? await PairsAsync(kind, rows, ct) : [];
        Dictionary<Guid, ProductionVoucherDto> vouchers = kind == "harvest"
            ? await new DashboardProductionTrends(uow, areas ?? [], now).VerifiedVouchersAsync(rows.ToArray(), ct) : [];
        return SummarizeDay(kind, rows, pairs, vouchers.Values);
    }

    private static ProductionTodayFilter Validate(ProductionTodayFilter f)
    {
        var search = f.Search?.Trim();
        if (f.Category is not ("stocking" or "molting" or "harvest" or "mortality")
            || f.Page is < 1 or > 100000 || f.PageSize is < 1 or > 50
            || f.CrabLotId == Guid.Empty || f.VoucherId == Guid.Empty
            || f.Search?.Any(char.IsControl) == true || search?.Length > 80
            || f.Source != null && (f.Category != "molting" || f.Source.Length > 64 || f.Source.Any(char.IsControl))
            || f.Cause != null && (f.Category != "mortality" || !Enum.GetNames<MortalityCause>().Contains(f.Cause))
            || f.VoucherId != null && f.Category is not ("harvest" or "molting")
            || f.Status != "all" && !((f.Category is "harvest" or "molting" && f.Status is "review" or "valid")
                || (f.Category == "molting" && f.Status == "unharvested")
                || (f.Category == "harvest" && f.Status is "unweighed" or "unrecorded")
                || (f.Category == "mortality" && f.Status == "unknown")))
            throw AppException.BadRequest("Bộ lọc sản xuất hôm nay không hợp lệ.");
        return f with { Search = string.IsNullOrEmpty(search) ? null : search };
    }

    internal async Task<ProductionTodayPageDto> ProductionTodayAsync(Guid? areaId, HashSet<Guid> allowed,
        ProductionTodayFilter filter, CancellationToken ct)
    {
        if (areas == null || !areas.IsSubsetOf(allowed) || (areaId.HasValue && !areas.SetEquals([areaId.Value])))
            throw AppException.Forbidden();
        var f = Validate(filter);
        var rows = await DayRowsAsync(f.Category, ct);
        if (rows.Count == 0) return new(areaId, now, f, SummarizeDay(f.Category, rows, [], []), 0, [], [], [], [], []);
        var pairs = await PairsAsync(f.Category, rows, ct);
        var trends = new DashboardProductionTrends(uow, areas, now);
        var harvests = pairs.Values.Select(p => p.Harvest).OfType<DashboardCardRowDto>().DistinctBy(h => h.EventId).ToArray();
        var vouchers = await trends.VerifiedVouchersAsync(harvests, ct);
        var summary = SummarizeDay(f.Category, rows, pairs, vouchers.Values);
        var areaIds = areas.ToArray();
        var codes = (await uow.FarmingAreas.Query().Where(a => areaIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Code }).ReadListAsync(ct)).ToDictionary(a => a.Id, a => a.Code);
        var lotIds = rows.Select(r => r.LotId).OfType<Guid>().Distinct().ToArray();
        var links = await (from l in uow.CrabLots.Query()
                           join a in uow.CrabLotAreas.Query() on l.Id equals a.CrabLotId
                           where lotIds.Contains(l.Id) && areaIds.Contains(a.FarmingAreaId)
                           select new { l.Id, l.LotCode, a.FarmingAreaId }).ReadListAsync(ct);
        var lots = links.ToDictionary(l => (l.Id, l.FarmingAreaId), l => l.LotCode);
        var events = rows.Select(r =>
        {
            var pair = pairs.GetValueOrDefault(r.EventId);
            var lot = lots.GetValueOrDefault((r.LotId.GetValueOrDefault(), r.AreaId));
            return new ProductionEventDto(f.Category, r.EventId, r.OccurredAt!.Value, r.Id, r.Code, lot,
                r.AreaId, codes[r.AreaId], r.RowCode, r.EventBoxId!.Value, r.BoxCode!)
            {
                LotId = lot == null ? null : r.LotId,
                Source = f.Category == "molting" ? r.EventSource ?? "unknown" : f.Category,
                Cause = r.DeathCause?.ToString(), WeightGram = r.WeightGram,
                MoltedAt = pair?.Molt?.OccurredAt, HarvestedAt = pair?.Harvest?.OccurredAt, EarlierMoltAt = pair?.Earlier,
                ReviewAgainstUtc = pair?.Review == true
                    ? f.Category == "harvest" ? pair.Molt!.OccurredAt : pair.Harvest!.OccurredAt : null,
                Voucher = pair?.Harvest is { } h ? vouchers.GetValueOrDefault(h.EventId) : null
            };
        }).ToArray();

        bool Match(ProductionEventDto e) =>
            (f.Search == null || DashboardProductionTrends.Matches(e, f.Search))
            && (f.CrabLotId == null || f.CrabLotId == e.LotId) && (f.VoucherId == null || f.VoucherId == e.Voucher?.Id)
            && (f.Source == null || f.Source == e.Source) && (f.Cause == null || f.Cause == e.Cause)
            && f.Status switch
            {
                "review" => e.RequiresReview,
                "valid" => e.MoltedAt <= e.HarvestedAt || e.EarlierMoltAt.HasValue,
                "unharvested" => e.HarvestedAt == null,
                "unweighed" => e.WeightGram == null,
                "unrecorded" => e.MoltedAt == null,
                "unknown" => e.Cause == nameof(MortalityCause.Unknown),
                _ => true
            };
        var matching = events.Where(Match).ToArray();
        var ordered = f.Category == "harvest"
            ? matching.OrderByDescending(e => e.Voucher?.CompletedAt).ThenBy(e => e.Voucher?.Id).ThenBy(e => e.CrabCode)
            : matching.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.CrabCode);
        var page = ordered.ThenBy(e => e.EventId).Skip((f.Page - 1) * f.PageSize).Take(f.PageSize).ToArray();
        if (page.Length > 0) await PopulateTodayAsync(f.Category, page, allowed, trends, ct);
        return new(areaId, now, f, summary, matching.Length, page,
            events.Where(e => e.LotId.HasValue).Select(e => new ProductionTodayOption(e.LotId!.Value, e.LotCode!))
                .Distinct().OrderBy(l => l.Code).ToArray(),
            vouchers.Values.Select(v => new ProductionTodayOption(v.Id, v.Code)).Distinct().OrderBy(v => v.Code).ToArray(),
            f.Category == "molting" ? events.Select(e => e.Source!).Distinct().Order().ToArray() : [],
            events.Select(e => e.Cause).OfType<string>().Distinct().Order().ToArray());
    }

    // Enrich only the visible page. Never return notes, raw snapshots or unverified voucher lines.
    private async Task PopulateTodayAsync(string kind, ProductionEventDto[] page, HashSet<Guid> allowed,
        DashboardProductionTrends trends, CancellationToken ct)
    {
        var ids = page.Select(e => e.EventId).ToArray();
        if (kind == "stocking")
        {
            var lots = page.Select(e => e.LotId).OfType<Guid>().Distinct().ToArray();
            if (lots.Length == 0) return;
            var all = allowed.ToArray();
            var selected = areas!.ToArray();
            var links = uow.CrabLotAreas.Query();
            // Approved summaries describe a lot/area, not an inferred individual staff assignment.
            var history = await (from s in uow.CrabLotStockingSummaries.Query()
                join a in uow.CrabLotStockingAssignments.Query() on s.StockingAssignmentId equals a.Id
                where lots.Contains(s.CrabLotId) && selected.Contains(s.FarmingAreaId)
                    && s.CrabLotId == a.CrabLotId && s.FarmingAreaId == a.FarmingAreaId
                    && !links.Any(l => l.CrabLotId == s.CrabLotId && !all.Contains(l.FarmingAreaId))
                    && s.InvalidatedAt == null && s.Status == CrabLotStockingSummaryStatuses.Approved
                select new { s.CrabLotId, s.FarmingAreaId, s.Revision, s.Status, s.RegisteredCount,
                    s.BoxCount, s.TotalInitialWeightGram, s.ReviewedAt }).ReadListAsync(ct);
            var approved = history.GroupBy(s => (s.CrabLotId, s.FarmingAreaId)).ToDictionary(g => g.Key, g =>
            {
                var s = g.OrderByDescending(x => x.Revision).First();
                return new StockingReviewDto(s.Revision, s.Status, s.RegisteredCount, s.BoxCount, s.TotalInitialWeightGram, s.ReviewedAt);
            });
            for (var i = 0; i < page.Length; i++)
                if (page[i].LotId is Guid lot)
                    page[i] = page[i] with { StockingSummary = approved.GetValueOrDefault((lot, page[i].AreaId)) };
        }
        else if (kind == "molting")
        {
            await trends.PopulatePageAsync(page, ct);
        }
        else if (kind == "mortality")
        {
            var records = (await uow.CrabMortalityRecords.Query()
                .Where(d => ids.Contains(d.Id) && d.ConfirmationStatus == "Confirmed")
                .Select(d => new { d.Id, d.CrabId, d.CreatedAt, d.RecordedBy, d.ConfirmedAt, d.ConfirmedBy,
                    d.CarapaceLengthMm, d.CarapaceWidthMm }).ReadListAsync(ct)).ToDictionary(d => (d.Id, d.CrabId));
            var users = records.Values.SelectMany(d => new Guid?[] { d.RecordedBy, d.ConfirmedBy })
                .OfType<Guid>().Where(id => id != Guid.Empty).Distinct().ToArray();
            var names = (await uow.Users.Query().Where(u => users.Contains(u.Id))
                .Select(u => new { u.Id, u.FullName }).ReadListAsync(ct)).ToDictionary(u => u.Id, u => u.FullName);
            for (var i = 0; i < page.Length; i++)
                if (records.TryGetValue((page[i].EventId, page[i].CrabId), out var d))
                    page[i] = page[i] with { RecordedAt = d.CreatedAt, ConfirmedAt = d.ConfirmedAt,
                        RecordedByName = names.GetValueOrDefault(d.RecordedBy),
                        ConfirmedByName = names.GetValueOrDefault(d.ConfirmedBy.GetValueOrDefault()),
                        CarapaceLengthMm = d.CarapaceLengthMm, CarapaceWidthMm = d.CarapaceWidthMm };
        }
        else if (kind == "harvest")
        {
            var lines = (await (from h in uow.CrabHarvestHistories.Query()
                join l in uow.HarvestLines.Query() on h.HarvestLineId equals (Guid?)l.Id
                where ids.Contains(h.Id) && h.CrabId == l.CrabId && l.Result == "passed"
                select new { h.Id, h.CrabId, l.BoxId, l.HarvestVoucherId, l.Grade, l.CarapaceWidthMm, l.CarapaceLengthMm })
                .ReadListAsync(ct)).ToDictionary(l => l.Id);
            for (var i = 0; i < page.Length; i++)
                if (lines.TryGetValue(page[i].EventId, out var l) && l.CrabId == page[i].CrabId
                    && l.BoxId == page[i].BoxId && l.HarvestVoucherId == page[i].Voucher?.Id)
                    page[i] = page[i] with { Grade = l.Grade, CarapaceLengthMm = l.CarapaceLengthMm,
                        CarapaceWidthMm = l.CarapaceWidthMm };
        }
    }
}
