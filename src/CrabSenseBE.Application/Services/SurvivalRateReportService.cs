using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Reports;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Báo cáo tỷ lệ sống, chết và thu hoạch theo cùng công thức KPI Dashboard.
/// </summary>
public class SurvivalRateReportService : ISurvivalRateReportService
{
    private readonly IUnitOfWork _uow;
    private readonly ReportAreaGate _areas;
    private readonly KpiCalculationService _kpi;

    public SurvivalRateReportService(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _areas = new ReportAreaGate(uow, currentUser);
        _kpi = new KpiCalculationService(uow);
    }

    public async Task<SurvivalRateReportDto> GetSurvivalRateReportAsync(
        SurvivalRateFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        if (filter is null)
            throw AppException.BadRequest("Survival rate filter is required.");
        if (filter.FromDate.HasValue && filter.ToDate.HasValue
            && filter.FromDate.Value.Date > filter.ToDate.Value.Date)
            throw AppException.BadRequest("FromDate cannot be greater than ToDate.");
        if (filter.AreaId.HasValue
            && !await _uow.FarmingAreas.AnyAsync(
                area => area.Id == filter.AreaId.Value, cancellationToken))
            throw AppException.NotFound("Không tìm thấy khu vực.");

        var areaIds = await _areas.AreasAsync(filter.AreaId, cancellationToken);
        var (start, end) = new ReportCalendar(filter.FarmCalendar).Bounds(filter.FromDate, filter.ToDate);

        // Cohort, tử số, mẫu số và sự kiện đều tính cùng công thức KPI đã chốt.
        var kpi = await _kpi.CalculateAsync(
            areaIds, start, end, filter.CrabLotId, cancellationToken, farmCalendar: filter.FarmCalendar);

        if (!filter.FarmCalendar && filter.CrabLotId is Guid selectedLotId
            && !filter.AreaId.HasValue
            && !filter.FromDate.HasValue
            && !filter.ToDate.HasValue)
        {
            var lot = await _uow.CrabLots.GetByIdAsync(
                selectedLotId, cancellationToken);

            if (lot?.ClosedAt is not null
                && lot.RegisteredCountAtClose is int total
                && lot.AliveCountAtClose is int alive
                && lot.DeadCountAtClose is int dead
                && lot.HarvestedCountAtClose is int harvested)
            {
                var missing = lot.MissingCountAtClose ?? 0;
                var survived = alive + harvested;

                decimal Rate(int numerator) =>
                    total == 0
                        ? 0m
                        : decimal.Round(numerator * 100m / total, 2);

                return new SurvivalRateReportDto(
                    TotalCrabs: total,
                    AliveCrabs: alive,
                    DeadCrabs: dead,
                    HarvestedCrabs: harvested,
                    SurvivalRate: Rate(survived),
                    MortalityRate: Rate(dead),
                    HarvestRate: Rate(harvested),
                    ByAreas: [],
                    Trend: [],
                    MissingCrabs: missing,
                    MissingRate: Rate(missing),
                    SurvivalCrabs: survived);
            }
        }

        // Tổng theo khu cũng lấy cùng cohort/event, không suy khu từ box cuối cùng.
        var reportAreaIds = areaIds
            ?? (await _uow.FarmingAreas.GetAllAsync(cancellationToken))
                .Select(area => area.Id)
                .ToHashSet();
        if (filter.CrabLotId is Guid lotId)
        {
            var links = await _uow.CrabLotAreas.FindAsync(link => link.CrabLotId == lotId, cancellationToken);
            reportAreaIds = links.Select(l => l.FarmingAreaId).Where(reportAreaIds.Contains).ToHashSet();
        }
        var areaNames = (await _uow.FarmingAreas.GetAllAsync(cancellationToken))
            .Where(area => reportAreaIds.Contains(area.Id))
            .ToDictionary(area => area.Id, area => area.Name);
        var byAreas = new List<SurvivalByAreaDto>();
        foreach (var areaId in reportAreaIds)
        {
            if (!areaNames.TryGetValue(areaId, out var areaName))
                continue;

            var areaKpi = areaIds?.Count == 1 ? kpi : await _kpi.CalculateAsync(
                new HashSet<Guid> { areaId },
                start,
                end,
                filter.CrabLotId,
                cancellationToken, farmCalendar: filter.FarmCalendar, summaryOnly: true);
            var missingRate = areaKpi.TotalCrabs == 0
                ? 0m
                : decimal.Round(areaKpi.MissingCrabs * 100m / areaKpi.TotalCrabs, 2);
            byAreas.Add(new SurvivalByAreaDto(
                areaId,
                areaName,
                areaKpi.TotalCrabs,
                areaKpi.AliveCrabs,
                areaKpi.DeadCrabs,
                areaKpi.HarvestedCrabs,
                filter.FarmCalendar ? areaKpi.Summary.SurvivalRate : areaKpi.Summary.SurvivalRate ?? 0m,
                filter.FarmCalendar ? areaKpi.Summary.MortalityRate : areaKpi.Summary.MortalityRate ?? 0m,
                filter.FarmCalendar ? areaKpi.Summary.HarvestRate : areaKpi.Summary.HarvestRate ?? 0m,
                areaKpi.MissingCrabs,
                missingRate,
                areaKpi.SurvivalCrabs));
        }

        // Xu hướng ngày tính cohort và sự kiện của chính ngày đó.
        var trend = kpi.Trend
            .Select(item => new SurvivalTrendDto(
                item.Date,
                item.TotalCrabs,
                item.AliveCrabs,
                item.DeadCrabs,
                item.HarvestedCrabs,
                item.SurvivalRate ?? 0m,
                item.MissingCrabs,
                item.TotalCrabs == 0
                    ? 0m
                    : decimal.Round(item.MissingCrabs * 100m / item.TotalCrabs, 2),
                item.SurvivalCrabs))
            .ToList();

        var overallMissingRate = kpi.TotalCrabs == 0
            ? 0m
            : decimal.Round(kpi.MissingCrabs * 100m / kpi.TotalCrabs, 2);
        return new SurvivalRateReportDto(
            TotalCrabs: kpi.TotalCrabs,
            AliveCrabs: kpi.AliveCrabs,
            DeadCrabs: kpi.DeadCrabs,
            HarvestedCrabs: kpi.HarvestedCrabs,
            SurvivalRate: filter.FarmCalendar ? kpi.Summary.SurvivalRate : kpi.Summary.SurvivalRate ?? 0m,
            MortalityRate: filter.FarmCalendar ? kpi.Summary.MortalityRate : kpi.Summary.MortalityRate ?? 0m,
            HarvestRate: filter.FarmCalendar ? kpi.Summary.HarvestRate : kpi.Summary.HarvestRate ?? 0m,
            ByAreas: byAreas.OrderBy(area => area.AreaName).ToList(),
            Trend: trend,
            MissingCrabs: kpi.MissingCrabs,
            MissingRate: overallMissingRate,
            SurvivalCrabs: kpi.SurvivalCrabs);
    }
}
