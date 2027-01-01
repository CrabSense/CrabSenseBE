using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public partial class NotificationService
{
    // Only the authenticated farm administrator's inbox uses the web area selector.
    // Other roles retain their existing desktop/mobile notification contracts.
    private async Task<IQueryable<Notification>?> FarmInboxAsync(Guid userId, Guid? areaId, CancellationToken ct)
    {
        var actor = await _areas.CurrentUserAsync(ct);
        if (actor?.Role != UserRole.FarmAdministrator)
        {
            if (areaId.HasValue) throw AppException.Forbidden();
            return null;
        }
        if (actor.Id != userId) throw AppException.Forbidden();
        var ids = (await _areas.SelectionAsync(areaId, ct) ?? throw AppException.Forbidden()).ToArray();

        // Historical device notifications have only AlertId. A missing or conflicting
        // alert must never authorize access by falling back to a different target.
        return _uow.Notifications.Query().Where(n => n.UserId == userId
            && (n.Channel == "in_app" || n.Channel == "in-app") && !n.IsDismissed
            && n.TypeCode != NotificationTypeCodes.CrabMolting
            && !(n.TypeCode == NotificationTypeCodes.System && n.Body.ToLower().Contains("ai nhận diện cua lột"))
            && (n.AlertId.HasValue
                ? n.Alert != null && n.Alert.IncidentType != "crab_molting"
                    && n.Alert.FarmingAreaId.HasValue && ids.Contains(n.Alert.FarmingAreaId.Value)
                    && (!n.TargetAreaId.HasValue || n.TargetAreaId == n.Alert.FarmingAreaId)
                : n.TargetAreaId.HasValue
                    ? ids.Contains(n.TargetAreaId.Value)
                    : !areaId.HasValue && n.TypeCode == NotificationTypeCodes.System
                        && n.TargetType == null && n.TargetId == null));
    }

    private async Task<NotificationPageResponse> FarmPageAsync(IQueryable<Notification> inbox,
        bool unreadOnly, bool activeMoltingOnly, int page, int? size, bool oldestFirst, CancellationToken ct)
    {
        // Molting decisions and their notifications belong to the manager's workflow.
        if (activeMoltingOnly) return new() { Success = true, Page = page, Data = [] };
        var unread = await inbox.CountAsync(n => !n.IsRead, ct);
        var visible = inbox.AsNoTracking().Where(n => !unreadOnly || !n.IsRead);
        IQueryable<Notification> ordered = oldestFirst
            ? visible.OrderBy(n => n.CreatedAt).ThenBy(n => n.Id)
            : visible.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id);
        if (size is int limit) ordered = ordered.Skip((page - 1) * limit).Take(limit + 1);
        // Fetch the same alert that authorized each row, including its current status.
        var items = await ordered.Include(n => n.Alert).ToListAsync(ct);
        var more = size.HasValue && items.Count > size.Value;
        if (more) items.RemoveAt(items.Count - 1);

        var alerts = items.Select(n => n.Alert).OfType<Alert>().DistinctBy(a => a.Id).ToArray();
        var sources = await AlertSource.ResolveAsync(_uow, alerts, ct);
        static Guid? Area(Notification n) => n.TargetAreaId ?? n.Alert?.FarmingAreaId;
        var areaIds = items.Select(Area).OfType<Guid>().Distinct().ToArray();
        Dictionary<Guid, string> codes = areaIds.Length == 0 ? [] :
            await _uow.FarmingAreas.Query().Where(a => areaIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Code, ct);
        var names = await WorkflowNamesAsync(items, ct);
        var data = items.Select(n =>
        {
            var alert = n.Alert;
            var source = sources.GetValueOrDefault(n.AlertId ?? Guid.Empty);
            var area = Area(n);
            return DisplayWorkflowNames(Map(n, null), names) with
            {
                TargetAreaId = area, AreaCode = codes.GetValueOrDefault(area ?? Guid.Empty),
                SourceLabel = source?.Label, Severity = alert?.Severity.ToString(),
                AlertStatus = alert?.Status.ToString(), RequiresSourceVerification = source?.NeedsVerification,
                CanNavigate = alert != null && alert.FarmingAreaId == area
            };
        }).ToList();
        return new() { Success = true, Data = data, Page = page, HasMore = more, UnreadCount = unread };
    }

    private async Task<ApiResponse> ReadFarmNotificationsAsync(
        IQueryable<Notification> inbox, Guid? notificationId, CancellationToken ct)
    {
        var rows = await (notificationId is Guid id
            ? inbox.Where(n => n.Id == id)
            : inbox.Where(n => !n.IsRead)).AsTracking().ToListAsync(ct);
        if (notificationId.HasValue && rows.Count == 0) throw AppException.NotFound("Notification");
        var now = DateTime.UtcNow;
        var changed = 0;
        foreach (var notification in rows)
        {
            if (notification.IsRead) continue;
            notification.IsRead = true;
            notification.ReadAt = now;
            changed++;
        }
        if (changed > 0) await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok($"Marked {changed} notification(s) as read.");
    }
}
