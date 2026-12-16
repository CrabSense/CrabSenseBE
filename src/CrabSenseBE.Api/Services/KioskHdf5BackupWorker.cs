using System.Security.Cryptography;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Services;

internal sealed class KioskHdf5BackupWorker(
    IServiceScopeFactory scopes, IConfiguration configuration, ILogger<KioskHdf5BackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (configuration.GetValue<bool>("Hdf5Archive:EnableDriveBackup"))
                    await CopyNextAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Sao lưu HDF5 lên Drive sẽ được thử lại");
            }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }

    private async Task CopyNextAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var drive = scope.ServiceProvider.GetRequiredService<IMediaStorageService>();
        if (drive.ProviderName != "GoogleDrive")
            return;

        var now = DateTime.UtcNow;
        var due = now.AddMinutes(-15);
        var eligible = db.KioskHdf5Files.Where(file =>
            file.BackedUpAt == null && (file.BackupAttemptedAt == null || file.BackupAttemptedAt < due));
        var id = await eligible.OrderBy(file => file.BackupAttemptedAt != null).ThenBy(file => file.BackupAttemptedAt).ThenBy(file => file.CreatedAt)
            .Select(file => file.Id).FirstOrDefaultAsync(ct);
        if (id == Guid.Empty || await eligible.Where(file => file.Id == id)
                .ExecuteUpdateAsync(update => update.SetProperty(file => file.BackupAttemptedAt, now), ct) != 1)
            return;

        var archive = await db.KioskHdf5Files.SingleAsync(file => file.Id == id, ct);
        try
        {
            if (archive.DriveStorageKey is null)
            {
                var main = scope.ServiceProvider.GetRequiredService<IStorageService>();
                await using var source = await main.DownloadAsync("crabsense-hdf5", archive.ObjectName, ct);
                await VerifyAsync(source, archive, ct);
                source.Position = 0;
                var uploaded = await drive.UploadAsync(source, archive.FileId.ToString("N") + ".h5",
                    "application/octet-stream", $"HDF5/Kiosks/{archive.KioskId:N}", ct, publicRead: false);
                archive.DriveStorageKey = uploaded.StorageKey;
                await db.SaveChangesAsync(ct);
            }

            await drive.EnsurePrivateAccessAsync(archive.DriveStorageKey, ct);
            await using var copy = await drive.DownloadAsync(archive.DriveStorageKey, ct);
            try { await VerifyAsync(copy, archive, ct); }
            catch (InvalidDataException)
            {
                // A verified mismatch requires a fresh copy on the next attempt.
                archive.DriveStorageKey = null;
                throw;
            }
            archive.BackedUpAt = DateTime.UtcNow;
            archive.BackupFailed = false;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            archive.BackupFailed = true;
            await db.SaveChangesAsync(ct);
            logger.LogWarning(ex, "Sao lưu HDF5 chưa xác minh được cho file {FileId}", id);
        }
    }

    internal static async Task VerifyAsync(Stream stream, KioskHdf5File archive, CancellationToken ct)
    {
        if (stream.Length != archive.FileSizeBytes)
            throw new InvalidDataException("Kích thước bản sao HDF5 không khớp.");
        var digest = await SHA256.HashDataAsync(stream, ct);
        if (!CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(archive.Sha256)))
            throw new InvalidDataException("SHA-256 bản sao HDF5 không khớp.");
    }
}
