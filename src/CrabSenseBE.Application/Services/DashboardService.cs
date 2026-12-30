using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public partial class DashboardService : IDashboardService
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;
    private readonly KpiCalculationService _kpi;

    public DashboardService(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
        _kpi = new KpiCalculationService(uow);
    }

    public async Task<ApiResponse<DashboardOverviewDto>> GetOverviewAsync(
        Guid? farmingAreaId = null,
        DateTimeOffset? periodStartUtc = null,
        DateTimeOffset? periodEndUtc = null,
        Guid? crabLotId = null,
        CancellationToken ct = default,
        bool includeKpi = true, bool allowPartial = false)
    {
        if ((!includeKpi && (periodStartUtc.HasValue || crabLotId.HasValue))
            || periodStartUtc.HasValue != periodEndUtc.HasValue
            || (periodStartUtc.HasValue
                && (periodEndUtc <= periodStartUtc
                    || periodStartUtc >= DateTimeOffset.UtcNow))
            || crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Tham số lô cua hoặc khoảng thời gian KPI không hợp lệ.");
        }

        var areaIds = await _areas.SelectionAsync(farmingAreaId, ct);
        var role = (await _areas.CurrentUserAsync(ct))?.Role;
        var kpiSummary = !includeKpi ? null : (await _kpi.CalculateAsync(
            areaIds, periodStartUtc?.UtcDateTime, periodEndUtc?.UtcDateTime, crabLotId,
            ct, includeFrozenInventory: true)).Summary;

        var cards = new DashboardCards(_uow, areaIds, DateTime.UtcNow);
        var snapshot = await cards.OverviewAsync(role, kpiSummary, ct,
            allowPartial && !includeKpi && role == UserRole.FarmAdministrator && areaIds != null);
        var version = ScopeVersion(farmingAreaId, areaIds);
        return ApiResponse<DashboardOverviewDto>.Ok(snapshot with
        {
            FarmingAreaId = farmingAreaId,
            ScopeVersion = version,
            MoltingReview = snapshot.MoltingReview is { } review
                ? review with { FarmingAreaId = farmingAreaId, ScopeVersion = version } : null
        });
    }

    public async Task<ApiResponse<DashboardActivityPageDto>> GetRecentActivitiesAsync(
        Guid? farmingAreaId, string category, int limit, string? cursor, CancellationToken ct = default,
        string range = "all", string? search = null)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var feed = new DashboardActivities(_uow, areas, DateTime.UtcNow);
        var page = await feed.ReadAsync(farmingAreaId, category, limit, cursor, ct, range, search);
        return ApiResponse<DashboardActivityPageDto>.Ok(page with { ScopeVersion = ScopeVersion(farmingAreaId, areas) });
    }

    public async Task<ApiResponse<DashboardActivityDetailDto>> GetActivityDetailAsync(
        Guid? farmingAreaId, string category, Guid eventId, CancellationToken ct = default)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var feed = new DashboardActivities(_uow, areas, DateTime.UtcNow);
        var detail = await feed.DetailAsync(farmingAreaId, category, eventId, ct);
        return ApiResponse<DashboardActivityDetailDto>.Ok(detail with { ScopeVersion = ScopeVersion(farmingAreaId, areas) });
    }

    public async Task<ApiResponse<ProductionKpisDto>> GetProductionKpisAsync(
        Guid? farmingAreaId, DateTimeOffset? periodStartUtc, DateTimeOffset? periodEndUtc,
        Guid? crabLotId, CancellationToken ct = default)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var kpis = new DashboardProductionKpis(_uow, areas, DateTime.UtcNow);
        var result = await kpis.ReadAsync(farmingAreaId, crabLotId,
            periodStartUtc?.UtcDateTime, periodEndUtc?.UtcDateTime, ct);
        return ApiResponse<ProductionKpisDto>.Ok(result with { ScopeVersion = ScopeVersion(farmingAreaId, areas) });
    }

    public async Task<ApiResponse<KpiDetailPageDto>> GetKpiDetailsAsync(
        Guid? farmingAreaId, DateTimeOffset? periodStartUtc, DateTimeOffset? periodEndUtc,
        Guid? crabLotId, KpiDetailFilter filter, CancellationToken ct = default)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var kpis = new DashboardProductionKpis(_uow, areas, DateTime.UtcNow);
        var result = await kpis.DetailsAsync(farmingAreaId, crabLotId, periodStartUtc?.UtcDateTime,
            periodEndUtc?.UtcDateTime, filter, ct);
        return ApiResponse<KpiDetailPageDto>.Ok(result with { ScopeVersion = ScopeVersion(farmingAreaId, areas) });
    }

    public async Task<ApiResponse<DashboardCardPageDto>> GetCardAsync(
        string card, Guid? farmingAreaId, int page, CancellationToken ct = default, string? state = null,
        DashboardCardFilters? filters = null)
    {
        var areaIds = await AdminSelectionAsync(farmingAreaId, ct);
        var cards = new DashboardCards(_uow, areaIds, DateTime.UtcNow);
        var pageData = await cards.PageAsync(card, page, ct, state, filters);
        return ApiResponse<DashboardCardPageDto>.Ok(pageData with
            { FarmingAreaId = farmingAreaId, ScopeVersion = ScopeVersion(farmingAreaId, areaIds) });
    }

    public async Task<ApiResponse<ProductionTodayPageDto>> GetProductionTodayAsync(
        Guid? farmingAreaId, ProductionTodayFilter filter, CancellationToken ct = default)
    {
        var allowed = await AdminSelectionAsync(null, ct);
        if (farmingAreaId == Guid.Empty) throw AppException.BadRequest("Khu nuôi không hợp lệ.");
        if (farmingAreaId is Guid id && !allowed.Contains(id)) throw AppException.Forbidden();
        HashSet<Guid> selected = farmingAreaId is Guid area ? [area] : allowed;
        var cards = new DashboardCards(_uow, selected, DateTime.UtcNow);
        var page = await cards.ProductionTodayAsync(farmingAreaId, allowed, filter, ct);
        return ApiResponse<ProductionTodayPageDto>.Ok(page with { ScopeVersion = ScopeVersion(farmingAreaId, selected) });
    }

    public async Task<ApiResponse<ProductionTrendsDto>> GetProductionTrendsAsync(
        Guid? farmingAreaId, string range, CancellationToken ct = default)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var trends = new DashboardProductionTrends(_uow, areas, DateTime.UtcNow);
        var result = await trends.ReadAsync(farmingAreaId, range, ct);
        return ApiResponse<ProductionTrendsDto>.Ok(result with { ScopeVersion = ScopeVersion(farmingAreaId, areas) });
    }

    public async Task<ApiResponse<ProductionDetailPageDto>> GetProductionDetailsAsync(
        Guid? farmingAreaId, ProductionDetailFilter filter, CancellationToken ct = default)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var trends = new DashboardProductionTrends(_uow, areas, DateTime.UtcNow);
        var page = await trends.DetailsAsync(farmingAreaId, filter, ct);
        return ApiResponse<ProductionDetailPageDto>.Ok(page with { ScopeVersion = ScopeVersion(farmingAreaId, areas) });
    }

    public async Task<ApiResponse<DashboardAreaStatusPageDto>> GetAreaStatusAsync(
        Guid? farmingAreaId, int page, int pageSize, CancellationToken ct = default)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var status = new DashboardAreaStatus(_uow, areas, DateTime.UtcNow);
        var pageData = await status.ReadAsync(farmingAreaId, page, pageSize, ct);
        return ApiResponse<DashboardAreaStatusPageDto>.Ok(pageData with
            { FarmingAreaId = farmingAreaId, ScopeVersion = ScopeVersion(farmingAreaId, areas) });
    }

    public async Task<ApiResponse<DashboardAreaStatusDetailDto>> GetAreaStatusDetailAsync(
        Guid areaId, Guid? rowId = null, CancellationToken ct = default)
    {
        var allowed = await AdminSelectionAsync(null, ct);
        var status = new DashboardAreaStatus(_uow, allowed, DateTime.UtcNow);
        var detail = await status.DetailAsync(areaId, rowId, ct);
        return ApiResponse<DashboardAreaStatusDetailDto>.Ok(detail with
        {
            ScopeVersion = ScopeVersion(areaId, allowed), AllAreasScopeVersion = ScopeVersion(null, allowed)
        });
    }

    public async Task<ApiResponse<MoltingReviewPageDto>> GetMoltingReviewsAsync(
        Guid? farmingAreaId, int page, int pageSize, CancellationToken ct = default,
        string status = "pending", Guid? rowId = null)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var reviews = new DashboardMoltingReviews(_uow, areas, DateTime.UtcNow);
        if (rowId.HasValue && !farmingAreaId.HasValue)
            throw AppException.BadRequest("Vui lòng chọn khu nuôi trước khi lọc dãy.");
        var pageData = await reviews.ReadAsync(page, pageSize, ct, status: status, rowId: rowId);
        return ApiResponse<MoltingReviewPageDto>.Ok(pageData with
            { FarmingAreaId = farmingAreaId, ScopeVersion = ScopeVersion(farmingAreaId, areas) });
    }

    public async Task<ApiResponse<MoltingReviewDetailDto>> GetMoltingReviewAsync(
        Guid alertId, Guid? farmingAreaId, CancellationToken ct = default)
    {
        var areas = await AdminSelectionAsync(farmingAreaId, ct);
        var reviews = new DashboardMoltingReviews(_uow, areas, DateTime.UtcNow);
        var detail = await reviews.DetailAsync(alertId, farmingAreaId, ScopeVersion(farmingAreaId, areas), ct);
        return ApiResponse<MoltingReviewDetailDto>.Ok(detail);
    }

    public async Task<ApiResponse<DashboardMetricsDto>> GetMetricsAsync(
        Guid? farmingAreaId = null, CancellationToken ct = default)
    {
        var scope = await ResolveScopeAsync(farmingAreaId, ct);
        var devices = FarmDeviceInventory.Counts(await new FarmDeviceInventory(_uow, scope.AreaIds, DateTime.UtcNow).ReadAsync(ct));
        var boxes = scope.Boxes;
        var sensors = scope.Sensors;
        var activeAlerts = await FilterAlertsAsync(scope, ct);

        int? deviceScore = devices.IotOnlinePercentage is double percent ? (int)Math.Round(percent) : null;

        var occupied = boxes.Count(b => b.IsOccupied
            || !string.Equals(b.Status, BoxStatuses.Empty, StringComparison.OrdinalIgnoreCase));
        var healthyBoxes = boxes.Count(b =>
            string.Equals(b.Status, BoxStatuses.Active, StringComparison.OrdinalIgnoreCase)
            || string.Equals(b.Status, BoxStatuses.Molting, StringComparison.OrdinalIgnoreCase));
        int? crabScore = occupied == 0
            ? null
            : (int)Math.Round(healthyBoxes * 100.0 / Math.Max(occupied, 1));

        var quarantine = boxes.Count(b =>
            string.Equals(b.Status, BoxStatuses.Quarantine, StringComparison.OrdinalIgnoreCase));
        if (crabScore.HasValue)
            crabScore = Math.Clamp(crabScore.Value - quarantine * 5
                - activeAlerts.Count(a => a.Severity == AlertSeverity.Critical) * 8, 0, 100);

        var activeSensors = sensors.Count(s => s.IsActive);
        var staleCutoff = DateTime.UtcNow.AddHours(-2);
        var freshSensors = sensors.Count(s => s.IsActive && s.LastSeenAt != null && s.LastSeenAt > staleCutoff);
        int? waterScore = activeSensors == 0
            ? null
            : (int)Math.Round(freshSensors * 100.0 / activeSensors);
        if (waterScore.HasValue)
            waterScore = Math.Clamp(waterScore.Value
                - activeAlerts.Count(a => a.Severity >= AlertSeverity.Warning) * 4, 0, 100);

        var components = new[] { waterScore, crabScore, deviceScore }
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .ToArray();
        int? score = components.Length == 0
            ? null
            : Math.Clamp((int)Math.Round(components.Average()), 0, 100);

        var (level, label) = score switch
        {
            >= 85 => ("excellent", "Excellent"),
            >= 70 => ("good", "Good"),
            >= 50 => ("warning", "Warning"),
            not null => ("danger", "Critical"),
            _ => ("no_data", "No data")
        };

        var areaLabel = farmingAreaId.HasValue ? "khu đang chọn" : "trang trại";
        var explanation = score is null
            ? $"Chưa có dữ liệu thiết bị, cảm biến hoặc cua cho {areaLabel}."
            : activeAlerts.Count > 0
            ? $"Có {activeAlerts.Count} cảnh báo đang mở trên {areaLabel}; điểm thiết bị {deviceScore}%, nước {waterScore}%, cua {crabScore}%."
            : $"Điểm theo dõi vận hành {areaLabel}: độ phủ sensor mới {waterScore}%, cua {crabScore}%, thiết bị {deviceScore}%. Không thay thế kết quả đo chất lượng nước.";

        return ApiResponse<DashboardMetricsDto>.Ok(new DashboardMetricsDto(
            score,
            level,
            label,
            DeltaVsYesterday: null,
            DateTime.UtcNow,
            waterScore,
            crabScore,
            deviceScore,
            explanation));
    }

    public async Task<ApiResponse<List<AiRecommendationDto>>> GetRecommendationsAsync(
        Guid? farmingAreaId = null, CancellationToken ct = default)
    {
        var list = new List<AiRecommendationDto>();
        var scope = await ResolveScopeAsync(farmingAreaId, ct);
        var boxes = scope.Boxes;
        var alerts = await FilterAlertsAsync(scope, ct);

        foreach (var box in boxes.Where(b =>
                     string.Equals(b.Status, BoxStatuses.Molting, StringComparison.OrdinalIgnoreCase)).Take(5))
        {
            list.Add(new AiRecommendationDto(
                Id: box.Id.ToString(),
                Type: "harvest",
                Title: $"Thu hoạch box {box.Code}",
                Description: $"Box {box.Code} đang ở trạng thái lột — nên kiểm tra cửa sổ softshell và thu hoạch khi đạt.",
                TargetBoxOrArea: box.Code,
                ConfidencePercentage: null,
                Priority: "high",
                Reason: "Box status = molting",
                OptimalTimeframe: "Trong 6 giờ",
                ExpectedImpact: "Tăng tỷ lệ cua lột loại A",
                HasActiveRecommendation: true));
        }

        foreach (var alert in alerts.Where(a => a.Severity >= AlertSeverity.Warning).Take(3))
        {
            list.Add(new AiRecommendationDto(
                Id: alert.Id.ToString(),
                Type: alert.Severity == AlertSeverity.Critical ? "waterTreatment" : "inspect",
                Title: alert.Severity == AlertSeverity.Critical ? "Xử lý cảnh báo nghiêm trọng" : "Kiểm tra cảnh báo",
                Description: string.IsNullOrWhiteSpace(alert.Message)
                    ? "Cần kiểm tra thông số môi trường / thiết bị."
                    : alert.Message,
                TargetBoxOrArea: farmingAreaId.HasValue ? "Khu đang chọn" : "Trang trại",
                ConfidencePercentage: null,
                Priority: alert.Severity == AlertSeverity.Critical ? "high" : "medium",
                Reason: $"Cảnh báo {alert.Severity}",
                OptimalTimeframe: "Ngay khi có thể",
                ExpectedImpact: "Ổn định chất lượng nước / thiết bị",
                HasActiveRecommendation: true));
        }

        if (list.Count == 0)
        {
            list.Add(new AiRecommendationDto(
                Id: "none",
                Type: "observe",
                Title: "Chưa có khuyến nghị theo quy tắc",
                Description: "Không có đủ tín hiệu để sinh khuyến nghị; tiếp tục theo dõi dữ liệu vận hành.",
                TargetBoxOrArea: farmingAreaId.HasValue ? "Khu đang chọn" : "Toàn trang trại",
                ConfidencePercentage: null,
                Priority: "low",
                Reason: "NoDataOrNoRuleMatch",
                OptimalTimeframe: "Duy trì giám sát",
                ExpectedImpact: "Ổn định vận hành",
                HasActiveRecommendation: false));
        }

        return ApiResponse<List<AiRecommendationDto>>.Ok(list);
    }

    private async Task<List<Domain.Entities.Alert>> FilterAlertsAsync(AreaScope scope, CancellationToken ct)
    {
        var alerts = (await _uow.Alerts.FindAsync(a => a.Status == AlertStatus.Active, ct)).ToList();
        if (!scope.IsFiltered) return alerts;
        return alerts
            .Where(a => a.SensorId is Guid sid && scope.SensorIds.Contains(sid))
            .ToList();
    }

    private async Task<AreaScope> ResolveScopeAsync(Guid? farmingAreaId, CancellationToken ct)
    {
        var allowed = await _areas.SelectionAsync(farmingAreaId, ct);
        if (allowed is null)
        {
            var allBoxes = (await _uow.Boxes.GetAllAsync(ct)).ToList();
            var allSensors = (await _uow.Sensors.GetAllAsync(ct)).ToList();
            return AreaScope.Unfiltered(allBoxes, allSensors);
        }

        var rowIds = (await _uow.FarmingRows.GetAllAsync(ct))
            .Where(row => allowed.Contains(row.FarmingAreaId))
            .Select(row => row.Id)
            .ToHashSet();
        var boxes = (await _uow.Boxes.GetAllAsync(ct))
            .Where(box => rowIds.Contains(box.FarmingRowId))
            .ToList();
        var boxIds = boxes.Select(box => box.Id).ToHashSet();

        var waterSystemIds = (await _uow.WaterSystems.GetAllAsync(ct))
            .Where(system => system.FarmingAreaId is Guid areaId && allowed.Contains(areaId))
            .Select(system => system.Id)
            .ToHashSet();
        var sensors = (await _uow.Sensors.GetAllAsync(ct))
            .Where(sensor => sensor.WaterSystemId is Guid systemId && waterSystemIds.Contains(systemId))
            .ToList();
        var sensorIds = sensors.Select(sensor => sensor.Id).ToHashSet();
        return new AreaScope(true, boxes, boxIds, sensors, sensorIds, allowed);
    }

    private sealed class AreaScope
    {
        public bool IsFiltered { get; }
        public List<Domain.Entities.Box> Boxes { get; }
        public HashSet<Guid> BoxIds { get; }
        public List<Domain.Entities.Sensor> Sensors { get; }
        public HashSet<Guid> SensorIds { get; }
        public HashSet<Guid>? AreaIds { get; }

        public AreaScope(
            bool isFiltered,
            List<Domain.Entities.Box> boxes,
            HashSet<Guid> boxIds,
            List<Domain.Entities.Sensor> sensors,
            HashSet<Guid> sensorIds,
            HashSet<Guid>? areaIds = null)
        {
            IsFiltered = isFiltered;
            Boxes = boxes;
            BoxIds = boxIds;
            Sensors = sensors;
            SensorIds = sensorIds;
            AreaIds = areaIds;
        }

        public static AreaScope Unfiltered(
            List<Domain.Entities.Box> boxes,
            List<Domain.Entities.Sensor> sensors) =>
            new(false, boxes, boxes.Select(b => b.Id).ToHashSet(),
                sensors, sensors.Select(s => s.Id).ToHashSet());
    }
    private static bool IsLiving(CrabStatus status) =>
        status is CrabStatus.Alive
            or CrabStatus.Molting
            or CrabStatus.Quarantined;

    private static bool IsInPeriod(
        DateTime eventAtUtc,
        DateTime? periodStartUtc,
        DateTime? periodEndUtc,
        DateTime asOfUtc) =>
        eventAtUtc <= asOfUtc
        && (periodStartUtc is null || eventAtUtc >= periodStartUtc.Value)
        && (periodEndUtc is null || eventAtUtc < periodEndUtc.Value);
}
