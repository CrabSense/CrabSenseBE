using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

internal sealed class FrozenMonthReminderWorker(
    IServiceScopeFactory scopes, ILogger<FrozenMonthReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await ScanAsync(scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                    DateTimeOffset.UtcNow, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Không thể gửi nhắc chốt lô cấp đông tháng.");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    internal static async Task ScanAsync(IUnitOfWork uow, DateTimeOffset now, CancellationToken ct)
    {
        var today = FrozenLotExpiry.BusinessDate(now);
        var cutoff = FrozenMonthPolicy.StartOfMonth(today.AddDays(1));
        var dayStartUtc = today.AddHours(-7);
        await uow.ExecuteSerializableAsync(async token =>
        {
            // Nhắc từ ngày cuối tháng và nhắc lại mỗi ngày nếu lô cũ chưa chốt.
            var lots = await uow.FrozenLots.FindAsync(l => l.FarmingAreaId != null &&
                l.IsOpenForInbound && l.LotCode.StartsWith(FrozenMonthPolicy.CodePrefix)
                && l.FrozenDate < cutoff, token);
            foreach (var lot in lots)
            {
                var areaId = lot.FarmingAreaId!.Value;
                var pending = await FrozenMonthPolicy.HasOpenInboundAsync(uow, lot.Id, token);
                var links = await uow.FarmManagerAssignments.FindAsync(a => a.FarmingAreaId == areaId, token);
                foreach (var id in links.Select(a => a.ManagerUserId).Distinct())
                {
                    var user = await uow.Users.GetByIdAsync(id, token);
                    if (user is not { IsActive: true, Role: UserRole.FarmManager }) continue;
                    if (await uow.Notifications.AnyAsync(n => n.UserId == id &&
                        n.TargetId == lot.Id && n.TypeCode == FrozenMonthPolicy.ReminderCode &&
                        n.CreatedAt >= dayStartUtc, token)) continue;
                    await uow.Notifications.AddAsync(new Notification
                    {
                        UserId = id, TargetAreaId = areaId, TargetId = lot.Id,
                        TypeCode = FrozenMonthPolicy.ReminderCode,
                        TargetType = FrozenMonthPolicy.ReminderCode,
                        Channel = "in_app", CreatedAt = now.UtcDateTime,
                        Title = $"Cần chốt lô cấp đông tháng {lot.FrozenDate:MM/yyyy}",
                        Body = pending
                            ? "Còn phiếu nhập cần xử lý. Hãy xử lý phiếu rồi đóng nhận lô."
                            : "Hãy kiểm tra và đóng nhận lô khi hết tháng."
                    }, token);
                }
            }
            await uow.SaveChangesAsync(token);
            return true;
        }, ct);
    }
}
