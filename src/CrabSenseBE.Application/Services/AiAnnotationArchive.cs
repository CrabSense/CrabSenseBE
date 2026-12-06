using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public static class AiAnnotationArchive
{
    public static async Task<string?> TrySaveAsync(
        IMediaStorageService storage,
        ICrabMoltingDetectionClient detector,
        Guid detectionId,
        string annotationUrl,
        string folder,
        bool isShared,
        ILogger? logger,
        CancellationToken ct)
    {
        try
        {
            var jpeg = await detector.GetAnnotationAsync(annotationUrl, ct);
            if (jpeg.Length == 0)
                return null;

            using var image = new MemoryStream(jpeg, writable: false);
            var saved = await storage.UploadAsync(
                image, $"molt-{detectionId:N}.jpg", "image/jpeg", folder, ct, publicRead: isShared);
            return saved.StorageKey;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Could not archive AI annotation for detection {DetectionId}", detectionId);
            return null;
        }
    }
}
