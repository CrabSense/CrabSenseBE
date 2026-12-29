using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Infrastructure.Services;

public sealed partial class MoltingCycleWorker(
    IServiceScopeFactory scopes,
    ILogger<MoltingCycleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var notices = new List<(HarvestAssignment Task, string Message)>();
                await uow.ExecuteSerializableAsync(async token =>
                {
                    notices.Clear();
                    // Dùng cùng khóa với HarvestMutation khi chạy trên PostgreSQL.
                    if (db.Database.IsNpgsql())
                        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(437190, 3)", token);
                    await ExpireAsync(db, DateTime.UtcNow, token, notices);
                    return true;
                }, ct);
                // Chỉ phát thông báo sau khi giao dịch cập nhật hạn đã thành công.
                foreach (var (task, message) in notices)
                {
                    // Tách phạm vi để lỗi gửi của một nhiệm vụ không ảnh hưởng nhiệm vụ khác.
                    try
                    {
                        using var delivery = scopes.CreateScope();
                        var service = delivery.ServiceProvider.GetRequiredService<INotificationService>();
                        var displayName = HarvestAssignmentService.ReadAssignmentName(task);
                        await service.NotifyAsync(NotificationTypeCodes.AssignmentAssigned,
                            message.Replace(task.AssignmentCode, $"“{displayName}”", StringComparison.Ordinal),
                            areaId: task.FarmingAreaId, tokens: new Dictionary<string, string?>
                            {
                                ["targetType"] = "harvest_assignment", ["targetId"] = task.Id.ToString(),
                                ["harvestReminder"] = "true", ["assignmentCode"] = task.AssignmentCode,
                                ["taskExpired"] = task.Status == HarvestAssignmentStatus.Expired ? "true" : "false"
                            }, ct: ct, recipientUserIds: ReminderRecipients(task));
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "Không gửi được nhắc hạn nhiệm vụ {TaskId}", task.Id);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to expire pending AI molting cycles.");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), ct);
        }
    }

    // Manager tự thực hiện chỉ nhận một thông báo.
    public static Guid[] ReminderRecipients(HarvestAssignment task) =>
        new[] { task.AssignedToUserId, task.AssignedByUserId }.Distinct().ToArray();

    public static async Task ExpireAsync(AppDbContext db, DateTime now, CancellationToken ct = default,
        List<(HarvestAssignment Task, string Message)>? notices = null)
    {
        var cutoff = now - AiMoltingCycle.Window;
        // Repeated detections do not extend the review window. Once the box is
        // empty, there is no crab left whose molting can be confirmed.
        var alerts = await db.Alerts
            .Where(alert => alert.IncidentType == "crab_molting"
                && alert.SourceType == "Box"
                && (alert.Status == AlertStatus.Active
                    || alert.Status == AlertStatus.Acknowledged
                    || alert.Status == AlertStatus.InProgress))
            .ToListAsync(ct);

        var boxIds = alerts.Select(alert => Guid.TryParse(alert.SourceId, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).Distinct().ToArray();
        var emptyBoxIds = (await db.Boxes
                .Where(box => boxIds.Contains(box.Id) && !box.IsOccupied)
                .Select(box => box.Id).ToListAsync(ct)).ToHashSet();
        var occupiedByCrab = (await db.Crabs
                .Where(crab => crab.BoxId.HasValue && emptyBoxIds.Contains(crab.BoxId.Value)
                    && (crab.Status == CrabStatus.Alive || crab.Status == CrabStatus.Molting
                        || crab.Status == CrabStatus.Quarantined))
                .Select(crab => crab.BoxId!.Value).ToListAsync(ct)).ToHashSet();
        emptyBoxIds.ExceptWith(occupiedByCrab);

        var resolvedCount = 0;
        foreach (var alert in alerts)
        {
            var boxIsEmpty = Guid.TryParse(alert.SourceId, out var boxId) && emptyBoxIds.Contains(boxId);
            if (!boxIsEmpty && alert.CreatedAt > cutoff) continue;
            alert.Status = AlertStatus.Resolved;
            alert.ResolvedAt = now;
            alert.ResolutionReason = boxIsEmpty
                ? "Box emptied after harvest or crab removal"
                : "Molting confirmation window expired";
            resolvedCount++;
        }

        var added = await RemindUnassignedAsync(db, now, ct);

        // Chỉ xét nhiệm vụ đang mở. Không cập nhật trạng thái sinh học của cua.
        var limit = now.AddHours(1);
        var tasks = await db.HarvestAssignments.Include(x => x.Lines)
            .Where(x => (x.Status == HarvestAssignmentStatus.Assigned || x.Status == HarvestAssignmentStatus.InProgress)
                && x.Lines.Any(l => l.MoltDeadlineUtc <= limit && l.Outcome == null &&
                    (l.Status == HarvestAssignmentLineStatus.Assigned || l.Status == HarvestAssignmentLineStatus.InProgress ||
                     l.Status == HarvestAssignmentLineStatus.Eligible))).ToListAsync(ct);
        foreach (var task in tasks)
        {
            var expiredBoxes = new List<string>();
            foreach (var line in task.Lines.Where(l => l.Outcome == null && l.MoltDeadlineUtc <= limit &&
                l.Status is HarvestAssignmentLineStatus.Assigned or HarvestAssignmentLineStatus.InProgress or HarvestAssignmentLineStatus.Eligible))
            {
                var expired = HarvestSchedule.Expire(line, now);
                var threshold = expired ? 0 : line.MoltDeadlineUtc <= now.AddMinutes(HarvestSchedule.UrgentMinutes) ? 30 : 60;
                if (line.LastReminderMinutes <= threshold) continue;
                line.LastReminderMinutes = threshold;
                if (expired)
                    expiredBoxes.Add(line.BoxCode ?? line.CrabCode ?? line.CrabId.ToString());
                else
                    notices?.Add((task, $"Thu hoạch box {line.BoxCode} còn tối đa {threshold} phút ({task.AssignmentCode})."));
            }
            // Giữ mở nếu Staff còn kết quả cần chốt phiếu, kể cả khi các dòng khác đã hết hạn.
            if (!task.Lines.Any(l => l.Status is HarvestAssignmentLineStatus.Assigned or
                HarvestAssignmentLineStatus.InProgress or HarvestAssignmentLineStatus.Eligible))
            {
                task.Status = task.Lines.Any(l => l.Status == HarvestAssignmentLineStatus.Harvested)
                    ? HarvestAssignmentStatus.PartiallyCompleted : HarvestAssignmentStatus.Expired;
                task.CompletedAt = now;
            }
            // Gộp các box hết hạn cùng lượt, phân biệt hết hạn từng box và cả nhiệm vụ.
            if (expiredBoxes.Count > 0)
            {
                var boxes = string.Join(", ", expiredBoxes);
                var text = task.Status == HarvestAssignmentStatus.Expired
                    ? $"Nhiệm vụ thu hoạch {task.AssignmentCode} đã hết hạn. Box hết hạn trong lượt này: {boxes}."
                    : $"Box {boxes} đã hết hạn thu hoạch trong nhiệm vụ {task.AssignmentCode}. Các kết quả đã ghi nhận được giữ nguyên.";
                notices?.Add((task, text));
            }
        }
        if (added || resolvedCount > 0 || tasks.Count > 0)
            await db.SaveChangesAsync(ct);
    }
}
