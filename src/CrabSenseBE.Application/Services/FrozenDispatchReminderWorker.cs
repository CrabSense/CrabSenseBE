using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

internal sealed class FrozenDispatchReminderWorker(
    IServiceScopeFactory scopes, ILogger<FrozenDispatchReminderWorker> logger) : BackgroundService
{
    internal const string Upcoming = "frozen_dispatch_upcoming";
    internal const string Overdue = "frozen_dispatch_overdue";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await ScanAsync(scope.ServiceProvider.GetRequiredService<IUnitOfWork>(), DateTimeOffset.UtcNow, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Không thể gửi nhắc giao hàng đông lạnh.");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    internal static Task ScanAsync(IUnitOfWork uow, DateTimeOffset now, CancellationToken ct)
    {
        var upcomingLimit = now.AddHours(1);
        var businessDay = FrozenLotExpiry.BusinessDate(now).AddHours(-7);
        return uow.ExecuteSerializableAsync(async token =>
        {
            var rows = await uow.FrozenStorageTransactions.FindAsync(line =>
                line.DispatchRequestId.HasValue && line.DispatchScheduledAt.HasValue &&
                line.DispatchScheduledAt <= upcomingLimit &&
                line.Status == FrozenStorageTransactionStatus.Approved, token);
            var wrote = false;
            foreach (var group in rows.GroupBy(line => line.DispatchRequestId!.Value))
            {
                var line = group.First();
                if (line.AssignedStaffId is not Guid assignee) continue;
                var appointment = line.DispatchScheduledAt!.Value;
                var overdue = appointment <= now;
                var revision = FrozenStorageService.ReadDispatchScheduleHistory(line).LastOrDefault()?.ChangedAt.UtcDateTime
                    ?? line.CreatedAt;
                var text = FrozenStorageService.DispatchTimeLabel(appointment);
                var assigneeManages = assignee == line.CreatedByUserId;
                wrote |= await NotifyAsync(assignee, overdue && assigneeManages);
                if (overdue && !assigneeManages)
                    wrote |= await NotifyAsync(line.CreatedByUserId, daily: true);

                async Task<bool> NotifyAsync(Guid userId, bool daily)
                {
                    var code = overdue ? Overdue : Upcoming;
                    var since = daily && businessDay > revision ? businessDay : revision;
                    // Sau khi đổi giờ, mỗi người nhận có một chu kỳ nhắc mới.
                    if (await uow.Notifications.AnyAsync(notification =>
                        notification.UserId == userId && notification.TargetId == group.Key &&
                        notification.TypeCode == code && notification.CreatedAt >= since, token))
                        return false;

                    await uow.Notifications.AddAsync(new Notification
                    {
                        UserId = userId,
                        TargetId = group.Key,
                        TargetAreaId = line.FarmingAreaId,
                        TargetType = code,
                        TypeCode = code,
                        Channel = "in_app",
                        CreatedAt = now.UtcDateTime,
                        Title = overdue ? "Yêu cầu xuất kho đã quá giờ hẹn" : "Sắp đến giờ giao hàng đông lạnh",
                        Body = $"Hẹn giao lúc {text}. Yêu cầu vẫn đang chờ giao."
                    }, token);
                    return true;
                }
            }
            if (wrote) await uow.SaveChangesAsync(token);
            return wrote;
        }, ct);
    }
}
