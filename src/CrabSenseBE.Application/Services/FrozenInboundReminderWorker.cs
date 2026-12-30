using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

internal sealed class FrozenInboundReminderWorker(
    IServiceScopeFactory scopes, ILogger<FrozenInboundReminderWorker> logger) : BackgroundService
{
    internal const string ReminderCode = "frozen_inbound_daily_reminder";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await ScanAsync(scope.ServiceProvider.GetRequiredService<IUnitOfWork>(), DateTimeOffset.UtcNow, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Không thể gửi nhắc duyệt phiếu nhập kho.");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    internal static Task ScanAsync(IUnitOfWork uow, DateTimeOffset now, CancellationToken ct)
    {
        var dayStartUtc = FrozenLotExpiry.BusinessDate(now).AddHours(-7);
        var dayEndUtc = dayStartUtc.AddDays(1);
        // Bắt đầu nhắc từ 08:00 theo giờ Việt Nam, kể cả khi máy chủ khởi động muộn.
        if (now.UtcDateTime < dayStartUtc.AddHours(8)) return Task.CompletedTask;

        return uow.ExecuteSerializableAsync(async token =>
        {
            var pending = await uow.FrozenStorageTransactions.FindAsync(row =>
                row.Type == FrozenStorageTransactionType.Inbound
                && row.Status == FrozenStorageTransactionStatus.PendingApproval, token);
            var counts = pending.GroupBy(row => row.FarmingAreaId)
                .ToDictionary(group => group.Key, group => group.Count());
            if (counts.Count == 0) return false;
            var areaIds = counts.Keys.ToArray();
            var links = await uow.FarmManagerAssignments.FindAsync(link => areaIds.Contains(link.FarmingAreaId), token);
            var areaScope = new FarmAreaScope(uow);
            var wroteNotification = false;

            foreach (var managerLinks in links.GroupBy(link => link.ManagerUserId))
            {
                var id = managerLinks.Key;
                var user = await uow.Users.GetByIdAsync(id, token);
                if (user is not { IsActive: true, Role: UserRole.FarmManager }) continue;
                var allowedAreas = await areaScope.AssignedAreaIdsAsync(user, token);
                foreach (var areaId in managerLinks.Select(link => link.FarmingAreaId).Distinct().Where(allowedAreas.Contains))
                {
                    if (await uow.Notifications.AnyAsync(n => n.UserId == id &&
                        n.TargetAreaId == areaId && n.TypeCode == ReminderCode &&
                        n.CreatedAt >= dayStartUtc && n.CreatedAt < dayEndUtc, token)) continue;

                    await uow.Notifications.AddAsync(new Notification
                    {
                        UserId = id,
                        TargetAreaId = areaId,
                        TargetId = areaId,
                        TypeCode = ReminderCode,
                        TargetType = ReminderCode,
                        Channel = "in_app",
                        CreatedAt = now.UtcDateTime,
                        Title = "Phiếu nhập kho chờ duyệt",
                        Body = $"Khu này còn {counts[areaId]} phiếu nhập kho đông lạnh chờ duyệt."
                    }, token);
                    wroteNotification = true;
                }
            }
            if (wroteNotification) await uow.SaveChangesAsync(token);
            return wroteNotification;
        }, ct);
    }
}
