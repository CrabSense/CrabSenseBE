using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

internal static class WaterBenchReadGuard
{
    private const int MaxBytes = 55 * 1024;
    private static bool Digest(string? value) => value is not null &&
        Regex.IsMatch(value, @"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static AppException Invalid() => AppException.Conflict("WaterBench media integrity verification failed.");

    internal static async Task<string?> ExpectedDigestAsync(IUnitOfWork uow, MediaAsset asset, CancellationToken ct)
    {
        if (asset.Notes?.StartsWith("water-bench:", StringComparison.OrdinalIgnoreCase) != true)
            return null;
        var marker = asset.Notes.Split(':');
        if (marker.Length != 6 || marker[0] != "water-bench" ||
            !Guid.TryParseExact(marker[1], "N", out var station) || station == Guid.Empty ||
            !Regex.IsMatch(marker[2], @"\A[0-9a-f]{16}\z") ||
            !Regex.IsMatch(marker[3], @"\A[0-9a-f]{16}\z") ||
            marker[4] is not ("NO2" or "NO3" or "NH3") ||
            !int.TryParse(marker[5], out var capture) || capture is < 1 or > 65536 ||
            asset.IsShared || asset.Category != "image" || asset.ContentType != "image/jpeg" ||
            asset.Provider != "GoogleDrive" || asset.SizeBytes is <= 0 or > MaxBytes ||
            asset.DeviceId is null || asset.DeviceId == Guid.Empty || asset.RelatedEntityType != "device" ||
            asset.RelatedEntityId != asset.DeviceId || asset.BoxId != null || asset.CrabId != null)
            throw Invalid();
        var boot = marker[2];
        var batch = marker[3];
        var analyte = marker[4];
        var rows = (await uow.WaterBenchEvidence.FindAsync(r => r.Kind == "jpeg" &&
            r.StationId == station && r.BootId == boot && r.FirmwareBatchId == batch &&
            r.Analyte == analyte && r.CaptureId == capture, ct)).ToArray();
        if (rows.Length != 1) throw Invalid();
        var row = rows[0];
        if (row.Id == Guid.Empty || row.EventId == Guid.Empty || row.ConnectionId == Guid.Empty ||
            row.PayloadJson is null || row.PayloadJson.Length > 65536 ||
            !Digest(row.PayloadSha256) || Hash(Encoding.UTF8.GetBytes(row.PayloadJson)) != row.PayloadSha256)
            throw Invalid();
        try
        {
            using var doc = JsonDocument.Parse(row.PayloadJson);
            var root = doc.RootElement;
            var hash = root.GetProperty("sha256").GetString();
            if (root.GetProperty("mediaId").GetGuid() != asset.Id ||
                root.GetProperty("cameraId").GetGuid() != asset.DeviceId ||
                root.GetProperty("contract").GetString() != "water-bench-media-v1" ||
                root.GetProperty("configurationVersion").GetInt32() <= 0 || !Digest(hash))
                throw Invalid();
            return hash!;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw Invalid();
        }
    }

    internal static async Task<Stream> VerifyAsync(Stream source, long size, string expected, CancellationToken ct)
    {
        if (size is <= 0 or > MaxBytes || !Digest(expected)) throw Invalid();
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await source.ReadAsync(chunk.AsMemory(), ct)) != 0)
        {
            if (buffer.Length + count > size) throw Invalid();
            buffer.Write(chunk, 0, count);
        }
        var bytes = buffer.ToArray();
        if (bytes.LongLength != size || Hash(bytes) != expected) throw Invalid();
        return new MemoryStream(bytes, writable: false);
    }
}
