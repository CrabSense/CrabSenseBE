using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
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
                await ExpireAsync(db, DateTime.UtcNow, ct);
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
        var crabs = await db.Crabs
            .Where(crab => crab.Status == CrabStatus.Molting && crab.MoltingStartedAt <= cutoff)
            .ToListAsync(ct);
        foreach (var crab in crabs)
        {
            db.CrabStatusHistories.Add(new CrabStatusHistory
            {
                CrabId = crab.Id,
                OldStatus = crab.Status,
                NewStatus = CrabStatus.Alive,
                OldCondition = crab.Condition,
                NewCondition = CrabCondition.Normal,
                ChangedAt = now,
                Source = "molting-cycle",
                Reason = "AI molting confirmation window expired after 3 hours"
            });

            crab.Status = CrabStatus.Alive;
            crab.Condition = CrabCondition.Normal;
            crab.MoltingStage = "hard-shell";
            crab.UpdatedAt = now;
        }

        // Box-only alerts also expire. Repeated detections do not change their creation time.
        var alerts = await db.Alerts
            .Where(alert => alert.IncidentType == "crab_molting"
                && alert.SourceType == "Box"
                && alert.CreatedAt <= cutoff
                && (alert.Status == AlertStatus.Active
                    || alert.Status == AlertStatus.Acknowledged
                    || alert.Status == AlertStatus.InProgress))
            .ToListAsync(ct);

        if (alerts.Count > 0)
        {
            var activeBoxIds = await db.Crabs
                .Where(crab => crab.BoxId.HasValue && crab.Status == CrabStatus.Molting
                    && crab.MoltingStartedAt > cutoff)
                .Select(crab => crab.BoxId!.Value)
                .Distinct()
                .ToListAsync(ct);
            var activeBoxes = activeBoxIds.ToHashSet();
            foreach (var alert in alerts)
            {
                if (Guid.TryParse(alert.SourceId, out var boxId) && activeBoxes.Contains(boxId))
                    continue;

                alert.Status = AlertStatus.Resolved;
                alert.ResolvedAt = now;
                alert.ResolutionReason = "Molting confirmation window expired";
            }
        }

        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync(ct);
    }
}
