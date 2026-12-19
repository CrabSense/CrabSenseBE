using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Services;

/// <summary>
/// Ảnh ray được lưu trước; sau đó thử xếp hàng AI runtime và chạy bộ nhận diện cua lột.
/// Lỗi ở một bộ AI không làm mất ảnh hoặc ngăn bộ còn lại chạy.
/// </summary>
public sealed class RailAiQueue(
    AppDbContext db,
    ILogger<RailAiQueue> logger,
    ICrabMoltingDetectionClient? molt = null,
    IMediaStorageService? storage = null,
    IAlertService? alerts = null)
{
    public const string MoltingIncident = "crab_molting";
    public const string AiFailedIncident = NotificationTypeCodes.RailAiFailed;

    public async Task<bool> TryQueueAsync(Guid mediaId, CancellationToken ct = default)
    {
        MediaAsset? media = null;
        try
        {
            media = await db.MediaAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == mediaId, ct);
            if (media is null)
                return false;
            if (!IsUsableImage(media))
            {
                logger.LogWarning("Ảnh ray {MediaId} không hợp lệ, không kết luận AI", mediaId);
                await RecordFailureAsync(media, "Ảnh không hợp lệ hoặc không đọc được metadata.", ct);
                return false;
            }
            if (media.BoxId is not Guid boxId || media.CrabId is not Guid crabId
                || media.CapturedAtUtc is not DateTime capturedAt
                || !await db.CrabBoxAllocations.AnyAsync(x => x.BoxId == boxId
                    && x.CrabId == crabId && x.StartTime <= capturedAt
                    && (x.EndTime == null || capturedAt < x.EndTime), ct))
            {
                await RecordFailureAsync(media, "Không xác định được đúng cua và hộp tại giờ chụp.", ct);
                return false;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Không kiểm tra được cua trong hộp của ảnh ray {MediaId}", mediaId);
            if (media is not null)
                await RecordFailureAsync(media, "Không kiểm tra được lịch sử cua trong hộp.", ct);
            return false;
        }

        var queued = await QueueLegacyJobAsync(media, ct);
        await DetectMoltingAsync(media, ct);
        return queued;
    }

    private async Task<bool> QueueLegacyJobAsync(MediaAsset media, CancellationToken ct)
    {
        var mediaId = media.Id;
        AiInferenceJob? job = null;
        try
        {
            if (media is not { DeviceId: Guid deviceId, BoxId: Guid boxId })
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
            var areaId = await (from box in db.Boxes
                                join row in db.FarmingRows on box.FarmingRowId equals row.Id
                                where box.Id == boxId
                                select (Guid?)row.FarmingAreaId).FirstOrDefaultAsync(ct);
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

    private async Task DetectMoltingAsync(MediaAsset media, CancellationToken ct)
    {
        if (molt is null || storage is null || media.BoxId is not Guid boxId)
            return;
        var mediaId = media.Id;
        try
        {
            if (await db.AiDetections.AnyAsync(
                    x => x.MediaId == mediaId && x.Status == "completed" && x.InferenceJobId == null, ct))
                return;
            var box = await db.Boxes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == boxId, ct);
            if (box is null)
                return;
            var row = await db.FarmingRows.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == box.FarmingRowId, ct);
            var areaId = row?.FarmingAreaId;
            var area = areaId is Guid id
                ? await db.FarmingAreas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
                : null;
            if (!media.IsShared)
                await storage.EnsurePrivateAccessAsync(media.StorageKey, ct);
            await using var image = await storage.DownloadAsync(media.StorageKey, ct);
            var result = await molt.DetectAsync(image, media.FileName, media.ContentType, ct);
            var detectionId = Guid.NewGuid();
            var annotationFolder = MediaStorageLayout.MoltingAnnotation(
                MediaFolderPath.Leaf(areaId, area?.Code),
                MediaFolderPath.Leaf(row?.Id, row?.Code),
                MediaFolderPath.Leaf(boxId, box.Code), media.CapturedAtUtc ?? media.CreatedAt);
            var annotationStorageKey = await AiAnnotationArchive.TrySaveAsync(
                storage, molt, detectionId, result.AnnotatedImageUrl, annotationFolder, media.IsShared, logger, ct);
            var detection = new AiDetection
            {
                Id = detectionId,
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
                    annotatedImageUrl = result.AnnotatedImageUrl,
                    annotationStorageKey,
                    annotationIsShared = media.IsShared
                }),
                RailAlertPending = result.Label == "molt" && media.CrabId.HasValue,
                Status = "completed",
                DetectedAt = DateTime.UtcNow
            };
            detection.ImagePath = $"/api/ai/detections/{detection.Id}/image";
            var failed = await db.AiDetections.FirstOrDefaultAsync(x => x.MediaId == mediaId
                && x.InferenceJobId == null && x.Status == "failed", ct);
            if (failed != null) db.AiDetections.Remove(failed);
            db.AiDetections.Add(detection);
            await db.SaveChangesAsync(ct);
            if (detection.RailAlertPending) await DispatchPendingAsync(detection.Id, ct);
            if (alerts is not null)
                await alerts.ClearAsync(AiFailedIncident, "MediaAsset", mediaId.ToString("D"), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Không gọi được AI cua lột cho ảnh {MediaId}", mediaId);
            await RecordFailureAsync(media, ex.Message, ct);
        }
    }

    private async Task RecordFailureAsync(MediaAsset media, string reason, CancellationToken ct)
    {
        try
        {
            if (await db.AiDetections.AnyAsync(x => x.MediaId == media.Id
                && x.InferenceJobId == null && x.Status == "completed", ct)) return;
            var failed = await db.AiDetections.FirstOrDefaultAsync(x => x.MediaId == media.Id
                && x.InferenceJobId == null && x.Status == "failed", ct);
            if (failed is null)
            {
                failed = new AiDetection { MediaId = media.Id, BoxId = media.BoxId,
                    CrabId = media.CrabId, Status = "failed", DetectionType = "molt" };
                db.AiDetections.Add(failed);
            }
            if (media.BoxId is Guid boxId)
                failed.FarmingAreaId = await (from box in db.Boxes.AsNoTracking()
                    join row in db.FarmingRows.AsNoTracking() on box.FarmingRowId equals row.Id
                    where box.Id == boxId
                    select (Guid?)row.FarmingAreaId).FirstOrDefaultAsync(ct);
            failed.ResultJson = JsonSerializer.Serialize(new { error = reason });
            failed.DetectedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Không ghi được lỗi AI của ảnh {MediaId}", media.Id);
        }
    }

    public async Task EscalateFailureAsync(Guid mediaId, CancellationToken ct)
    {
        if (alerts is null) return;
        var media = await db.MediaAssets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == mediaId, ct);
        if (media?.BoxId is not Guid boxId) return;
        var target = await (from box in db.Boxes.AsNoTracking()
            join row in db.FarmingRows.AsNoTracking() on box.FarmingRowId equals row.Id
            where box.Id == boxId
            select new { box.Code, row.FarmingAreaId }).SingleOrDefaultAsync(ct);
        if (target is null) return;
        await alerts.RaiseOnceAsync(AiFailedIncident, "MediaAsset", mediaId.ToString("D"),
            $"AI chưa phân tích được ảnh khung ray của hộp {target.Code} sau 15 phút. Kiểm tra ảnh và dịch vụ AI.",
            NotificationTypeCodes.RailAiFailed, target.FarmingAreaId,
            new Dictionary<string, string?> { ["box"] = target.Code, ["targetType"] = "box",
                ["targetId"] = boxId.ToString("D") }, ct);
    }

    public async Task DispatchPendingAsync(Guid id, CancellationToken ct)
    {
        if (alerts == null) return;
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct) : null;
        var record = await db.AiDetections.AsTracking().SingleAsync(x => x.Id == id, ct);
        if (!record.RailAlertPending) return;
        var media = await db.MediaAssets.SingleAsync(x => x.Id == record.MediaId, ct);
        var captured = media.CapturedAtUtc ?? media.CreatedAt;
        if (record.FarmingAreaId is Guid area && record.BoxId is Guid box && record.CrabId is Guid crab
            && captured > DateTime.UtcNow - AiMoltingCycle.Window
            && await db.Crabs.AnyAsync(AiMoltingCycle.ReviewableOccupant(box, crab, captured), ct))
        {
            var code = await db.Boxes.Where(x => x.Id == box).Select(x => x.Code).SingleAsync(ct);
            await alerts.RaiseOnceAsync(MoltingIncident, "Box", box.ToString("D"),
                "AI nghi cua lột tại hộp " + code + ". Chờ quản lý xác nhận.",
                NotificationTypeCodes.CrabMolting, record.FarmingAreaId,
                new Dictionary<string,string?> { ["box"] = code, ["crabId"] = crab.ToString(),
                    ["targetType"] = "box", ["targetId"] = box.ToString(),
                    ["detectedAtUtc"] = record.DetectedAt.ToString("O") }, ct);
            if (tx != null)
            {
                var source = box.ToString("D");
                var cutoff = DateTime.UtcNow - AiMoltingCycle.Window;
                var delivered = await (from alert in db.Alerts
                    join notice in db.Notifications on alert.Id equals notice.AlertId
                    where alert.SourceId == source && alert.FarmingAreaId == area
                        && alert.ReviewCrabId == crab && alert.IncidentType == MoltingIncident
                        && alert.CreatedAt > cutoff && notice.Channel == "in_app"
                        && notice.TypeCode == NotificationTypeCodes.CrabMolting && !notice.IsDismissed
                    select notice.Id).AnyAsync(ct);
                if (!delivered)
                    throw new InvalidOperationException("No manager inbox receipt for rail detection " + id);
            }
        }
        record.RailAlertPending = false;
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }

    internal static bool IsUsableImage(MediaAsset media)
        => media.Category == "image"
           && media.SizeBytes > 0
           && !string.IsNullOrWhiteSpace(media.StorageKey)
           && (string.IsNullOrWhiteSpace(media.ContentType)
               || media.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase));
}
