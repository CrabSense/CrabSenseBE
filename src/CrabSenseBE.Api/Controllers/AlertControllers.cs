using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/alerts")]
[Authorize]
[Tags("10. Alerts")]
[Produces("application/json")]
public class AlertsController : ControllerBase
{
    private readonly IAlertService _service;
    public AlertsController(IAlertService service) => _service = service;

    /// <summary>[READ] Cảnh báo vận hành của khu được phân công. Farm Administrator, Manager, Staff.</summary>
    [HttpGet]
    [Authorize(Roles = AppRoles.FarmPortal)]
    public async Task<IActionResult> GetAll(
        [FromQuery] bool? activeOnly = true,
        [FromQuery] Guid? farmingAreaId = null,
        [FromQuery] Guid? boxId = null,
        CancellationToken ct = default, [FromQuery] AlertWindow? window = null)
        => ScopeForCaller(window?.Requested == true
            ? await _service.QueryAsync(activeOnly == true, farmingAreaId, boxId, null, window, ct)
            : await _service.GetAlertsAsync(activeOnly, farmingAreaId, boxId, ct));

    /// <summary>[READ] Unread / active alert count (Mobile)</summary>
    [HttpGet("unread/count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct, [FromQuery] Guid? farmingAreaId = null)
        => Ok(await _service.GetUnreadCountAsync(ct, farmingAreaId));

    /// <summary>[READ] Lịch sử cảnh báo vận hành của khu được phân công.</summary>
    [HttpGet("history")]
    [Authorize(Roles = AppRoles.FarmPortal)]
    public async Task<IActionResult> History(
        [FromQuery] int days = 30,
        [FromQuery] Guid? farmingAreaId = null,
        CancellationToken ct = default, [FromQuery] AlertWindow? window = null)
        => ScopeForCaller(window?.Requested == true
            ? await _service.QueryAsync(false, farmingAreaId, null, days, window, ct)
            : await _service.GetHistoryAsync(days, farmingAreaId, ct));

    /// <summary>[READ] Alert by id</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var alert = await _service.GetByIdAsync(id, ct);
        if (IsSystemAdmin && alert.Data is not null && !IsTechnicalAlert(alert.Data))
            return Forbid();
        return Ok(alert);
    }

    /// <summary>[UPDATE] Acknowledge alert</summary>
    [HttpPatch("{id:guid}/acknowledge")]
    [Authorize(Roles = AppRoles.FarmWrite)]
    public Task<IActionResult> Acknowledge(Guid id, [FromBody] AcknowledgeAlertRequest? req, CancellationToken ct = default)
        => AcknowledgeCore(id, req, ct);

    /// <summary>[UPDATE] Acknowledge alias for Mobile clients using POST</summary>
    [HttpPost("{id:guid}/acknowledge")]
    [Authorize(Roles = AppRoles.FarmWrite)]
    public Task<IActionResult> AcknowledgePost(Guid id, [FromBody] AcknowledgeAlertRequest? req, CancellationToken ct = default)
        => AcknowledgeCore(id, req, ct);

    /// <summary>[UPDATE] Bắt đầu xử lý cảnh báo vận hành. Manager giám sát, Staff thực hiện.</summary>
    [HttpPost("{id:guid}/process")]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    public async Task<IActionResult> StartProcessing(
        Guid id, [FromBody] StartProcessingRequest? req, CancellationToken ct)
        => Ok(await _service.StartProcessingAsync(id, req, ct));

    /// <summary>[UPDATE] Resolve alert vận hành. Manager giám sát, Staff thực hiện.</summary>
    [HttpPatch("{id:guid}/resolve")]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    public async Task<IActionResult> Resolve(
        Guid id, [FromBody] ResolveAlertRequest? req, CancellationToken ct)
        => Ok(await _service.ResolveAsync(id, req, ct));

    /// <summary>[UPDATE] Resolve / dismiss alias (POST)</summary>
    [HttpPost("{id:guid}/resolve")]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    public async Task<IActionResult> ResolvePost(
        Guid id, [FromBody] ResolveAlertRequest? req, CancellationToken ct)
        => Ok(await _service.ResolveAsync(id, req, ct));

    /// <summary>[ACTION] Quét thiết bị mất kết nối — cấu hình kỹ thuật, System Administrator.</summary>
    [HttpPost("check-disconnects")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> CheckDisconnects([FromQuery] int timeoutMinutes = 15, CancellationToken ct = default)
        => Ok(await _service.CheckDisconnectsAsync(timeoutMinutes, ct));

    private async Task<IActionResult> AcknowledgeCore(
        Guid id, AcknowledgeAlertRequest? req, CancellationToken ct)
    {
        var existing = await _service.GetByIdAsync(id, ct);
        if (IsSystemAdmin && (existing.Data is null || !IsTechnicalAlert(existing.Data)))
            return Forbid();
        return Ok(await _service.AcknowledgeAsync(id, req ?? new AcknowledgeAlertRequest(null), ct));
    }

    private IActionResult ScopeForCaller(ApiResponse<IEnumerable<AlertDto>> response)
    {
        if (!IsSystemAdmin || response.Data is null)
            return Ok(response);
        return Ok(ApiResponse<IEnumerable<AlertDto>>.Ok(
            response.Data.Where(IsTechnicalAlert), response.Message));
    }

    private bool IsSystemAdmin =>
        User.IsInRole(AppRoles.SystemAdministrator);

    private static bool IsTechnicalAlert(AlertDto alert) =>
        alert.Category is "Device" or "System" or "AI";
}

[ApiController]
[Route("api/alert-thresholds")]
[Authorize(Roles = AppRoles.FarmPortal)]
[Tags("10. Alerts")]
[Produces("application/json")]
public class AlertThresholdsController : ControllerBase
{
    private readonly IAlertService _service;
    public AlertThresholdsController(IAlertService service) => _service = service;

    /// <summary>[READ] Ngưỡng môi trường — role trại. System Administrator không xem.</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
        => Ok(await _service.GetThresholdsAsync(ct));

    /// <summary>[CREATE] Create alert threshold — Farm Administrator.</summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Create([FromBody] CreateAlertThresholdRequest req, CancellationToken ct)
        => Ok(await _service.CreateThresholdAsync(req, ct));

    /// <summary>[UPDATE] Update alert threshold — Farm Administrator.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateAlertThresholdRequest req, CancellationToken ct)
        => Ok(await _service.UpdateThresholdAsync(id, req, ct));

    /// <summary>[DELETE] Delete alert threshold — Farm Administrator.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => Ok(await _service.DeleteThresholdAsync(id, ct));
}

[ApiController]
[Route("api/notifications")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize]
[Tags("11. Notifications")]
[Produces("application/json")]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _service;
    private readonly ICurrentUserService _currentUser;
    public NotificationsController(INotificationService service, ICurrentUserService currentUser)
    {
        _service = service;
        _currentUser = currentUser;
    }

    /// <summary>[READ] Notifications by user</summary>
    [HttpGet("user/{userId:guid}")]
    public async Task<IActionResult> GetByUser(
        Guid userId,
        [FromQuery] bool unreadOnly = false,
        [FromQuery] bool includeMolting = false,
        CancellationToken ct = default)
    {
        // Only self (or a system administrator) may read a user's notifications.
        if (userId != _currentUser.UserId && !User.IsInRole(AppRoles.SystemAdministrator))
            return Forbid();
        return Ok(await _service.GetByUserAsync(userId, unreadOnly, ct, includeMolting));
    }

    /// <summary>[READ] Notifications of the current user (Notification Center)</summary>
    [HttpGet("me")]
    public async Task<IActionResult> GetMine(
        [FromQuery] bool unreadOnly = false,
        [FromQuery] bool includeMolting = false,
        CancellationToken ct = default,
        [FromQuery] bool activeMoltingOnly = false, [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null, [FromQuery] bool oldestFirst = false,
        [FromQuery] Guid? farmingAreaId = null)
        => Ok(page.HasValue || pageSize.HasValue || oldestFirst
            ? await _service.GetPageAsync(_currentUser.UserId, unreadOnly, includeMolting, activeMoltingOnly,
                page ?? 1, pageSize ?? 50, oldestFirst, ct, farmingAreaId)
            : await _service.GetByUserAsync(_currentUser.UserId, unreadOnly, ct, includeMolting, activeMoltingOnly, farmingAreaId));

    /// <summary>[READ] Unread notification count of the current user</summary>
    [HttpGet("unread/count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct, [FromQuery] Guid? farmingAreaId = null)
        => Ok(await _service.GetUnreadCountAsync(_currentUser.UserId, ct, farmingAreaId));

    /// <summary>[UPDATE] Mark every notification of the current user as read</summary>
    [HttpPatch("read-all")]
    public async Task<IActionResult> MarkAllRead(
        [FromQuery] bool includeMolting = false, CancellationToken ct = default,
        [FromQuery] Guid? farmingAreaId = null)
        => Ok(await _service.MarkAllReadAsync(_currentUser.UserId, ct, includeMolting, farmingAreaId));

    /// <summary>[UPDATE] Mark notification as read (chỉ notification của chính mình hoặc SystemAdmin)</summary>
    [HttpPatch("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(
        Guid id, [FromQuery] bool includeMolting = false, CancellationToken ct = default,
        [FromQuery] Guid? farmingAreaId = null)
        => Ok(await _service.MarkReadAsync(
            id, _currentUser.UserId,
            User.IsInRole(AppRoles.SystemAdministrator), ct, includeMolting, farmingAreaId));

    /// <summary>[UPDATE] Manager rejects an AI molting alert as a false positive.</summary>
    [HttpPost("{id:guid}/reject-molting")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> RejectMolting(
        Guid id,
        [FromBody] RejectMoltingNotificationRequest req,
        CancellationToken ct = default)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId == Guid.Empty)
            throw AppException.Unauthorized();
        return Ok(await _service.RejectMoltingAsync(
            id, req.CrabId, _currentUser.UserId, ct));
    }

    [HttpPost("{id:guid}/confirm-molting")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ConfirmMolting(
        Guid id,
        [FromBody] ConfirmMoltingNotificationRequest req,
        CancellationToken ct = default)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId == Guid.Empty)
            throw AppException.Unauthorized();
        return Ok(await _service.ConfirmMoltingAsync(id, req, _currentUser.UserId, ct));
    }

    /// <summary>[READ] Notification channels (Telegram/Zalo/...) — admin only (ConfigJson chứa token)</summary>
    [HttpGet("channels")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> GetChannels(CancellationToken ct)
        => Ok(await _service.GetChannelsAsync(ct));

    /// <summary>[READ] Channel by id — admin only</summary>
    [HttpGet("channels/{id:guid}")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> GetChannel(Guid id, CancellationToken ct)
        => Ok(await _service.GetChannelAsync(id, ct));

    /// <summary>[CREATE] Add notification channel</summary>
    [HttpPost("channels")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> CreateChannel([FromBody] CreateNotificationChannelRequest req, CancellationToken ct)
        => Ok(await _service.CreateChannelAsync(req, ct));

    /// <summary>[UPDATE] Enable/disable + configure channel (Telegram/Zalo/...)</summary>
    [HttpPut("channels/{id:guid}")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> UpdateChannel(Guid id, [FromBody] UpdateNotificationChannelRequest req, CancellationToken ct)
        => Ok(await _service.UpdateChannelAsync(id, req, ct));

    /// <summary>[DELETE] Remove notification channel</summary>
    [HttpDelete("channels/{id:guid}")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> DeleteChannel(Guid id, CancellationToken ct)
        => Ok(await _service.DeleteChannelAsync(id, ct));

    /// <summary>[ACTION] Test send via channel</summary>
    [HttpPost("channels/{id:guid}/test")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> TestChannel(
        Guid id, [FromBody] TestNotificationChannelRequest? req, CancellationToken ct)
        => Ok(await _service.TestChannelAsync(id, req ?? new TestNotificationChannelRequest(), ct));

    /// <summary>[READ] Delivery log (sent/failed) — admin only</summary>
    [HttpGet("deliveries")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> GetDeliveries(
        [FromQuery] string? status, [FromQuery] int take = 100, CancellationToken ct = default)
        => Ok(await _service.GetDeliveriesAsync(status, take, ct));

    /// <summary>[CREATE] Register FCM push token (Mobile)</summary>
    [HttpPost("register")]
    public async Task<IActionResult> RegisterPushToken(
        [FromBody] RegisterPushTokenRequest req, CancellationToken ct)
        => Ok(await _service.RegisterPushTokenAsync(_currentUser.UserId, req, ct));

    // The caller has already discarded its account credentials after offline logout.
    // Only the 256-bit capability issued by that installation can release its binding.
    [HttpPost("register/release")]
    [AllowAnonymous]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("refresh")]
    public async Task<IActionResult> ReleasePush([FromBody] ReleasePushRequest request, CancellationToken ct)
        => Ok(await _service.ReleasePushAsync(request, ct));

    /// <summary>[DELETE] Unregister FCM push token</summary>
    [HttpDelete("register")]
    public async Task<IActionResult> UnregisterPushToken([FromQuery] string token, CancellationToken ct)
        => Ok(await _service.UnregisterPushTokenAsync(_currentUser.UserId, token, ct));

    /// <summary>[READ] Active push tokens for current user</summary>
    [HttpGet("register")]
    public async Task<IActionResult> GetPushTokens(CancellationToken ct)
        => Ok(await _service.GetPushTokensAsync(_currentUser.UserId, ct));

    /// <summary>[READ] Notification settings (push / Telegram / Zalo) — admin only</summary>
    [HttpGet("settings")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
        => Ok(await _service.GetSettingsAsync(ct));

    /// <summary>[UPDATE] Notification settings (push / Telegram / Zalo)</summary>
    [HttpPut("settings")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> UpdateSettings(
        [FromBody] UpdateNotificationSettingsRequest req, CancellationToken ct)
        => Ok(await _service.UpdateSettingsAsync(req, ct));
}
