using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;
namespace CrabSenseBE.Api.Services;

public sealed class RailAlertRetryWorker(IServiceScopeFactory scopes, ILogger<RailAlertRetryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var query = scopes.CreateScope();
                var database = query.ServiceProvider.GetRequiredService<AppDbContext>();
                var ids = await database.AiDetections
                    .Where(x => x.RailAlertPending).Select(x => x.Id).ToListAsync(ct);
                foreach (var id in ids)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<RailAiQueue>().DispatchPendingAsync(id, ct);
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Retrying rail alert {Id} later", id); }
                }
                // A successful image upload may precede an AI outage. Retry images without a saved result.
                var retryAfter = DateTime.UtcNow.AddMinutes(-5);
                var mediaIds = await database.MediaAssets.AsNoTracking()
                    .Where(x => x.Notes != null && x.Notes.StartsWith("rail-run:")
                        && x.CapturedAtUtc != null
                        && x.CrabId != null
                        && !database.AiDetections.Any(d => d.MediaId == x.Id
                            && d.InferenceJobId == null && d.Status == "completed")
                        && !database.AiDetections.Any(d => d.MediaId == x.Id
                            && d.InferenceJobId == null && d.Status == "failed"
                            && d.DetectedAt > retryAfter))
                    .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(100).ToListAsync(ct);
                foreach (var mediaId in mediaIds)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<RailAiQueue>().TryQueueAsync(mediaId, ct);
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Retrying rail AI for image {MediaId} later", mediaId); }
                }

                // A saved image without an AI result needs a visible operational alert.
                var escalationCutoff = DateTime.UtcNow.AddMinutes(-15);
                var failedMediaIds = await (from failed in database.AiDetections.AsNoTracking()
                    join media in database.MediaAssets.AsNoTracking() on failed.MediaId equals media.Id
                    where failed.InferenceJobId == null && failed.Status == "failed"
                        && media.Notes != null && media.Notes.StartsWith("rail-run:")
                        && media.CreatedAt <= escalationCutoff
                        && !database.AiDetections.Any(d => d.MediaId == media.Id
                            && d.InferenceJobId == null && d.Status == "completed")
                        && !database.Alerts.Any(a => a.IncidentType == RailAiQueue.AiFailedIncident
                            && a.SourceType == "MediaAsset" && a.SourceId == media.Id.ToString()
                            && (a.Status == AlertStatus.Active || a.Status == AlertStatus.Acknowledged
                                || a.Status == AlertStatus.InProgress)
                            && database.Notifications.Any(n => n.AlertId == a.Id && n.Channel == "in_app"))
                    orderby media.CreatedAt
                    select media.Id).Take(100).ToListAsync(ct);
                foreach (var mediaId in failedMediaIds)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<RailAiQueue>().EscalateFailureAsync(mediaId, ct);
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Cannot alert rail AI failure for image {MediaId}", mediaId); }
                }

                // Clear an earlier failure alert if an image eventually received an AI result.
                var recoveredIds = await (from alert in database.Alerts.AsNoTracking()
                    join media in database.MediaAssets.AsNoTracking() on alert.SourceId equals media.Id.ToString()
                    where alert.IncidentType == RailAiQueue.AiFailedIncident && alert.SourceType == "MediaAsset"
                        && (alert.Status == AlertStatus.Active || alert.Status == AlertStatus.Acknowledged
                            || alert.Status == AlertStatus.InProgress)
                        && database.AiDetections.Any(d => d.MediaId == media.Id
                            && d.InferenceJobId == null && d.Status == "completed")
                    select media.Id).Take(100).ToListAsync(ct);
                foreach (var mediaId in recoveredIds)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<IAlertService>().ClearAsync(
                            RailAiQueue.AiFailedIncident, "MediaAsset", mediaId.ToString("D"), ct);
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Cannot clear rail AI failure for image {MediaId}", mediaId); }
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Cannot load pending rail alerts"); }
        }
    }
}
