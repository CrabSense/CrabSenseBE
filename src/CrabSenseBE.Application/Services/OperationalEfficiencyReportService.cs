using CrabSenseBE.Application.DTOs.Reports;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Application.Common;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Current recorded status of crabs stocked during the selected UTC calendar
/// period, scoped by current assigned box; not a historical as-of report.
/// Rates use the same nonempty cohort denominator. No inferred health score.
/// </summary>
public class OperationalEfficiencyReportService
    : IOperationalEfficiencyReportService
{
    private readonly ReportAreaGate _areas;
    private readonly KpiCalculationService _kpi;

    public OperationalEfficiencyReportService(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _areas = new ReportAreaGate(uow, currentUser);
        _kpi = new KpiCalculationService(uow);
    }

    public async Task<OperationalEfficiencyDto>
        GetOperationalEfficiencyReportAsync(
            OperationalEfficiencyFilterDto filter,
            CancellationToken cancellationToken = default)
    {
        if (filter is null)
        {
            throw AppException.BadRequest(
                "Operational efficiency filter is required.");
        }

        if (filter.FromDate.HasValue &&
            filter.ToDate.HasValue &&
            filter.FromDate.Value.Date > filter.ToDate.Value.Date)
        {
            throw AppException.BadRequest(
                "FromDate cannot be greater than ToDate.");
        }

        if (filter.FarmingAreaId == Guid.Empty)
            throw AppException.BadRequest("FarmingAreaId must not be empty.");

        // Dùng cùng phạm vi khu/lô và cùng cohort-sự kiện với KPI Dashboard.
        var areaIds = await _areas.AreasAsync(filter.FarmingAreaId, cancellationToken);
        var periodStartUtc = filter.FromDate?.Date;
        var periodEndUtc = filter.ToDate?.Date.AddDays(1);
        var kpi = await _kpi.CalculateAsync(
            areaIds,
            periodStartUtc,
            periodEndUtc,
            filter.CrabLotId,
            cancellationToken);
        var aliveRate = kpi.TotalCrabs == 0
            ? (decimal?)null
            : decimal.Round(kpi.AliveCrabs * 100m / kpi.TotalCrabs, 2);
        var unclassified = Math.Max(
            0,
            kpi.TotalCrabs - kpi.AliveCrabs - kpi.HarvestedCrabs - kpi.DeadCrabs);

        return new OperationalEfficiencyDto(
            TotalCrabs: kpi.TotalCrabs,
            AliveCrabs: kpi.AliveCrabs,
            MoltingCrabs: kpi.MoltingCrabs,
            MoltedCrabs: kpi.MoltedCrabs,
            HarvestedCrabs: kpi.HarvestedCrabs,
            DeadCrabs: kpi.DeadCrabs,
            UnclassifiedCrabs: unclassified,

            SurvivalRate: kpi.Summary.SurvivalRate,
            MoltingRate: kpi.Summary.MoltingRate,
            HarvestRate: kpi.Summary.HarvestRate,
            MortalityRate: kpi.Summary.MortalityRate,
            AliveRate: aliveRate,

            HealthScore: null,
            FarmingAreaId: filter.FarmingAreaId,
            CohortBasis: "dashboard-kpi-event-cohort-v1",
            SurvivalCrabs: kpi.SurvivalCrabs,
            TotalHarvestWeightKg: kpi.Summary.TotalHarvestWeightKg,
            MoltingAmongHarvestedRate: kpi.Summary.MoltingAmongHarvestedRate);
    }
}