using Microsoft.EntityFrameworkCore;
using Google.Apis.Auth.OAuth2;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Options;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CrabSenseBE.Application.Services;

public partial class NotificationService
{
    private async Task<Dictionary<Guid, HarvestAssignment>> WorkflowNamesAsync(
        IEnumerable<Notification> rows, CancellationToken ct)
    {
        var ids = rows.Where(n => n.TargetType == "harvest_assignment"
                && n.TargetAreaId.HasValue && n.Body.Contains("HA-", StringComparison.Ordinal))
            .Select(n => n.TargetId).OfType<Guid>().Distinct().ToArray();
        if (ids.Length == 0) return [];
        return (await _uow.HarvestAssignments.FindAsync(row => ids.Contains(row.Id), ct))
            .ToDictionary(row => row.Id);
    }

    private static NotificationDto DisplayWorkflowNames(NotificationDto dto,
        IReadOnlyDictionary<Guid, HarvestAssignment> assignments)
    {
        var body = FrozenLotNotificationName.RewriteOldReference(dto.Body);
        if (dto.TargetType == "harvest_assignment" && dto.TargetId is Guid id
            && assignments.TryGetValue(id, out var assignment)
            && dto.TargetAreaId == assignment.FarmingAreaId
            && !string.IsNullOrWhiteSpace(assignment.AssignmentCode))
        {
            var name = $"“{HarvestAssignmentService.ReadAssignmentName(assignment)}”";
            body = body.Replace($"Assignment {assignment.AssignmentCode}", $"nhiệm vụ {name}",
                    StringComparison.Ordinal)
                .Replace(assignment.AssignmentCode, name, StringComparison.Ordinal);
            if (body.StartsWith("nhiệm vụ", StringComparison.Ordinal))
                body = "N" + body[1..];
        }
        return dto with { Body = body };
    }

    private async Task<string[]> HiddenInboxTypesAsync(Guid userId, CancellationToken ct) =>
        (await _uow.Users.GetByIdAsync(userId, ct))?.Role == UserRole.FarmStaff
            ? NotificationTypeCodes.FarmAdminOnlyDeviceAlertTypes.ToArray()
            : [];

