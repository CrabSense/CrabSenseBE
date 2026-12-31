using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public sealed class StockingStartReminderWorker(
    IServiceScopeFactory scopes, ILogger<StockingStartReminderWorker> logger) : BackgroundService
{
    private const string ReminderSent = "StockingStartReminderSent";
    private static readonly TimeSpan ReminderDelay = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var cutoff = DateTime.UtcNow - ReminderDelay;
                var candidates = await uow.CrabLotStockingAssignments.FindAsync(task =>
                    task.Status == CrabLotStockingAssignmentStatus.Assigned && task.StartedAt == null &&
                    task.AssignedAt <= cutoff, ct);
                foreach (var task in candidates.Where(HasAssignedStaff))
                    await SendIfDueAsync(task.Id, cutoff, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Không thể kiểm tra nhắc bắt đầu thả cua.");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private static bool HasAssignedStaff(CrabSenseBE.Domain.Entities.CrabLotStockingAssignment task) =>
        (task.ActiveStaffUserIds ?? [task.AssignedStaffUserId]).Any(id => id != task.AssignedByUserId);

    private async Task SendIfDueAsync(Guid id, DateTime cutoff, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await SendInScopeAsync(scope.ServiceProvider, id, cutoff, ct);
    }

    private static async Task SendInScopeAsync(IServiceProvider services, Guid id,
        DateTime cutoff, CancellationToken ct)
    {
        var uow = services.GetRequiredService<IUnitOfWork>();
        await uow.ExecuteSerializableAsync(async token =>
        {
            var task = await uow.CrabLotStockingAssignments.GetByIdAsync(id, token);
            if (task is null || task.Status != CrabLotStockingAssignmentStatus.Assigned ||
                task.StartedAt != null || task.AssignedAt > cutoff ||
                !HasAssignedStaff(task))
                return false;

            var assignmentTime = task.AssignedAt.ToString("O");
            var existing = await uow.OperationLogs.FindAsync(log => log.EntityId == id &&
                log.Action == ReminderSent && log.Details == assignmentTime, token);
            if (existing.Any()) return false;

            var lot = await uow.CrabLots.GetByIdAsync(task.CrabLotId, token);
            if (lot is null || lot.ClosedAt.HasValue) return false;
            var area = await uow.FarmingAreas.GetByIdAsync(task.FarmingAreaId, token);
            if (area is null) return false;

            await ConfigAudit.WriteAsync(uow, task.AssignedByUserId, ReminderSent,
                "CrabLotStockingAssignment", id, assignmentTime, token);
            await uow.SaveChangesAsync(token);
            await services.GetRequiredService<INotificationService>().NotifyAsync(
                NotificationTypeCodes.CrabLotStockingOverdue,
                $"Nhân viên chưa bắt đầu thả cua cho lô {lot.LotCode} tại {area.Name} sau 10 phút. Bạn có thể đổi người thực hiện.",
                areaId: task.FarmingAreaId, tokens: new Dictionary<string, string?>
                {
                    ["targetType"] = "crab_lot_stocking",
                    ["targetId"] = task.CrabLotId.ToString(),
                    ["areaId"] = task.FarmingAreaId.ToString()
                }, ct: token, recipientUserIds: [task.AssignedByUserId]);
            return true;
        }, ct);
    }
}
