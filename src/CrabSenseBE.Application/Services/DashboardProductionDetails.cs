using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

internal sealed partial class DashboardProductionTrends
{
    public async Task<ProductionDetailPageDto> DetailsAsync(Guid? areaId, ProductionDetailFilter filter,
        CancellationToken ct)
    {
        var window = Period(areaId, filter.Range, filter.Date);
        var search = filter.Search?.Trim();
        if (filter.Category is not ("all" or "molting" or "mortality" or "harvest")
            || filter.Page is < 1 or > 100000 || filter.PageSize is < 1 or > 50
            || search?.Length > 80 || search?.Any(char.IsControl) == true)
            throw AppException.BadRequest("Bộ lọc chi tiết sản xuất không hợp lệ.");
        filter = filter with { Search = string.IsNullOrEmpty(search) ? null : search };
        HashSet<Guid> scope = areaId is Guid id ? [id] : allowed;
        var ids = scope.ToArray();
        var areas = (await uow.FarmingAreas.Query().Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Code }).ReadListAsync(ct)).ToDictionary(a => a.Id, a => a.Code);
        var cards = new DashboardCards(uow, scope, now);
        var days = window.Days();
        var rows = new List<(string Kind, DashboardCardRowDto Row)>();
        foreach (var kind in new[] { "molting", "harvest", "mortality" })
        {
            // Pick the same representative as the cards BEFORE applying search or paging.
            var daily = await cards.ProductionRows(kind, window.FromUtc)
                .Where(e => e.OccurredAt < window.UntilUtc)
                .GroupBy(e => new { Date = e.OccurredAt!.Value.AddHours(7).Date, e.Id })
                .Select(g => g.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.BoxCode)
                    .ThenBy(e => e.EventId).First()).ReadListAsync(ct);
            foreach (var row in daily)
            {
                var day = days[row.OccurredAt!.Value.AddHours(7).Date];
                if (kind == "harvest") day.Harvest(row.WeightGram);
                else if (kind == "molting") day.Molted++;
                else day.Deaths++;
                rows.Add((kind, row));
            }
        }

        var harvests = rows.Where(r => r.Kind == "harvest").Select(r => r.Row).ToArray();
        var vouchers = await VerifiedVouchersAsync(harvests, ct);
        var review = await TimeDiscrepanciesAsync(cards, rows, ct);
        var lotIds = rows.Select(r => r.Row.LotId).OfType<Guid>().Distinct().ToArray();
        var lots = (await uow.CrabLots.Query().Where(l => lotIds.Contains(l.Id))
            .Select(l => new { l.Id, l.LotCode }).ReadListAsync(ct)).ToDictionary(l => l.Id, l => l.LotCode);

        // The header describes the selected chart period. A search filters only the list.
        var matching = rows.Where(r => filter.Category == "all" || filter.Category == r.Kind)
            .Select(r =>
            {
                var e = r.Row;
                return new ProductionEventDto(r.Kind, e.EventId, e.OccurredAt!.Value, e.Id, e.Code,
                    e.LotId is Guid lot ? lots.GetValueOrDefault(lot) : null, e.AreaId, areas[e.AreaId],
                    e.RowCode, e.EventBoxId!.Value, e.BoxCode!)
                {
                    WeightGram = e.WeightGram,
                    Voucher = r.Kind == "harvest" ? vouchers.GetValueOrDefault(e.EventId) : null,
                    Source = r.Kind == "harvest" ? "harvest" : null,
                    ReviewAgainstUtc = review.TryGetValue((r.Kind, e.EventId), out var other) ? other : null
                };
            })
            .Where(e => filter.Search == null || Matches(e, filter.Search)).ToList();
        var ordered = filter.Category == "harvest"
            ? matching.OrderByDescending(e => e.Voucher?.CompletedAt).ThenBy(e => e.Voucher?.Id).ThenBy(e => e.CrabCode)
            : matching.OrderByDescending(e => e.OccurredAt).ThenBy(e => e.Category, StringComparer.Ordinal);
        var page = ordered.ThenByDescending(e => e.OccurredAt).ThenBy(e => e.EventId)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToArray();
        await PopulatePageAsync(page, ct);
        return new(areaId, now, DateOnly.FromDateTime(window.Start), DateOnly.FromDateTime(window.End),
            filter, Summarize(days.Values), vouchers.Values.Select(v => v.Id).Distinct().Count(), matching.Count, page);
    }

    internal static bool Matches(ProductionEventDto e, string text) =>
        e.CrabCode.Contains(text, StringComparison.OrdinalIgnoreCase)
        || e.BoxCode.Contains(text, StringComparison.OrdinalIgnoreCase)
        || e.LotCode?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
        || e.Voucher?.Code.Contains(text, StringComparison.OrdinalIgnoreCase) == true;

    // An observation made while processing a harvest can be logged later than the harvest.
    // Compare only the same crab, area and farm day. Never move or discard either timestamp.
    private static async Task<Dictionary<(string, Guid), DateTime>> TimeDiscrepanciesAsync(DashboardCards cards,
        IEnumerable<(string Kind, DashboardCardRowDto Row)> rows, CancellationToken ct)
    {
        var result = new Dictionary<(string, Guid), DateTime>();
        var candidates = new List<(DashboardCardRowDto Molt, DashboardCardRowDto Harvest)>();
        foreach (var group in rows.GroupBy(r => (r.Row.Id, r.Row.AreaId, r.Row.OccurredAt!.Value.AddHours(7).Date)))
        {
            var molt = group.FirstOrDefault(r => r.Kind == "molting").Row;
            var harvest = group.FirstOrDefault(r => r.Kind == "harvest").Row;
            if (molt?.OccurredAt is not DateTime m || harvest?.OccurredAt is not DateTime h || m <= h) continue;
            candidates.Add((molt, harvest));
        }
        if (candidates.Count == 0) return result;
        var ids = candidates.Select(c => c.Molt.Id).Distinct().ToArray();
        var observations = (await cards.ProductionRows("molting", DateTime.MinValue)
            .Where(m => ids.Contains(m.Id)).ReadListAsync(ct)).ToLookup(m => (m.Id, m.AreaId));
        foreach (var (molt, harvest) in candidates)
        {
            var evidence = DashboardCards.MoltForHarvest(observations[(molt.Id, molt.AreaId)], harvest);
            if (evidence?.OccurredAt <= harvest.OccurredAt) continue;
            result[("molting", molt.EventId)] = harvest.OccurredAt!.Value;
            result[("harvest", harvest.EventId)] = molt.OccurredAt!.Value;
        }
        return result;
    }

    internal async Task<Dictionary<Guid, ProductionVoucherDto>> VerifiedVouchersAsync(
        DashboardCardRowDto[] harvests, CancellationToken ct)
    {
        if (harvests.Length == 0) return [];
        var byId = harvests.ToDictionary(h => h.EventId);
        var ids = byId.Keys.ToArray();
        var candidates = await (from h in uow.CrabHarvestHistories.Query()
            join l in uow.HarvestLines.Query() on h.HarvestLineId equals (Guid?)l.Id
            join v in uow.HarvestVouchers.Query() on l.HarvestVoucherId equals v.Id
            where ids.Contains(h.Id) && l.CrabId == h.CrabId && l.Result == "passed"
                && v.Status == HarvestStatus.Completed && (v.ExecutionCompletedAt ?? v.ConfirmedAt ?? v.HarvestDate) <= now
            select new { h.Id, h.CrabId, l.BoxId, v.FarmingAreaId, VoucherId = v.Id, v.VoucherCode, v.ConfirmedAt,
                Completed = v.ExecutionCompletedAt ?? v.ConfirmedAt ?? v.HarvestDate }).ReadListAsync(ct);
        // A legacy history can still count without granting access to a different area's voucher.
        return candidates.Where(v => byId[v.Id].AreaId == v.FarmingAreaId && byId[v.Id].EventBoxId == v.BoxId
                && byId[v.Id].Id == v.CrabId)
            .ToDictionary(v => v.Id, v => new ProductionVoucherDto(v.VoucherId, v.VoucherCode, v.Completed, v.ConfirmedAt));
    }

    internal async Task PopulatePageAsync(ProductionEventDto[] page, CancellationToken ct)
    {
        var moltIds = page.Where(e => e.Category == "molting").Select(e => e.EventId).ToArray();
        if (moltIds.Length > 0)
        {
            var molts = (await uow.MoltingRecords.Query()
                .Where(m => moltIds.Contains(m.Id) && !m.IsVoided && m.Result.ToLower() == "success")
                .Select(m => new { m.Id, m.CrabId, m.Source, m.WeightBeforeGram, m.WeightAfterGram })
                .ReadListAsync(ct)).ToDictionary(m => (m.Id, m.CrabId));
            for (var i = 0; i < page.Length; i++)
                if (page[i].Category == "molting" && molts.TryGetValue((page[i].EventId, page[i].CrabId), out var m))
                    page[i] = page[i] with { Source = m.Source, WeightBeforeGram = m.WeightBeforeGram,
                        WeightAfterGram = m.WeightAfterGram };
        }
        var deathIds = page.Where(e => e.Category == "mortality").Select(e => e.EventId).ToArray();
        if (deathIds.Length > 0)
        {
            var deaths = (await uow.CrabMortalityRecords.Query()
                .Where(d => deathIds.Contains(d.Id) && d.ConfirmationStatus == "Confirmed")
                .Select(d => new { d.Id, d.CrabId, d.Cause, d.ConfirmedAt, d.WeightGram })
                .ReadListAsync(ct)).ToDictionary(d => (d.Id, d.CrabId));
            for (var i = 0; i < page.Length; i++)
                if (page[i].Category == "mortality" && deaths.TryGetValue((page[i].EventId, page[i].CrabId), out var d))
                    page[i] = page[i] with { Source = "mortality", Cause = d.Cause.ToString(),
                        ConfirmedAt = d.ConfirmedAt, WeightGram = d.WeightGram };
        }
    }
}