    public async Task<ApiResponse<IEnumerable<NotificationDto>>> GetPageAsync(Guid userId, bool unreadOnly,
        bool includeMolting, bool activeMoltingOnly, int page, int pageSize, bool oldestFirst, CancellationToken ct, Guid? farmingAreaId = null)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 200)
            throw AppException.BadRequest("Trang thông báo không hợp lệ.");
        if (await FarmInboxAsync(userId, farmingAreaId, ct) is { } inbox)
            return await FarmPageAsync(inbox, unreadOnly, activeMoltingOnly, page, pageSize, oldestFirst, ct);

        var allowMolting = includeMolting && (await _uow.Users.GetByIdAsync(userId, ct))?.Role != UserRole.FarmStaff;
        var rows = _uow.Notifications.Query().Where(n => n.UserId == userId &&
            n.Channel != "delivery" && !n.IsDismissed && (!unreadOnly || !n.IsRead));
        var hiddenTypes = await HiddenInboxTypesAsync(userId, ct);
        if (hiddenTypes.Length > 0) rows = rows.Where(n => !hiddenTypes.Contains(n.TypeCode));
        if (!allowMolting || activeMoltingOnly)
        {
            if (!allowMolting && activeMoltingOnly)
                return ApiResponse<IEnumerable<NotificationDto>>.Ok(Array.Empty<NotificationDto>());
            rows = rows.Where(n => (n.TypeCode == NotificationTypeCodes.CrabMolting ||
                n.TypeCode == NotificationTypeCodes.System && n.Body.ToLower().Contains("ai nhận diện cua lột")) == activeMoltingOnly);
        }
        var cutoff = DateTime.UtcNow - AiMoltingCycle.Window;
        var alerts = _uow.Alerts.Query().Where(a => a.IncidentType == "crab_molting" && a.SourceType == "Box"
            && a.CreatedAt > cutoff && (a.Status == AlertStatus.Active || a.Status == AlertStatus.Acknowledged ||
                a.Status == AlertStatus.InProgress));
        if (activeMoltingOnly) rows = rows.Where(n => alerts.Any(a => a.Id == n.AlertId));
        rows = oldestFirst ? rows.OrderBy(n => n.CreatedAt).ThenBy(n => n.Id)
            : rows.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id);
        var items = await rows.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = items.Select(n => n.AlertId).ToArray();
        var deadlines = activeMoltingOnly ? await alerts.Where(a => ids.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.CreatedAt + AiMoltingCycle.Window, ct) : new Dictionary<Guid, DateTime>();
        var evidence = allowMolting ? await EvidenceImageUrlsByAlertAsync(items, ct) : new Dictionary<Guid,string>();
        var workflowNames = await WorkflowNamesAsync(items, ct);
        return ApiResponse<IEnumerable<NotificationDto>>.Ok(items.Select(n =>
        {
            var id = n.AlertId ?? Guid.Empty;
            var dto = DisplayWorkflowNames(Map(n, evidence.GetValueOrDefault(id)), workflowNames);
            return deadlines.TryGetValue(id, out var end) ? dto with { MoltingReviewExpiresAt = end } : dto;
        }));
    }

    public async Task<ApiResponse<IEnumerable<NotificationDto>>> GetByUserAsync(
        Guid userId,
        bool unreadOnly = false,
        CancellationToken ct = default,
        bool includeMolting = false,
        bool activeMoltingOnly = false, Guid? farmingAreaId = null)
    {
        if (await FarmInboxAsync(userId, farmingAreaId, ct) is { } inbox)
            return await FarmPageAsync(inbox, unreadOnly, activeMoltingOnly, 1, null, false, ct);

        var list = await _uow.Notifications.FindAsync(
            n => n.UserId == userId && n.Channel != "delivery" && !n.IsDismissed
                && (!unreadOnly || !n.IsRead), ct);
        var hiddenTypes = await HiddenInboxTypesAsync(userId, ct);
        if (hiddenTypes.Length > 0) list = list.Where(n => !hiddenTypes.Contains(n.TypeCode)).ToList();
        if (!includeMolting || (await _uow.Users.GetByIdAsync(userId, ct))?.Role == UserRole.FarmStaff)
            list = list.Where(notification => !IsMoltingNotification(notification)).ToList();
        var moltingDeadlines = new Dictionary<Guid, DateTime>();
        if (activeMoltingOnly)
        {
            var cutoff = DateTime.UtcNow - AiMoltingCycle.Window;
            var alertIds = list.Where(n => IsMoltingNotification(n) && n.AlertId.HasValue)
                .Select(n => n.AlertId!.Value).Distinct().ToList();
            if (alertIds.Count == 0)
                return ApiResponse<IEnumerable<NotificationDto>>.Ok(Array.Empty<NotificationDto>());

            moltingDeadlines = (await _uow.Alerts.FindAsync(
                    alert => alertIds.Contains(alert.Id)
                        && alert.IncidentType == "crab_molting"
                        && alert.SourceType == "Box"
                        && alert.CreatedAt > cutoff
                        && (alert.Status == AlertStatus.Active
                            || alert.Status == AlertStatus.Acknowledged
                            || alert.Status == AlertStatus.InProgress), ct))
                .ToDictionary(alert => alert.Id, alert => alert.CreatedAt + AiMoltingCycle.Window);
            list = list.Where(n => IsMoltingNotification(n) && n.AlertId is Guid id && moltingDeadlines.ContainsKey(id))
                .ToList();
        }
        var ordered = list.OrderByDescending(n => n.CreatedAt).ToList();
        var evidenceByAlert = includeMolting
            ? await EvidenceImageUrlsByAlertAsync(ordered, ct)
            : new Dictionary<Guid, string>();
        var workflowNames = await WorkflowNamesAsync(ordered, ct);
        return ApiResponse<IEnumerable<NotificationDto>>.Ok(
            ordered.Select(notification =>
            {
                evidenceByAlert.TryGetValue(notification.AlertId ?? Guid.Empty, out var imageUrl);
                var dto = DisplayWorkflowNames(Map(notification, imageUrl), workflowNames);
                return notification.AlertId is Guid alertId && moltingDeadlines.TryGetValue(alertId, out var deadline)
                    ? dto with { MoltingReviewExpiresAt = deadline }
                    : dto;
            }));
    }

    public async Task<ApiResponse<AlertUnreadCountDto>> GetUnreadCountAsync(Guid userId, CancellationToken ct = default, Guid? farmingAreaId = null)
    {
        if (await FarmInboxAsync(userId, farmingAreaId, ct) is { } inbox)
        {
            var unread = await inbox.CountAsync(n => !n.IsRead, ct);
            return ApiResponse<AlertUnreadCountDto>.Ok(new(unread, unread));
        }
        var hiddenTypes = await HiddenInboxTypesAsync(userId, ct);
        var filterEquipment = hiddenTypes.Length > 0;
        var count = await _uow.Notifications.CountAsync(
            n => n.UserId == userId && n.Channel != "delivery" && !n.IsRead
                && !n.IsDismissed
                && n.TypeCode != NotificationTypeCodes.CrabMolting
                && !(n.TypeCode == NotificationTypeCodes.System
                    && n.Body.Contains("AI nhận diện cua lột"))
                && (!filterEquipment || !hiddenTypes.Contains(n.TypeCode)), ct);
        return ApiResponse<AlertUnreadCountDto>.Ok(new AlertUnreadCountDto(count, count));
    }

    public async Task<ApiResponse> MarkReadAsync(
        Guid id,
        Guid userId,
        bool isSystemAdmin = false,
        CancellationToken ct = default,
        bool includeMolting = false, Guid? farmingAreaId = null)
    {
        if (await FarmInboxAsync(userId, farmingAreaId, ct) is { } inbox)
            return await ReadFarmNotificationsAsync(inbox, id, ct);

        var n = await _uow.Notifications.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Notification");

        // Notification là dữ liệu riêng của từng user: chỉ chủ sở hữu (hoặc SystemAdmin) được ghi.
        if (n.UserId != userId && !isSystemAdmin)
            throw AppException.NotFound("Notification");
        if (!includeMolting && IsMoltingNotification(n))
            throw AppException.NotFound("Notification");

        n.IsRead = true;
        n.ReadAt = DateTime.UtcNow;
        _uow.Notifications.Update(n);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Marked as read.");
    }

    public Task<ApiResponse> RejectMoltingAsync(
        Guid notificationId,
        Guid crabId,
        Guid userId,
        CancellationToken ct = default) =>
        ReviewMoltingAsync(notificationId, crabId, userId, null, ct);

    public Task<ApiResponse> ConfirmMoltingAsync(
        Guid notificationId,
        ConfirmMoltingNotificationRequest request,
        Guid userId,
        CancellationToken ct = default)
    {
        var condition = request.Condition switch
        {
            "molting" => CrabCondition.Molting,
            "softshell" => CrabCondition.Softshell,
            _ => throw AppException.BadRequest("Chọn Đang lột hoặc Cua lột mềm.")
        };
        return ReviewMoltingAsync(notificationId, request.CrabId, userId, condition, ct);
    }

    private Task<ApiResponse> ReviewMoltingAsync(
        Guid notificationId,
        Guid crabId,
        Guid userId,
        CrabCondition? confirmedCondition,
        CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
    {
        var now = DateTime.UtcNow;
        if (userId == Guid.Empty || crabId == Guid.Empty)
            throw AppException.BadRequest("Notification and crab IDs are required.");

        var notification = await _uow.Notifications.GetByIdAsync(notificationId, token)
            ?? throw AppException.NotFound("Notification");
        if (notification.UserId != userId)
            throw AppException.NotFound("Notification");
        if (!IsMoltingNotification(notification) || notification.AlertId is not Guid alertId)
            throw AppException.Conflict("Thông báo này không phải cảnh báo cua lột.");

        var alert = await _uow.Alerts.GetByIdAsync(alertId, token)
            ?? throw AppException.NotFound("Molting alert");
        if (alert.IncidentType != "crab_molting"
            || alert.SourceType != "Box"
            || !Guid.TryParse(alert.SourceId, out var boxId)
            || alert.FarmingAreaId is not Guid areaId)
        {
            throw AppException.Conflict("Không xác định được hộp của cảnh báo cua lột.");
        }

        await _areas.EnsureAsync(areaId, manage: false, token);
        if (alert.CreatedAt <= now - AiMoltingCycle.Window)
            throw AppException.Conflict("Cảnh báo nghi cua lột đã hết hạn sau 3 giờ.");
        if (notification.IsDismissed
            || alert.Status is not (AlertStatus.Active or AlertStatus.Acknowledged or AlertStatus.InProgress))
            throw AppException.Conflict("Cảnh báo nghi cua lột đã được xử lý.");

        var crab = await _uow.Crabs.GetByIdAsync(crabId, token)
            ?? throw AppException.NotFound("Crab");
        if (alert.ReviewCrabId != crabId)
            throw AppException.Conflict("Không có bằng chứng ảnh cho con cua đã chọn.");
        if (confirmedCondition.HasValue && crab.BoxId != boxId)
            throw AppException.Conflict("Cua không thuộc hộp trong cảnh báo.");

        if (confirmedCondition is CrabCondition condition)
        {
            if (crab.Status is not (CrabStatus.Alive or CrabStatus.Molting)
                || crab.StockedAt > alert.CreatedAt
                || crab.MoltedAt >= alert.CreatedAt
                || (crab.Condition == CrabCondition.Softshell && condition == CrabCondition.Molting))
                throw AppException.Conflict("Tình trạng cua đã thay đổi kể từ khi AI gửi cảnh báo.");

            var oldStatus = crab.Status;
            var oldCondition = crab.Condition;
            crab.Status = CrabConditions.ToLifecycle(condition);
            crab.Condition = condition;
            crab.MoltingStage = condition == CrabCondition.Molting ? "molting" : "softshell";
            // Giữ mốc AI của chu kỳ; thời điểm xác nhận được lưu trên cảnh báo và nhật ký.
            crab.MoltingStartedAt = condition == CrabCondition.Molting ? alert.CreatedAt : null;
            if (condition == CrabCondition.Softshell)
                crab.MoltedAt = alert.CreatedAt;
            crab.UpdatedAt = now;
            _uow.Crabs.Update(crab);
            await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
            {
                CrabId = crab.Id,
                OldStatus = oldStatus,
                NewStatus = crab.Status,
                OldCondition = oldCondition,
                NewCondition = condition,
                ChangedAt = now,
                Source = "manual",
                Reason = "Quản lý xác nhận tình trạng lột xác từ cảnh báo AI.",
                ChangedByUserId = userId
            }, token);
        }

        // Khi báo sai, đóng cảnh báo để loại mốc tạm. Cảnh báo chưa từng sửa hồ sơ cua,
        // nên các cập nhật thực tế sau khi AI phát hiện vẫn được giữ.
        alert.Status = AlertStatus.Resolved;
        alert.ResolvedAt = now;
        alert.ResolvedBy = userId;
        alert.ResolutionReason = confirmedCondition.HasValue ? "Molt confirmed" : "AI false positive";
        // Preserve the manager's actual decision even when the crab changes condition later.
        alert.ResolutionAction = confirmedCondition switch
        {
            CrabCondition.Molting => "Confirmed molting",
            CrabCondition.Softshell => "Confirmed softshell",
            _ => "Crab condition unchanged"
        };
        alert.ResolutionNote = confirmedCondition.HasValue
            ? "Quản lý đã xác nhận tình trạng lột xác."
            : "Quản lý xác nhận AI báo sai.";
        _uow.Alerts.Update(alert);

        var relatedNotifications = await _uow.Notifications.FindAsync(
            n => n.AlertId == alertId && n.Channel != "delivery", token);
        foreach (var related in relatedNotifications.Where(IsMoltingNotification))
        {
            related.IsDismissed = true;
            related.DismissedAt = now;
            related.DismissedByUserId = userId;
            _uow.Notifications.Update(related);
        }

        await _uow.SaveChangesAsync(token);
        return ApiResponse.Ok(confirmedCondition.HasValue
            ? "Đã xác nhận và cập nhật tình trạng cua."
            : "Đã bác cảnh báo AI. Trạng thái cua được giữ nguyên.");
    }, ct);

    public async Task<ApiResponse> MarkAllReadAsync(
        Guid userId, CancellationToken ct = default, bool includeMolting = false, Guid? farmingAreaId = null)
    {
        if (await FarmInboxAsync(userId, farmingAreaId, ct) is { } inbox)
            return await ReadFarmNotificationsAsync(inbox, null, ct);

        var unread = (await _uow.Notifications.FindAsync(
            n => n.UserId == userId && n.Channel != "delivery" && !n.IsRead
                && !n.IsDismissed
                && (includeMolting
                    || (n.TypeCode != NotificationTypeCodes.CrabMolting
                        && !(n.TypeCode == NotificationTypeCodes.System
                            && n.Body.Contains("AI nhận diện cua lột")))),
            ct)).ToList();
        if (unread.Count == 0) return ApiResponse.Ok("No unread notifications.");

        var now = DateTime.UtcNow;
        foreach (var n in unread)
        {
            n.IsRead = true;
            n.ReadAt = now;
            _uow.Notifications.Update(n);
        }
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok($"Marked {unread.Count} notification(s) as read.");
    }

}
