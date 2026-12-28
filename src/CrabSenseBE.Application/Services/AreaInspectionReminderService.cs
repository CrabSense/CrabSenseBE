using System.Text.Json;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public sealed class AreaInspectionReminderService(IUnitOfWork uow, INotificationService notifications)
{
    public static readonly TimeSpan ReminderDelay = TimeSpan.FromMinutes(10);

    public static bool IsDue(CrabLotAreaInspection task, DateTime now)
    {
        if (task.Status != "Assigned" || task.StaffUserId == task.ManagerUserId ||
            task.SubmittedAt.HasValue || now - task.AssignedAt < ReminderDelay)
            return false;

        var history = JsonSerializer.Deserialize<List<AreaInspectionEvent>>(task.HistoryJson) ?? [];
        var last = history.LastOrDefault(e => e.Action is "Assigned" or "Reassigned" or "ReminderSent");
        return last?.Action != "ReminderSent";
    }

    public Task<bool> SendIfDueAsync(Guid id, DateTime now, CancellationToken ct) =>
        uow.ExecuteSerializableAsync(async token =>
        {
            var task = await uow.CrabLotAreaInspections.GetByIdAsync(id, token);
            if (task is null || !IsDue(task, now)) return false;
            var lot = await uow.CrabLots.GetByIdAsync(task.CrabLotId, token);
            if (lot is null || !CrabLotStatuses.IsInspectionOpen(lot.Status) ||
                lot.ClosedAt.HasValue || lot.StockedAt.HasValue) return false;
            var area = await uow.FarmingAreas.GetByIdAsync(task.FarmingAreaId, token);
            var staff = await uow.Users.GetByIdAsync(task.StaffUserId, token);
            if (area is null || staff is null) return false;

            var history = JsonSerializer.Deserialize<List<AreaInspectionEvent>>(task.HistoryJson) ?? [];
            history.Add(new("ReminderSent", task.ManagerUserId, now, task.StaffUserId,
                null, null, null, null));
            task.HistoryJson = JsonSerializer.Serialize(history);
            task.UpdatedAt = now;
            uow.CrabLotAreaInspections.Update(task);
            // Persist the marker first to serialize concurrent workers on this task.
            await uow.SaveChangesAsync(token);
            await notifications.NotifyAsync(NotificationTypeCodes.CrabLotAreaInspectionOverdue,
                $"Nhân viên {staff.FullName} chưa gửi báo cáo kiểm tra lô {lot.LotCode} tại {area.Name} sau 10 phút. Bạn có thể đổi nhân viên hoặc tự kiểm tra.",
                areaId: task.FarmingAreaId,
                tokens: new Dictionary<string, string?>
                {
                    ["targetType"] = "crab_lot_area_inspection_reminder",
                    ["targetId"] = task.CrabLotId.ToString()
                },
                ct: token, recipientUserIds: [task.ManagerUserId]);
            return true;
        }, ct);
}
