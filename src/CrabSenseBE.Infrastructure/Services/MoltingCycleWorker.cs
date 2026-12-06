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
                var cutoff = DateTime.UtcNow.AddHours(-3);

                var crabs = await db.Crabs
                    .Where(crab =>
                        crab.Status == CrabStatus.Molting
                        && crab.MoltingStartedAt.HasValue
                        && crab.MoltingStartedAt.Value <= cutoff)
                    .ToListAsync(ct);

                foreach (var crab in crabs)
                {
                    var oldStatus = crab.Status;
                    var oldCondition = crab.Condition;
                    crab.Status = CrabStatus.Alive;
                    crab.Condition = CrabCondition.Normal;
                    crab.MoltingStage = "hard-shell";
                    crab.MoltingStartedAt = null;
                    crab.UpdatedAt = DateTime.UtcNow;

                    db.CrabStatusHistories.Add(new CrabStatusHistory
                    {
                        CrabId = crab.Id,
                        OldStatus = oldStatus,
                        NewStatus = crab.Status,
                        OldCondition = oldCondition,
                        NewCondition = crab.Condition,
                        ChangedAt = DateTime.UtcNow,
                        Source = "molting-cycle",
                        Reason = "AI molting confirmation window expired after 3 hours"
                    });

                    if (crab.BoxId is Guid boxId)
                    {
                        var sourceId = boxId.ToString("D");
                        var alerts = await db.Alerts
                            .Where(alert =>
                                alert.IncidentType == "crab_molting"
                                && alert.SourceType == "Box"
                                && alert.SourceId == sourceId
                                && (alert.Status == AlertStatus.Active
                                    || alert.Status == AlertStatus.Acknowledged
                                    || alert.Status == AlertStatus.InProgress))
                            .ToListAsync(ct);
                        foreach (var alert in alerts)
                        {
                            alert.Status = AlertStatus.Resolved;
                            alert.ResolvedAt = DateTime.UtcNow;
                            alert.ResolutionReason = "Molting confirmation window expired";
                        }
                    }
                }

                if (crabs.Count > 0)
                    await db.SaveChangesAsync(ct);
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
}
