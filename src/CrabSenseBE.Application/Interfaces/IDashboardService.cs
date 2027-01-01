using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;

namespace CrabSenseBE.Application.Interfaces;

public interface IDashboardService
{
    Task<ApiResponse<DashboardAreaScopeDto>> GetAreaScopeAsync(CancellationToken ct = default);
    Task<ApiResponse<DashboardAreaStatusDetailDto>> GetAreaStatusDetailAsync(
        Guid areaId, Guid? rowId = null, CancellationToken ct = default);
    Task<ApiResponse<DashboardLotOptionsDto>> GetLotOptionsAsync(Guid? farmingAreaId, CancellationToken ct = default);
    Task<ApiResponse<DashboardActivityPageDto>> GetRecentActivitiesAsync(
        Guid? farmingAreaId, string category, int limit, string? cursor, CancellationToken ct = default,
        string range = "all", string? search = null);
    Task<ApiResponse<DashboardActivityDetailDto>> GetActivityDetailAsync(
        Guid? farmingAreaId, string category, Guid eventId, CancellationToken ct = default);
    Task<ApiResponse<DashboardOverviewDto>> GetOverviewAsync(
        Guid? farmingAreaId = null,
        DateTimeOffset? periodStartUtc = null,
        DateTimeOffset? periodEndUtc = null,
        Guid? crabLotId = null,
        CancellationToken ct = default,
        bool includeKpi = true, bool allowPartial = false);
    Task<ApiResponse<ProductionKpisDto>> GetProductionKpisAsync(
        Guid? farmingAreaId, DateTimeOffset? periodStartUtc, DateTimeOffset? periodEndUtc,
        Guid? crabLotId, CancellationToken ct = default);
    Task<ApiResponse<KpiDetailPageDto>> GetKpiDetailsAsync(
        Guid? farmingAreaId, DateTimeOffset? periodStartUtc, DateTimeOffset? periodEndUtc,
        Guid? crabLotId, KpiDetailFilter filter, CancellationToken ct = default);
    Task<ApiResponse<InventoryDetailDto>> GetInventoryDetailAsync(
        string card, Guid itemId, Guid? farmingAreaId, CancellationToken ct = default);
    Task<ApiResponse<DashboardCardPageDto>> GetCardAsync(
        string card, Guid? farmingAreaId, int page, CancellationToken ct = default, string? state = null,
        DashboardCardFilters? filters = null);
    Task<ApiResponse<ProductionTodayPageDto>> GetProductionTodayAsync(
        Guid? farmingAreaId, ProductionTodayFilter filter, CancellationToken ct = default);
    Task<ApiResponse<ProductionTrendsDto>> GetProductionTrendsAsync(
        Guid? farmingAreaId, string range, CancellationToken ct = default);
    Task<ApiResponse<ProductionDetailPageDto>> GetProductionDetailsAsync(
        Guid? farmingAreaId, ProductionDetailFilter filter, CancellationToken ct = default);
    Task<ApiResponse<DashboardAreaStatusPageDto>> GetAreaStatusAsync(
        Guid? farmingAreaId, int page, int pageSize, CancellationToken ct = default);
    Task<ApiResponse<MoltingReviewPageDto>> GetMoltingReviewsAsync(
        Guid? farmingAreaId, int page, int pageSize, CancellationToken ct = default,
        string status = "pending", Guid? rowId = null);
    Task<ApiResponse<MoltingReviewDetailDto>> GetMoltingReviewAsync(
        Guid alertId, Guid? farmingAreaId, CancellationToken ct = default);
    Task<ApiResponse<DashboardMetricsDto>> GetMetricsAsync(Guid? farmingAreaId = null, CancellationToken ct = default);
    Task<ApiResponse<List<AiRecommendationDto>>> GetRecommendationsAsync(Guid? farmingAreaId = null, CancellationToken ct = default);
}

public interface IOperationLogService
{
    Task<ApiResponse<List<OperationTaskDto>>> GetTodayTasksAsync(Guid? farmingAreaId = null, CancellationToken ct = default);
    Task<ApiResponse<List<RecentActivityDto>>> GetRecentAsync(int limit = 20, Guid? farmingAreaId = null, CancellationToken ct = default);
}
