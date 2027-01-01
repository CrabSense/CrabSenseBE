using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

internal sealed partial class DashboardProductionKpis
{
    private const string BeforeHarvest = "moltingAmongHarvestedRate";
    private const string Weight = "totalHarvestWeightKg";

    private static bool Supports(string metric, string status) => metric switch
    {
        BeforeHarvest => status is "all" or "included" or "review" or "unrecorded",
        Weight => status is "all" or "included" or "unweighed",
        "survivalRate" or "moltingRate" or "harvestRate" or "mortalityRate" =>
            status is "all" or "included" or "excluded",
        _ => false
    };

    private static (string Status, bool Included) Classify(Member m, string metric)
    {
        var outcome = m.Harvest != null ? "harvested" : m.Death != null ? "dead" :
            m.Status == CrabStatus.Missing ? "missing" : m.Alive ? "alive" : "other";
        return metric switch
        {
            "survivalRate" => (outcome, m.Survived),
            "moltingRate" => (m.Molt != null ? "molted" : "unrecorded", m.Molt != null),
            "harvestRate" => (outcome, m.Harvest != null),
            "mortalityRate" => (outcome, m.Death != null),
            Weight => (m.Harvest?.WeightGram != null ? "weighed" : "unweighed", m.Harvest?.WeightGram != null),
            BeforeHarvest => (m.Review ? "review" : m.Before ? "before" : "unrecorded", m.Before),
            _ => throw AppException.BadRequest("KPI không hợp lệ.")
        };
    }

    public async Task<KpiDetailPageDto> DetailsAsync(Guid? areaId, Guid? lotId, DateTime? start,
        DateTime? end, KpiDetailFilter filter, CancellationToken ct)
    {
        var (type, current, previous) = Windows(start, end);
        var window = filter.Period switch
        {
            "current" => current,
            "previous" when previous != null => previous,
            _ => throw AppException.BadRequest("Kỳ đối chiếu không hợp lệ.")
        };
        var search = filter.Search?.Trim();
        if (!Supports(filter.Metric, filter.Status) || search?.Length > 80 || search?.Any(char.IsControl) == true
            || filter.Page is < 1 or > 100000 || filter.PageSize is < 1 or > 50)
            throw AppException.BadRequest("Bộ lọc chi tiết KPI không hợp lệ.");
        filter = filter with { Search = string.IsNullOrEmpty(search) ? null : search };
        var data = await LoadAsync(areaId, lotId, window.Start, window.End, ct);
        var members = Members(data, window).ToArray();
        var summary = Summarize(window, members);
        var ids = areaId.HasValue ? new[] { areaId.Value } : allowed.ToArray();
        var lots = members.Select(m => m.Stay.LotId).Distinct().ToArray();
        var lotCodes = (await (from l in uow.CrabLots.Query()
            join link in uow.CrabLotAreas.Query() on l.Id equals link.CrabLotId
            where lots.Contains(l.Id) && ids.Contains(link.FarmingAreaId)
            select new { l.Id, l.LotCode }).Distinct().ReadListAsync(ct)).ToDictionary(l => l.Id, l => l.LotCode);
        var areas = (await uow.FarmingAreas.Query().Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Code }).ReadListAsync(ct)).ToDictionary(a => a.Id, a => a.Code);
        var events = new DashboardProductionTrends(uow, allowed, now);
        var vouchers = await events.VerifiedVouchersAsync(members.Where(m => m.Harvest != null)
            .Select(m => m.Harvest!).ToArray(), ct);

        // The list uses the indicator's own denominator. Filters never change the header.
        bool Matches(string? text) => filter.Search == null ||
            text?.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) == true;
        var matches = new List<(Member Member, string Status, bool Included)>();
        foreach (var member in members)
        {
            if (filter.Metric is BeforeHarvest or Weight && member.Harvest == null) continue;
            var (status, included) = Classify(member, filter.Metric);
            if (filter.Status != "all" && filter.Status != status &&
                filter.Status != (included ? "included" : "excluded")) continue;
            var box = LocationFor(member, filter.Metric);
            if (!Matches(member.Stay.Code) && !Matches(box?.BoxCode ?? member.Stay.BoxCode)
                && !Matches(lotCodes.GetValueOrDefault(member.Stay.LotId))
                && !Matches(member.Harvest == null ? null : vouchers.GetValueOrDefault(member.Harvest.EventId)?.Code))
                continue;
            matches.Add((member, status, included));
        }
        var page = matches.OrderByDescending(r => r.Status is "review" or "unweighed")
            .ThenByDescending(r => r.Included).ThenBy(r => r.Member.Stay.Code, StringComparer.Ordinal)
            .ThenBy(r => r.Member.Stay.Id).Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToArray();
        var items = new List<KpiDetailItemDto>();
        var evidence = new List<ProductionEventDto>();
        foreach (var (member, status, included) in page)
        {
            var place = LocationFor(member, filter.Metric);
            var stay = member.Stay;
            var area = place?.AreaId ?? stay.AreaId;
            var molt = filter.Metric == BeforeHarvest ? member.HarvestMolt : member.Molt;
            var harvest = member.Harvest;
            var item = new KpiDetailItemDto(stay.Id, stay.Code, lotCodes.GetValueOrDefault(stay.LotId),
                area, areas[area], place?.EventBoxId ?? stay.BoxId, place?.BoxCode ?? stay.BoxCode,
                place?.RowCode ?? stay.RowCode, status, included, molt?.OccurredAt, harvest?.OccurredAt,
                member.Death?.OccurredAt, harvest?.WeightGram,
                harvest == null ? null : vouchers.GetValueOrDefault(harvest.EventId));
            items.Add(item);
            var detail = filter.Metric is BeforeHarvest or "moltingRate" ? molt : member.Death;
            if (detail != null)
                evidence.Add(new(detail == molt ? "molting" : "mortality", detail.EventId,
                    detail.OccurredAt!.Value, stay.Id, stay.Code, item.LotCode, detail.AreaId,
                    areas[detail.AreaId], detail.RowCode, detail.EventBoxId!.Value, detail.BoxCode!));
        }
        var extra = evidence.ToArray();
        await events.PopulatePageAsync(extra, ct);
        var byCrab = extra.ToDictionary(e => e.CrabId);
        for (int i = 0; i < items.Count; i++)
            if (byCrab.TryGetValue(items[i].CrabId, out var source))
                items[i] = items[i] with { Source = source.Source, WeightBeforeGram = source.WeightBeforeGram,
                    WeightAfterGram = source.WeightAfterGram, Cause = source.Cause, ConfirmedAt = source.ConfirmedAt,
                    WeightGram = source.Category == "mortality" ? source.WeightGram : items[i].WeightGram };

        return new(areaId, lotId, type, now, filter, summary, vouchers.Values.Select(v => v.Id).Distinct().Count(),
            matches.Count, items);
    }

    private static DashboardCardRowDto? LocationFor(Member member, string metric) => metric switch
    {
        "moltingRate" => member.Molt,
        "mortalityRate" => member.Death,
        _ => member.Harvest ?? member.Death
    };
}
