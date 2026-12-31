using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.DTOs.Ops;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize(Roles = AppRoles.FarmPortal)]
[Tags("31. Dashboard")]
[Produces("application/json")]
public class DashboardController : ControllerBase
{
    private readonly IDashboardService _dashboard;

    public DashboardController(IDashboardService dashboard) => _dashboard = dashboard;

    [HttpGet("area-scope")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<DashboardAreaScopeDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> AreaScope(CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetAreaScopeAsync(ct), ct);

    [HttpGet("crab-lots")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<DashboardLotOptionsDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> CrabLots([FromQuery] Guid? farmingAreaId = null, CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetLotOptionsAsync(farmingAreaId, ct), ct);

    /// <summary>Newest authorized farm activities. Use nextCursor to continue with the same scope and filter.</summary>
    [HttpGet("recent-activities")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<DashboardActivityPageDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> RecentActivities([FromQuery] Guid? farmingAreaId = null,
        [FromQuery] string category = "all", [FromQuery] int limit = 5,
        [FromQuery] string? cursor = null, CancellationToken ct = default,
        [FromQuery] string range = "all", [FromQuery] string? search = null)
        => ReadAsync(() => _dashboard.GetRecentActivitiesAsync(farmingAreaId, category, limit, cursor, ct, range, search), ct);

    [HttpGet("recent-activities/{category}/{eventId:guid}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<DashboardActivityDetailDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> ActivityDetail(string category, Guid eventId,
        [FromQuery] Guid? farmingAreaId = null, CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetActivityDetailAsync(farmingAreaId, category, eventId, ct), ct);

    [HttpGet("cards/{card}/{itemId:guid}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public Task<IActionResult> InventoryDetail(string card, Guid itemId, [FromQuery] Guid? farmingAreaId = null,
        CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetInventoryDetailAsync(card, itemId, farmingAreaId, ct), ct);

    [HttpGet("cards/{card}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public Task<IActionResult> Card(string card, [FromQuery] Guid? farmingAreaId = null,
        [FromQuery] int page = 1, CancellationToken ct = default, [FromQuery] string? state = null,
        [FromQuery] DashboardCardFilters? filters = null)
        => ReadAsync(() => _dashboard.GetCardAsync(card, farmingAreaId, page, ct, state, filters), ct);

    [HttpGet("production-today/details")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public Task<IActionResult> ProductionToday([FromQuery] string category,
        [FromQuery] Guid? farmingAreaId = null, [FromQuery] Guid? crabLotId = null,
        [FromQuery] string? search = null, [FromQuery] string status = "all",
        [FromQuery] string? source = null, [FromQuery] string? cause = null,
        [FromQuery] Guid? voucherId = null, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10, CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetProductionTodayAsync(farmingAreaId,
            new(category, crabLotId, search, status, source, cause, voucherId, page, pageSize), ct), ct);

    /// <summary>Production by Vietnam calendar day (7d, 30d) or month (12m), including the current period.</summary>
    [HttpGet("production-trends")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<ProductionTrendsDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> ProductionTrends([FromQuery] Guid? farmingAreaId = null,
        [FromQuery] string range = "30d", CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetProductionTrendsAsync(farmingAreaId, range, ct), ct);

    /// <summary>Omit date for the entire range. Monthly points use the first day of the month.</summary>
    [HttpGet("production-trends/details")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<ProductionDetailPageDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> ProductionDetails([FromQuery] Guid? farmingAreaId = null,
        [FromQuery] string range = "30d", [FromQuery] DateOnly? date = null,
        [FromQuery] string category = "all", [FromQuery] string? search = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetProductionDetailsAsync(farmingAreaId,
            new(range, date, category, search, page, pageSize), ct), ct);

    /// <summary>Assigned areas, or rows of one authorized area. Totals cover every page.</summary>
    [HttpGet("area-status")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<DashboardAreaStatusPageDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> AreaStatus([FromQuery] Guid? farmingAreaId = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 6, CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetAreaStatusAsync(farmingAreaId, page, pageSize, ct), ct);

    [HttpGet("area-status/{areaId:guid}")]
    [HttpGet("area-status/{areaId:guid}/rows/{rowId:guid}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<DashboardAreaStatusDetailDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> AreaStatusDetail([FromRoute] Guid areaId, [FromRoute] Guid? rowId = null,
        CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetAreaStatusDetailAsync(areaId, rowId, ct), ct);

    /// <summary>Scoped molting reviews by queue or Vietnam calendar day.</summary>
    [HttpGet("molting-reviews")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<MoltingReviewPageDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> MoltingReviews([FromQuery] Guid? farmingAreaId = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default,
        [FromQuery] string status = "pending", [FromQuery] Guid? rowId = null)
        => ReadAsync(() => _dashboard.GetMoltingReviewsAsync(farmingAreaId, page, pageSize, ct, status, rowId), ct);

    [HttpGet("molting-reviews/{alertId:guid}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<MoltingReviewDetailDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> MoltingReview(Guid alertId, [FromQuery] Guid? farmingAreaId = null,
        CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetMoltingReviewAsync(alertId, farmingAreaId, ct), ct);

    /// <summary>Farm Administrator KPIs for all time or a Vietnam calendar week or month.</summary>
    [HttpGet("production-kpis")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<ProductionKpisDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> ProductionKpis(
        [FromQuery] Guid? farmingAreaId = null, [FromQuery] DateTimeOffset? periodStartUtc = null,
        [FromQuery] DateTimeOffset? periodEndUtc = null, [FromQuery] Guid? crabLotId = null,
        CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetProductionKpisAsync(farmingAreaId, periodStartUtc, periodEndUtc, crabLotId, ct), ct);

    [HttpGet("production-kpis/details")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    [ProducesResponseType(typeof(ApiResponse<KpiDetailPageDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> KpiDetails([FromQuery] string metric,
        [FromQuery] Guid? farmingAreaId = null, [FromQuery] DateTimeOffset? periodStartUtc = null,
        [FromQuery] DateTimeOffset? periodEndUtc = null, [FromQuery] Guid? crabLotId = null,
        [FromQuery] string period = "current", [FromQuery] string status = "all", [FromQuery] string? search = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetKpiDetailsAsync(farmingAreaId, periodStartUtc, periodEndUtc, crabLotId,
            new(metric, period, status, search, page, pageSize), ct), ct);

    /// <summary>[READ] Overview totals; optional area and lot scope KPI Summary, period bounds filter its events.</summary>
    [HttpGet("overview")]
    [ProducesResponseType(typeof(ApiResponse<DashboardOverviewDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> Overview(
        [FromQuery] Guid? farmingAreaId = null,
        [FromQuery] DateTimeOffset? periodStartUtc = null,
        [FromQuery] DateTimeOffset? periodEndUtc = null,
        [FromQuery] Guid? crabLotId = null,
        CancellationToken ct = default,
        [FromQuery] bool includeKpi = true, [FromQuery] bool allowPartial = false)
        => ReadAsync(() => _dashboard.GetOverviewAsync(
            farmingAreaId,
            periodStartUtc,
            periodEndUtc,
            crabLotId,
            ct, includeKpi, allowPartial), ct);

    /// <summary>[READ] Farm health score metrics — optional farmingAreaId</summary>
    [HttpGet("metrics")]
    public Task<IActionResult> Metrics([FromQuery] Guid? farmingAreaId = null, CancellationToken ct = default)
        => ReadAsync(() => _dashboard.GetMetricsAsync(farmingAreaId, ct), ct);

    private async Task<IActionResult> ReadAsync<T>(Func<Task<T>> query, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            return Ok(await query());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
    }
}

[ApiController]
[Route("api/operations")]
[Authorize(Roles = AppRoles.FarmPortal)]
[Tags("34. Operations")]
[Produces("application/json")]
public class OperationsController : ControllerBase
{
    private readonly IOperationLogService _ops;
    private readonly IFarmOperationService _farmOps;
    private readonly IScheduledTaskService _scheduledTasks;
    private readonly ICurrentUserService _currentUser;

    public OperationsController(
        IOperationLogService ops,
        IFarmOperationService farmOps,
        IScheduledTaskService scheduledTasks,
        ICurrentUserService currentUser)
    {
        _ops = ops;
        _farmOps = farmOps;
        _scheduledTasks = scheduledTasks;
        _currentUser = currentUser;
    }

    /// <summary>[READ] Today's operational tasks for Home</summary>
    [HttpGet("today")]
    public async Task<IActionResult> Today([FromQuery] Guid? farmingAreaId = null, CancellationToken ct = default)
        => Ok(await _ops.GetTodayTasksAsync(farmingAreaId, ct));

    /// <summary>[READ] Recent activity feed</summary>
    [HttpGet("recent")]
    public async Task<IActionResult> Recent(
        [FromQuery] int limit = 20,
        [FromQuery] Guid? farmingAreaId = null,
        CancellationToken ct = default)
        => Ok(await _ops.GetRecentAsync(limit, farmingAreaId, ct));

    /// <summary>[READ] Feeding history grouped by day and crab appetite.</summary>
    [HttpGet("feeding-history")]
    public async Task<IActionResult> FeedingHistory(
        [FromQuery] int days = 7, CancellationToken ct = default)
        => Ok(await _farmOps.GetFeedingHistoryAsync(days, ct));

    /// <summary>[READ] All farm operations, paginated (operation history)</summary>
    [HttpGet]
    public async Task<IActionResult> ListAll(
        [FromQuery] int page = 1,
        [FromQuery] int limit = 50,
        [FromQuery] string? type = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
        => Ok(await _farmOps.ListAllAsync(page, limit, type, startDate, endDate, ct));

    /// <summary>[READ] Farm operations for a box (Mobile notes/tasks)</summary>
    [HttpGet("box/{boxId:guid}")]
    public async Task<IActionResult> ByBox(
        Guid boxId,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 50,
        [FromQuery] string? type = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
        => Ok(await _farmOps.ListByBoxAsync(boxId, page, limit, type, startDate, endDate, ct));

    /// <summary>[READ] Phiếu chăm sóc của một con cua — lịch sử ăn (Mobile)</summary>
    [HttpGet("crab/{crabId:guid}")]
    public async Task<IActionResult> ByCrab(
        Guid crabId,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 50,
        [FromQuery] string? type = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        CancellationToken ct = default)
        => Ok(await _farmOps.ListByCrabAsync(crabId, page, limit, type, startDate, endDate, ct));

    /// <summary>
    /// [READ] Tab "Ăn &amp; Vận động" của một con cua: KPI, trend mức ăn / vận động,
    /// lịch sử cho ăn phân trang. Mặc định 7 ngày gần nhất.
    /// </summary>
    [HttpGet("crab/{crabId:guid}/feeding-activity")]
    public async Task<IActionResult> CrabFeedingActivity(
        Guid crabId,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 10,
        CancellationToken ct = default)
        => Ok(await _farmOps.GetCrabFeedingActivityAsync(crabId, from, to, page, limit, ct));

    /// <summary>[CREATE] Create farm operation / note / task</summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> Create(
        [FromBody] CreateFarmOperationRequest req, CancellationToken ct = default)
        => Ok(await _farmOps.CreateAsync(req, ct));

    /// <summary>[CREATE] Alias used by some Mobile clients</summary>
    [HttpPost("create")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> CreateAlias(
        [FromBody] CreateFarmOperationRequest req, CancellationToken ct = default)
        => Ok(await _farmOps.CreateAsync(req, ct));

    /// <summary>[UPDATE] Update farm operation (within 24h)</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> Update(
        Guid id, [FromBody] UpdateFarmOperationRequest req, CancellationToken ct = default)
        => Ok(await _farmOps.UpdateAsync(id, req, ct));

    /// <summary>[CREATE] Upload operation photo (returns media URL)</summary>
    [HttpPost("photo")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> UploadPhoto(
        IFormFile file,
        [FromForm] Guid? boxId = null,
        [FromForm] Guid? crabId = null,
        [FromForm] Guid? operationId = null,
        [FromForm] string? relatedEntityType = null,
        [FromForm] Guid? relatedEntityId = null,
        [FromForm] string? photoKind = null,
        [FromServices] IMediaService media = null!,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            return BadRequest(ApiResponse<object>.Fail("file is required."));

        var userId = OwnerId();

        await using var stream = file.OpenReadStream();
        var entityType = string.IsNullOrWhiteSpace(relatedEntityType) ? "FarmOperation" : relatedEntityType;
        var entityId = relatedEntityId ?? operationId;
        var kind = string.IsNullOrWhiteSpace(photoKind) ? "operation-photo" : photoKind.Trim();
        var meta = new CrabSenseBE.Application.DTOs.Media.MediaUploadMeta(
            Category: "image",
            BoxId: boxId,
            CrabId: crabId,
            DeviceId: null,
            RelatedEntityType: entityType,
            RelatedEntityId: entityId,
            Notes: kind,
            SharePublic: false);

        var uploaded = await media.UploadAsync(stream, file.FileName, file.ContentType, meta, userId, ct);
        var url = uploaded.Data is { } asset ? $"/api/media/{asset.Id:D}/content" : null;
        return Ok(ApiResponse<object>.Ok(new { url, mediaId = uploaded.Data?.Id }, "Uploaded."));
    }

    [HttpGet("scheduled-tasks")]
    public async Task<IActionResult> ScheduledTasks(
        [FromQuery] Guid? farmingAreaId = null, CancellationToken ct = default)
        => Ok(await _scheduledTasks.ListAsync(OwnerId(), farmingAreaId, ct));

    [HttpGet("scheduled-tasks/today")]
    public async Task<IActionResult> ScheduledTasksToday(
        [FromQuery] Guid? farmingAreaId = null, CancellationToken ct = default)
        => Ok(await _scheduledTasks.TodayAsync(OwnerId(), farmingAreaId, ct));

    [HttpPost("scheduled-tasks")]
    [Authorize(Roles = AppRoles.FarmWrite)]
    public async Task<IActionResult> CreateScheduledTask(
        [FromBody] CreateScheduledTaskRequest req, CancellationToken ct = default)
        => Ok(await _scheduledTasks.CreateAsync(OwnerId(), req, ct));

    [HttpPut("scheduled-tasks/{id:guid}")]
    [Authorize(Roles = AppRoles.FarmWrite)]
    public async Task<IActionResult> UpdateScheduledTask(
        Guid id, [FromBody] UpdateScheduledTaskRequest req, CancellationToken ct = default)
        => Ok(await _scheduledTasks.UpdateAsync(OwnerId(), id, req, ct));

    [HttpDelete("scheduled-tasks/{id:guid}")]
    [Authorize(Roles = AppRoles.FarmWrite)]
    public async Task<IActionResult> DeleteScheduledTask(Guid id, CancellationToken ct = default)
        => Ok(await _scheduledTasks.DeleteAsync(OwnerId(), id, ct));

    [HttpPost("scheduled-tasks/{id:guid}/toggle")]
    [Authorize(Roles = AppRoles.FarmWrite)]
    public async Task<IActionResult> ToggleScheduledTask(
        Guid id, [FromQuery] bool enabled = true, CancellationToken ct = default)
        => Ok(await _scheduledTasks.ToggleAsync(OwnerId(), id, enabled, ct));

    private Guid OwnerId()
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId == Guid.Empty)
            throw AppException.Unauthorized();
        return _currentUser.UserId;
    }
}
