using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Reports;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public class MoltingReportService : IMoltingReportService
{
    private readonly IUnitOfWork _uow;
    private readonly ReportAreaGate _areas;
    private readonly KpiCalculationService _kpi;

    public MoltingReportService(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _areas = new ReportAreaGate(uow, currentUser);
        _kpi = new KpiCalculationService(uow);
    }

    public Task<MoltingReportDto> GetMoltingReportAsync(
        CancellationToken ct = default) =>
        GetMoltingReportAsync(new MoltingReportFilterDto(null, null, null), ct);

    public async Task<MoltingReportDto> GetMoltingReportAsync(
        MoltingReportFilterDto filter,
        CancellationToken ct = default)
    {
        if (filter is null)
            throw AppException.BadRequest("Molting report filter is required.");
        if (filter.FromDate.HasValue && filter.ToDate.HasValue
            && filter.FromDate.Value.Date > filter.ToDate.Value.Date)
            throw AppException.BadRequest("FromDate cannot be greater than ToDate.");

        var areaIds = await _areas.AreasAsync(filter.AreaId, ct);
        var (start, end) = new ReportCalendar(filter.FarmCalendar).Bounds(filter.FromDate, filter.ToDate);

        // Dùng cùng cohort, mẫu số và sự kiện lột thành công với KPI Dashboard.
        var kpi = await _kpi.CalculateAsync(areaIds, start, end, filter.CrabLotId, ct, farmCalendar: filter.FarmCalendar);

        // Gộp từng khu bằng cùng công thức; lô-khu là nguồn xác định phạm vi.
        var reportAreaIds = areaIds
            ?? (await _uow.FarmingAreas.GetAllAsync(ct))
                .Select(area => area.Id)
                .ToHashSet();
        if (filter.CrabLotId is Guid lot)
        {
            var links = await _uow.CrabLotAreas.FindAsync(link => link.CrabLotId == lot, ct);
            reportAreaIds = links.Select(l => l.FarmingAreaId).Where(reportAreaIds.Contains).ToHashSet();
        }
        var areaNames = (await _uow.FarmingAreas.GetAllAsync(ct))
            .Where(area => reportAreaIds.Contains(area.Id))
            .ToDictionary(area => area.Id, area => area.Name);
        var byAreas = new List<MoltingByAreaDto>();
        foreach (var areaId in reportAreaIds)
        {
            if (!areaNames.TryGetValue(areaId, out var areaName))
                continue;

            var areaKpi = areaIds?.Count == 1 ? kpi : await _kpi.CalculateAsync(
                new HashSet<Guid> { areaId }, start, end, filter.CrabLotId, ct,
                farmCalendar: filter.FarmCalendar, summaryOnly: true);
            byAreas.Add(new MoltingByAreaDto(
                areaId,
                areaName,
                areaKpi.TotalCrabs,
                areaKpi.MoltingCrabs,
                areaKpi.MoltedCrabs,
                filter.FarmCalendar ? areaKpi.Summary.MoltingRate : areaKpi.Summary.MoltingRate ?? 0m,
                areaKpi.Summary.MoltingAmongHarvestedRate, areaKpi.PendingReconciliationCount));
        }

        // Mỗi điểm xu hướng dùng cohort riêng của ngày và chỉ ghi nhận lột thành công.
        var trend = kpi.Trend
            .Select(item => new MoltingTrendDto(
                item.Date,
                0,
                item.MoltedCrabs,
                item.MoltingRate ?? 0m,
                item.MoltingAmongHarvestedRate))
            .ToList();

        return new MoltingReportDto(
            kpi.TotalCrabs,
            kpi.MoltingCrabs,
            kpi.MoltedCrabs,
            filter.FarmCalendar ? kpi.Summary.MoltingRate : kpi.Summary.MoltingRate ?? 0m,
            byAreas.OrderBy(area => area.AreaName).ToList(),
            trend,
            kpi.Summary.MoltingAmongHarvestedRate, kpi.PendingReconciliationCount);
    }
}
