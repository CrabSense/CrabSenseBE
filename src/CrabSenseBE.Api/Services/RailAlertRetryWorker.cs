using CrabSenseBE.Infrastructure.Persistence;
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
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "Cannot load pending rail alerts"); }
        }
    }
}
