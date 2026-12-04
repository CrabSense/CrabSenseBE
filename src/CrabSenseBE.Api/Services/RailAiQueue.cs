using System.Text.Json;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Services;

/// <summary>
/// 2026-12-04 21:10 (+07): ảnh khung ray lưu xong thì gọi API AI cua lột (DetectAsync).
/// Label molt → cảnh báo GET /api/alerts (RaiseOnceAsync, cùng API desktop manager) và cập nhật cua.
/// Hàng AiInferenceJob cũ giữ: chỉ khi camera gán đúng một dịch vụ runtime Online.
/// Lỗi AI không làm hỏng lượt chụp.
/// </summary>
public sealed class RailAiQueue(
    AppDbContext db,
    ILogger<RailAiQueue> logger,
    ICrabMoltingDetectionClient? molt = null,
    IMediaStorageService? storage = null,
    IAlertService? alerts = null)
{
    public const string MoltingIncident = "crab_molting";

    public async Task<bool> TryQueueAsync(Guid mediaId, CancellationToken ct = default)
    {
        var queued = await QueueLegacyJobAsync(mediaId, ct);
        await DetectMoltingAsync(mediaId, ct);
        return queued;
    }

    private async Task<bool> QueueLegacyJobAsync(Guid mediaId, CancellationToken ct)
    {
        AiInferenceJob? job = null;
        try
        {
            var media = await db.MediaAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == mediaId, ct);
            if (media is not { Category: "image", DeviceId: Guid deviceId, BoxId: Guid boxId })
                return false;
            var assigned = await (from assignment in db.AiCameraAssignments.AsNoTracking()
                                  join service in db.AiManagedServices.AsNoTracking() on assignment.AiServiceId equals service.Id
                                  where assignment.DeviceId == deviceId && service.IsEnabled
                                  select service).ToListAsync(ct);
            var ready = assigned.Where(x => AiRuntimeState.Health(x, DateTime.UtcNow) == "Online"
                && !x.Status.EndsWith("Requested")).ToList();
            if (ready.Count != 1)
                return false;
            var picked = ready[0];
            var model = await db.AiModelVersions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.AiServiceId == picked.Id && x.Version == picked.Version, ct);
            var areaId = await AreaOfBoxAsync(boxId, ct);
            if (model is null || areaId is null
                || await db.AiInferenceJobs.AnyAsync(
                    x => x.AiServiceId == picked.Id && x.MediaId == mediaId && x.ModelVersionId == model.Id, ct))
                return false;
            job = new AiInferenceJob
            {
                AiServiceId = picked.Id,
                ModelVersionId = model.Id,
                ModelVersion = model.Version,
                MediaId = mediaId,
                DeviceId = deviceId,
                BoxId = boxId,
                CrabId = media.CrabId,
                FarmingAreaId = areaId.Value,
                ConfidenceThreshold = picked.ConfidenceThreshold,
                FrameSamplingFps = picked.FrameSamplingFps,
                DetectionClassesJson = picked.DetectionClassesJson
            };
            db.AiInferenceJobs.Add(job);
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (job is not null)
                db.Entry(job).State = EntityState.Detached;
            logger.LogWarning(ex, "Không xếp được ảnh {MediaId} vào hàng AI", mediaId);
            return false;
        }
    }

    private async Task DetectMoltingAsync(Guid mediaId, CancellationToken ct)
    {
        if (molt is null || storage is null)
            return;
        try
        {
            var media = await db.MediaAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == mediaId, ct);
            if (media is not { Category: "image", BoxId: Guid boxId } || string.IsNullOrWhiteSpace(media.StorageKey))
                return;
            if (await db.AiDetections.AnyAsync(x => x.MediaId == mediaId && x.Status == "completed", ct))
                return;
            var box = await db.Boxes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == boxId, ct);
            if (box is null)
                return;
            var areaId = await AreaOfBoxAsync(boxId, ct);
            if (!media.IsShared)
                await storage.EnsurePrivateAccessAsync(media.StorageKey, ct);
            await using var image = await storage.DownloadAsync(media.StorageKey, ct);
            var result = await molt.DetectAsync(image, media.FileName, media.ContentType, ct);
            var detection = new AiDetection
            {
                FarmingAreaId = areaId,
                CrabId = media.CrabId,
                DeviceId = media.DeviceId,
                BoxId = boxId,
                MediaId = mediaId,
                ModelVersion = result.ModelVersion,
                DetectionType = result.Label,
                Confidence = result.Confidence,
                ResultJson = JsonSerializer.Serialize(new
                {
                    source = "crab-molting-detection-ai",
                    isModelInference = true,
                    predictedLabel = result.PredictedLabel,
                    confidence = result.Confidence,
                    modelVersion = result.ModelVersion,
                    annotatedImageUrl = result.AnnotatedImageUrl
                }),
                Status = "completed",
                DetectedAt = DateTime.UtcNow
            };
            detection.ImagePath = $"/api/ai/detections/{detection.Id}/image";
            db.AiDetections.Add(detection);
            if (result.Label == "molt")
                await MarkCrabMoltingAsync(boxId, media.CrabId, ct);
            await db.SaveChangesAsync(ct);
            if (result.Label == "molt" && alerts is not null)
            {
                await alerts.RaiseOnceAsync(
                    MoltingIncident,
                    "Box",
                    boxId.ToString("D"),
                    "AI nhận diện cua lột tại hộp " + box.Code + ".",
                    NotificationTypeCodes.System,
                    areaId,
                    new Dictionary<string, string?> { ["box"] = box.Code },
                    ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Không gọi được AI cua lột cho ảnh {MediaId}", mediaId);
        }
    }

    private async Task MarkCrabMoltingAsync(Guid boxId, Guid? crabId, CancellationToken ct)
    {
        var crab = crabId is Guid id
            ? await db.Crabs.FirstOrDefaultAsync(x => x.Id == id, ct)
            : await db.Crabs.Where(x => x.BoxId == boxId
                    && (x.Status == CrabStatus.Alive || x.Status == CrabStatus.Molting || x.Status == CrabStatus.Quarantined))
                .OrderByDescending(x => x.StockedAt)
                .FirstOrDefaultAsync(ct);
        if (crab is null)
            return;
        crab.Status = CrabStatus.Molting;
        crab.Condition = CrabCondition.Molting;
        crab.MoltingStage = "molting";
        crab.UpdatedAt = DateTime.UtcNow;
    }

    private Task<Guid?> AreaOfBoxAsync(Guid boxId, CancellationToken ct)
        => (from b in db.Boxes
            join row in db.FarmingRows on b.FarmingRowId equals row.Id
            where b.Id == boxId
            select (Guid?)row.FarmingAreaId).FirstOrDefaultAsync(ct);
}
