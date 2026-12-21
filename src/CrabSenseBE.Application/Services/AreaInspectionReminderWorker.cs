using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public sealed class AreaInspectionReminderWorker(
    IServiceScopeFactory scopes, ILogger<AreaInspectionReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            do
            {
                try
                {
                    var now = DateTime.UtcNow;
                    var cutoff = now - AreaInspectionReminderService.ReminderDelay;
                    Guid[] ids;
                    using (var scope = scopes.CreateScope())
                    {
                        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                        var tasks = await uow.CrabLotAreaInspections.FindAsync(
                            t => t.Status == "Assigned" && t.AssignedAt <= cutoff, ct);
                        ids = tasks.Where(t => AreaInspectionReminderService.IsDue(t, now))
                            .Select(t => t.Id).ToArray();
                    }
                    foreach (var id in ids)
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            using var scope = scopes.CreateScope();
                            await scope.ServiceProvider.GetRequiredService<AreaInspectionReminderService>()
                                .SendIfDueAsync(id, now, ct);
                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            logger.LogWarning(ex, "Không thể nhắc kiểm tra khu {TaskId}.", id);
                        }
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Không thể quét nhiệm vụ kiểm tra theo khu.");
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
