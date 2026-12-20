using System.Data;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Services;

/// <summary>Retires only expired, unclaimed lot uploads. Failed storage deletions are retried.</summary>
public sealed class CrabLotTemporaryImageCleanupWorker(
    IServiceScopeFactory scopes, ILogger<CrabLotTemporaryImageCleanupWorker> logger) : BackgroundService
{
    private static TimeSpan Lifetime =>
        int.TryParse(Environment.GetEnvironmentVariable("CRABSENSE_LOT_IMAGE_TTL_HOURS"), out var hours)
            && hours is >= 1 and <= 168 ? TimeSpan.FromHours(hours) : TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await CleanAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogWarning(ex, "Temporary lot image cleanup will retry."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task CleanAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IInboundMediaStorage>();
        var cutoff = DateTime.UtcNow - Lifetime;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var expired = await db.MediaAssets.Where(x => x.RelatedEntityType == "CrabLotTemporary"
                && x.CreatedAt <= cutoff).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToListAsync(ct);
            foreach (var asset in expired)
            {
                asset.RelatedEntityType = "CrabLotTemporaryDeleted";
                asset.RelatedEntityId = null;
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        var deleted = await db.MediaAssets.Where(x => x.RelatedEntityType == "CrabLotTemporaryDeleted"
            && x.RelatedEntityId == null && x.Provider == storage.ProviderName).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToListAsync(ct);
        foreach (var asset in deleted)
        {
            try
            {
                await storage.DeleteAsync(asset.StorageKey, ct);
                db.MediaAssets.Remove(asset);
                await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                db.ChangeTracker.Clear();
                logger.LogWarning(ex, "Could not remove temporary lot image {ImageId}.", asset.Id);
            }
        }
    }
}
