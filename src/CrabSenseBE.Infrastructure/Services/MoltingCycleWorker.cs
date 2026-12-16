using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Infrastructure.Services;

public sealed class MoltingCycleWorker(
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
                await uow.ExecuteSerializableAsync(async token =>
                {
                    await ExpireAsync(db, DateTime.UtcNow, token);
                    return true;
                }, ct);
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

    public static async Task ExpireAsync(AppDbContext db, DateTime now, CancellationToken ct = default)
    {
        var cutoff = now - AiMoltingCycle.Window;
        // Repeated detections do not extend the review window.
        var alerts = await db.Alerts
            .Where(alert => alert.IncidentType == "crab_molting"
                && alert.SourceType == "Box"
                && alert.CreatedAt <= cutoff
                && (alert.Status == AlertStatus.Active
                    || alert.Status == AlertStatus.Acknowledged
                    || alert.Status == AlertStatus.InProgress))
            .ToListAsync(ct);

        foreach (var alert in alerts)
        {
            alert.Status = AlertStatus.Resolved;
            alert.ResolvedAt = now;
            alert.ResolutionReason = "Molting confirmation window expired";
        }

        if (alerts.Count > 0)
            await db.SaveChangesAsync(ct);
    }
}
