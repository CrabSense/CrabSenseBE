using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Ops;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public class AiOpsService : IAiOpsService
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;
    private readonly MediaAssetAreaGuard _mediaAreas;
    private readonly IMediaStorageService? _mediaStorage;
    private readonly ICrabMoltingDetectionClient? _moltingDetector;
    private readonly IAlertService? _alerts;
    private readonly ILogger<AiOpsService>? _logger;

    internal const string MoltingIncident = "crab_molting";

    public AiOpsService(
        IUnitOfWork uow,
        ICurrentUserService? currentUser = null,
        IMediaStorageService? mediaStorage = null,
        ICrabMoltingDetectionClient? moltingDetector = null,
        IAlertService? alerts = null,
        ILogger<AiOpsService>? logger = null)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
        _mediaAreas = new MediaAssetAreaGuard(uow, currentUser);
        _mediaStorage = mediaStorage;
        _moltingDetector = moltingDetector;
        _alerts = alerts;
        _logger = logger;
    }

    public async Task<ApiResponse<AiDetectionDto>> AnalyzeAsync(
        AiAnalyzeRequest req, CancellationToken ct = default)
    {
        var mediaId = req.MediaId ?? req.VideoId;
        MediaAsset? media = null;
        if (mediaId is Guid mid && mid != Guid.Empty)
        {
            media = await _uow.MediaAssets.GetByIdAsync(mid, ct)
                ?? throw AppException.NotFound("MediaAsset");
            await _mediaAreas.EnsureAsync(media, ct);
        }

        var boxId = req.BoxId ?? media?.BoxId;
        Box? box = null;
        if (boxId is Guid bid && bid != Guid.Empty)
        {
            box = await _uow.Boxes.GetByIdAsync(bid, ct) ?? throw AppException.NotFound("Box");
            await _areas.EnsureBoxAsync(bid, manage: false, ct);
            if (media?.BoxId is Guid mediaBoxId && mediaBoxId != bid)
                throw AppException.BadRequest("MediaId không thuộc BoxId được yêu cầu.");
            if (media is not null)
            {
                await _mediaAreas.EnsureAsync(new MediaAsset
                {
                    BoxId = bid,
                    CrabId = media.CrabId,
                    DeviceId = media.DeviceId,
                    RelatedEntityType = media.RelatedEntityType,
                    RelatedEntityId = media.RelatedEntityId
                }, ct);
            }
        }
        if (box is null && media is null)
            throw AppException.BadRequest("BoxId hoặc MediaId có liên kết khu là bắt buộc.");

        if (media is not null)
            return await AnalyzeImageAsync(media, box, boxId, ct);

        // Build recommendation from live farm signals (not image inference).
        var (detectionType, confidence, note, health) =
            await BuildHeuristicAsync(box, boxId, ct);

        // Camera ghi nhận: theo media; nếu không có → camera gắn dãy / camera tổng quan khu của hộp.
        FarmingRow? row = box is not null ? await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct) : null;
        var deviceId = media?.DeviceId;
        if (deviceId is null && row is not null)
            deviceId = PickCamera(await _uow.Devices.GetAllAsync(ct), row)?.Id;
        // Cua đang ở trong hộp tại thời điểm phân tích.
        Guid? crabId = null;
        if (boxId is Guid bx)
            crabId = (await _uow.Crabs.FindAsync(c => c.BoxId == bx, ct))
                .Where(c => c.Status is CrabStatus.Alive or CrabStatus.Molting or CrabStatus.Quarantined)
                .OrderByDescending(c => c.StockedAt)
                .FirstOrDefault()?.Id;

        var detection = new AiDetection
        {
            CrabId = crabId,
            BoxId = boxId,
            MediaId = media?.Id,
            DeviceId = deviceId,
            ModelVersion = "crabsense-heuristic-v1",
            DetectionType = detectionType,
            Confidence = 0, // no model inference was performed
            Status = "completed",
            DetectedAt = DateTime.UtcNow,
            ImagePath = media?.WebViewLink ?? media?.StorageKey,
            ResultJson = JsonSerializer.Serialize(new
            {
                moltingLikely = detectionType.Contains("molt", StringComparison.OrdinalIgnoreCase),
                health,
                note,
                boxId,
                mediaId = media?.Id,
                source = "rules-engine",
                isModelInference = false,
                ruleScore = confidence,
                scoreMeaning = "rule-score-not-model-confidence"
            })
        };

        await _uow.AiDetections.AddAsync(detection, ct);
        await _uow.SaveChangesAsync(ct);

        Device? dev = deviceId is Guid did ? await _uow.Devices.GetByIdAsync(did, ct) : null;
        Crab? crab = crabId is Guid cid ? await _uow.Crabs.GetByIdAsync(cid, ct) : null;
        return ApiResponse<AiDetectionDto>.Ok(Map(detection, dev, box, row, crab), "Đã đánh giá trạng thái hiện tại bằng quy tắc; không phải AI nhận diện ảnh.");
    }

    private async Task<ApiResponse<AiDetectionDto>> AnalyzeImageAsync(
        MediaAsset media, Box? box, Guid? boxId, CancellationToken ct)
    {
        var contentType = media.ContentType.Trim();
        if (media.Category != "image" || media.SizeBytes <= 0 || media.SizeBytes > 10L * 1024 * 1024 ||
            !(contentType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase) ||
              contentType.Equals("image/png", StringComparison.OrdinalIgnoreCase) ||
              contentType.Equals("image/webp", StringComparison.OrdinalIgnoreCase)))
            throw AppException.BadRequest("AI nhận diện cua lột chỉ nhận ảnh JPEG, PNG hoặc WebP tối đa 10 MB.");
        if (box is null || boxId is null)
            throw AppException.BadRequest("Ảnh nhận diện cua lột phải được liên kết với một hộp.");
        var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct)
            ?? throw AppException.NotFound("Farming row");
        await _areas.EnsureAsync(row.FarmingAreaId, manage: false, ct);
        if (media.CrabId is not Guid imageCrabId)
            throw AppException.Conflict("Ảnh chưa gắn mã cua. Chọn đúng cua của hộp trước khi phân tích AI.");
        var observedAt = media.CapturedAtUtc ?? media.CreatedAt;
        if (!await _uow.CrabBoxAllocations.AnyAsync(a => a.BoxId == box.Id
            && a.CrabId == imageCrabId && a.StartTime <= observedAt
            && (a.EndTime == null || observedAt < a.EndTime), ct))
            throw AppException.Conflict("Cua trong ảnh không thuộc hộp tại thời điểm ghi nhận ảnh.");
        if (!await _uow.Crabs.AnyAsync(AiMoltingCycle.ImageOccupant(box.Id, media.CrabId), ct))
            throw AppException.Conflict("Hộp đang trống hoặc cua trong ảnh không còn ở hộp. Không gửi ảnh sang AI.");
        if (_mediaStorage is null || _moltingDetector is null)
            throw new AppException("Dịch vụ nhận diện cua lột chưa được cấu hình.", 503);

        if (!media.IsShared)
            await _mediaStorage.EnsurePrivateAccessAsync(media.StorageKey, ct);
        await using var image = await _mediaStorage.DownloadAsync(media.StorageKey, ct);
        var result = await _moltingDetector.DetectAsync(image, media.FileName, contentType, ct);
        var detectionId = Guid.NewGuid();
        var area = await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, ct);
        var annotationFolder = MediaStorageLayout.MoltingAnnotation(
            MediaFolderPath.Leaf(row.FarmingAreaId, area?.Code),
            MediaFolderPath.Leaf(row.Id, row.Code),
            MediaFolderPath.Leaf(box.Id, box.Code), media.CreatedAt);
        var annotationStorageKey = await AiAnnotationArchive.TrySaveAsync(
            _mediaStorage, _moltingDetector, detectionId, result.AnnotatedImageUrl, annotationFolder, media.IsShared, _logger, ct);

        var detection = new AiDetection
        {
            Id = detectionId,
            FarmingAreaId = row.FarmingAreaId,
            CrabId = media.CrabId,
            DeviceId = media.DeviceId,
            BoxId = box.Id,
            MediaId = media.Id,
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
                annotationIsShared = media.IsShared,
                // 2026-12-04 13:40 (+07): số object và xác suất để trang AI hiển thị như khi thử model.
                objectCount = result.ObjectCount,
                classifierMoltProbability = result.ClassifierMoltProbability,
                fusedMoltProbability = result.FusedMoltProbability,
                detections = result.Detections?.Select(box => new { className = box.ClassName, confidence = box.Confidence, xyxy = box.Xyxy })
            }),
            Status = "completed",
            DetectedAt = DateTime.UtcNow
        };
        detection.ImagePath = $"/api/ai/detections/{detection.Id}/image";
        await _uow.AiDetections.AddAsync(detection, ct);
        await _uow.SaveChangesAsync(ct);
        if (result.Label == "molt"
            && _alerts is not null
            && observedAt > DateTime.UtcNow - AiMoltingCycle.Window
            && await _uow.Crabs.AnyAsync(AiMoltingCycle.ReviewableOccupant(box.Id, imageCrabId, observedAt), ct))
        {
            await _alerts.RaiseOnceAsync(
                MoltingIncident,
                "Box",
                box.Id.ToString("D"),
                "AI nghi cua lột tại hộp " + box.Code + ". Chờ quản lý xác nhận.",
                NotificationTypeCodes.CrabMolting,
                row.FarmingAreaId,
                new Dictionary<string, string?> { ["crabId"] = media.CrabId?.ToString(), ["box"] = box.Code,
                    ["targetType"] = "box", ["targetId"] = box.Id.ToString("D"),
                    ["detectedAtUtc"] = detection.DetectedAt.ToString("O") },
                ct);
        }

        var device = media.DeviceId is Guid deviceId
            ? await _uow.Devices.GetByIdAsync(deviceId, ct)
            : null;
        var crab = media.CrabId is Guid crabId
            ? await _uow.Crabs.GetByIdAsync(crabId, ct)
            : null;
        return ApiResponse<AiDetectionDto>.Ok(
            Map(detection, device, box, row, crab),
            "Image analyzed by the crab molting detection service.");
    }

    public async Task<AiDetectionImage> GetDetectionImageAsync(Guid detectionId, CancellationToken ct = default)
    {
        if (detectionId == Guid.Empty)
            throw AppException.BadRequest("AI detection ID is required.");
        var detection = await _uow.AiDetections.GetByIdAsync(detectionId, ct)
            ?? throw AppException.NotFound("AI detection");

        if (detection.FarmingAreaId is Guid areaId)
            await _areas.EnsureReadAsync(areaId, ct);
        else if (detection.BoxId is Guid boxId)
        {
            var box = await _uow.Boxes.GetByIdAsync(boxId, ct)
                ?? throw AppException.NotFound("Box");
            var boxAreaId = await _areas.AreaIdOfBoxAsync(box, ct);
            await _areas.EnsureReadAsync(boxAreaId, ct);
        }
        else if (detection.MediaId is Guid mediaId)
        {
            var media = await _uow.MediaAssets.GetByIdAsync(mediaId, ct)
                ?? throw AppException.NotFound("MediaAsset");
            await _mediaAreas.EnsureAsync(media, ct);
        }
        else
            throw AppException.Forbidden("Không xác định được khu của AI detection.");

        if (string.IsNullOrWhiteSpace(detection.ResultJson))
            throw AppException.NotFoundMessage("Annotated image is not available for this detection.");

        string annotationUrl;
        string? storageKey;
        bool isShared;
        try
        {
            using var result = JsonDocument.Parse(detection.ResultJson);
            if (result.RootElement.ValueKind != JsonValueKind.Object ||
                !result.RootElement.TryGetProperty("annotatedImageUrl", out var url) ||
                url.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(url.GetString()))
                throw AppException.NotFoundMessage("Annotated image is not available for this detection.");
            annotationUrl = url.GetString()!;
            storageKey = result.RootElement.TryGetProperty("annotationStorageKey", out var key)
                && key.ValueKind == JsonValueKind.String ? key.GetString() : null;
            isShared = result.RootElement.TryGetProperty("annotationIsShared", out var shared)
                && shared.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            throw AppException.Conflict("Stored AI detection result is invalid.");
        }

        if (_mediaStorage is not null && !string.IsNullOrWhiteSpace(storageKey))
        {
            try
            {
                if (!isShared)
                    await _mediaStorage.EnsurePrivateAccessAsync(storageKey, ct);
                return new AiDetectionImage(await _mediaStorage.DownloadAsync(storageKey, ct), "image/jpeg");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.LogWarning(ex, "Could not load archived AI annotation for detection {DetectionId}", detectionId);
            }
        }

        var imageError = new AppException("Dịch vụ nhận diện cua lột chưa được cấu hình.", 503);
        if (_moltingDetector is not null)
        {
            try
            {
                var jpeg = await _moltingDetector.GetAnnotationAsync(annotationUrl, ct);
                return new AiDetectionImage(new MemoryStream(jpeg, writable: false), "image/jpeg");
            }
            catch (AppException ex) when (ex.StatusCode is 404 or 502 or 503)
            {
                imageError = ex;
                _logger?.LogWarning(ex, "Could not load upstream AI annotation for detection {DetectionId}", detectionId);
            }
        }

        if (_mediaStorage is null || detection.MediaId is not Guid originalId)
            throw imageError;

        var original = await _uow.MediaAssets.GetByIdAsync(originalId, ct);
        if (original is null || string.IsNullOrWhiteSpace(original.StorageKey))
            throw imageError;

        var originalType = original.ContentType.Trim().ToLowerInvariant();
        if (originalType is not ("image/jpeg" or "image/png" or "image/webp"))
            throw imageError;

        await _mediaAreas.EnsureAsync(original, ct);
        if (!original.IsShared)
            await _mediaStorage.EnsurePrivateAccessAsync(original.StorageKey, ct);
        return new AiDetectionImage(
            await _mediaStorage.DownloadAsync(original.StorageKey, ct), originalType, IsOriginal: true);
    }

    private async Task<(string type, decimal confidence, string note, string health)> BuildHeuristicAsync(
        Box? box, Guid? boxId, CancellationToken ct)
    {
        var detectionType = "health_check";
        var confidence = 0.72m;
        var health = "normal";
        var notes = new List<string>();

        if (box is not null)
        {
            var status = (box.Status ?? "").ToLowerInvariant();
            if (status is "molting")
            {
                detectionType = "molting";
                confidence = 0.88m;
                health = "stress";
                notes.Add($"Box {box.Code} đang ở trạng thái lột — kiểm tra softshell trước thu hoạch.");
            }
            else if (status is "quarantine")
            {
                detectionType = "quarantine_risk";
                confidence = 0.91m;
                health = "warning";
                notes.Add($"Box {box.Code} đang cách ly — ưu tiên kiểm tra sức khỏe cua.");
            }
            else if (status is "active" || box.IsOccupied)
            {
                detectionType = "occupancy_ok";
                confidence = 0.80m;
                notes.Add($"Box {box.Code} đang nuôi — theo dõi nước và lột định kỳ.");
            }
        }

        if (boxId is Guid bid && bid != Guid.Empty)
        {
            var crabs = (await _uow.Crabs.FindAsync(c => c.BoxId == bid, ct)).ToList();
            var live = crabs.Count(c =>
                c.Status is CrabStatus.Alive or CrabStatus.Molting or CrabStatus.Quarantined);
            if (live == 0)
            {
                detectionType = "empty_box";
                confidence = 0.86m;
                notes.Add("Không có cua sống trong hộp — xác nhận lại trước khi ghi nhận AI.");
            }
            else if (crabs.Any(c =>
                         string.Equals(c.MoltingStage, "softShell", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(c.MoltingStage, "softshell", StringComparison.OrdinalIgnoreCase)))
            {
                detectionType = "softshell";
                confidence = 0.84m;
                health = "stress";
                notes.Add("Phát hiện giai đoạn softshell — cân nhắc cửa sổ thu hoạch.");
            }
        }

        // Water / alert pressure from farming area
        if (box is not null)
        {
            var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct);
            if (row is not null)
            {
                var wsIds = (await _uow.WaterSystems.FindAsync(w => w.FarmingAreaId == row.FarmingAreaId, ct))
                    .Select(w => w.Id).ToHashSet();
                var sensorIds = (await _uow.Sensors.FindAsync(
                        s => s.WaterSystemId != null && wsIds.Contains(s.WaterSystemId.Value), ct))
                    .Select(s => s.Id).ToHashSet();
                var alertCount = (await _uow.Alerts.FindAsync(
                        a => a.Status == AlertStatus.Active && a.SensorId != null &&
                             sensorIds.Contains(a.SensorId.Value), ct))
                    .Count();
                if (alertCount > 0)
                {
                    confidence = Math.Min(0.95m, confidence + 0.05m);
                    health = health == "normal" ? "warning" : health;
                    notes.Add($"Có {alertCount} cảnh báo nước/sensor đang active — nên kiểm tra chất lượng nước.");
                    if (detectionType is "occupancy_ok" or "health_check")
                        detectionType = "water_alert";
                }
            }
        }

        if (notes.Count == 0)
            notes.Add("Phân tích dựa trên trạng thái hộp và tín hiệu trại hiện có.");

        return (detectionType, confidence, string.Join(" ", notes), health);
    }

    public async Task<ApiResponse<IEnumerable<AiDetectionDto>>> ListDetectionsAsync(
        Guid? boxId = null, Guid? mediaId = null, CancellationToken ct = default)
        => await ListDetectionsAsync(boxId, mediaId, null, null, ct);

    public async Task<ApiResponse<IEnumerable<AiDetectionDto>>> ListDetectionsAsync(
        Guid? boxId, Guid? mediaId, Guid? farmingAreaId, int? take, CancellationToken ct = default)
    {
        var q = (await _uow.AiDetections.GetAllAsync(ct)).AsEnumerable();
        if (boxId.HasValue)
            q = q.Where(d => d.BoxId == boxId.Value);
        if (mediaId.HasValue)
            q = q.Where(d => d.MediaId == mediaId.Value);

        var boxes = (await _uow.Boxes.GetAllAsync(ct)).ToDictionary(b => b.Id);
        var rows = (await _uow.FarmingRows.GetAllAsync(ct)).ToDictionary(r => r.Id);
        var devices = (await _uow.Devices.GetAllAsync(ct)).ToDictionary(d => d.Id);
        var allowedAreas = await _areas.SelectionAsync(farmingAreaId, ct);
        // Historical detections must never be relabeled with the current box occupant.
        var crabs = (await _uow.Crabs.GetAllAsync(ct)).ToDictionary(c => c.Id);

        Guid? AreaOf(AiDetection d)
        {
            if (d.FarmingAreaId is Guid capturedArea) return capturedArea;
            if (d.BoxId is Guid bid && boxes.TryGetValue(bid, out var b)
                && rows.TryGetValue(b.FarmingRowId, out var r))
                return r.FarmingAreaId;
            if (d.DeviceId is Guid did && devices.TryGetValue(did, out var dev))
                return dev.FarmingAreaId
                       ?? (dev.FarmingRowId is Guid rowId && rows.TryGetValue(rowId, out var deviceRow)
                           ? deviceRow.FarmingAreaId
                           : null);
            return null;
        }

        if (allowedAreas is not null)
            q = q.Where(d => AreaOf(d) is Guid areaId && allowedAreas.Contains(areaId));

        IEnumerable<AiDetection> ordered = q.OrderByDescending(d => d.DetectedAt);
        if (take is > 0) ordered = ordered.Take(take.Value);

        var list = ordered.Select(d =>
        {
            boxes.TryGetValue(d.BoxId ?? Guid.Empty, out var box);
            FarmingRow? row = null;
            if (box is not null) rows.TryGetValue(box.FarmingRowId, out row);
            devices.TryGetValue(d.DeviceId ?? Guid.Empty, out var dev);
            // Camera phụ trách: DeviceId của detection → camera gắn dãy → camera tổng quan khu.
            // Preserve the original camera for historical detections.
            Crab? crab = null;
            if (d.CrabId is Guid cid) crabs.TryGetValue(cid, out crab);
            return Map(d, dev, box, row, crab);
        }).ToList();
        return ApiResponse<IEnumerable<AiDetectionDto>>.Ok(list);
    }

    private static Device? PickCamera(IEnumerable<Device> devices, FarmingRow? row)
    {
        var cams = devices
            .Where(d => (d.DeviceType ?? "").Contains("cam", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (row is null) return null;
        return cams.FirstOrDefault(c => c.FarmingRowId == row.Id)
            ?? cams.Where(c => c.FarmingAreaId == row.FarmingAreaId && c.FarmingRowId == null)
                .OrderByDescending(c => c.LastSeenAt)
                .FirstOrDefault()
            ?? cams.FirstOrDefault(c => c.FarmingAreaId == row.FarmingAreaId);
    }

    public async Task<ApiResponse<object>> SubmitFeedbackAsync(
        AiFeedbackRequest req, Guid userId, CancellationToken ct = default)
    {
        var detectionId = req.AiDetectionId ?? req.DetectionId;
        if (detectionId is null || detectionId == Guid.Empty)
            throw AppException.BadRequest("AiDetectionId is required.");

        var detection = await _uow.AiDetections.GetByIdAsync(detectionId.Value, ct)
            ?? throw AppException.NotFound("AI detection");
        if (detection.FarmingAreaId is Guid capturedArea)
            await _areas.EnsureAsync(capturedArea, manage: false, ct);
        else if (detection.BoxId is Guid boxId)
            await _areas.EnsureBoxAsync(boxId, manage: false, ct);
        else if (detection.MediaId is Guid mediaId)
        {
            var media = await _uow.MediaAssets.GetByIdAsync(mediaId, ct)
                ?? throw AppException.NotFound("MediaAsset");
            await _mediaAreas.EnsureAsync(media, ct);
        }
        else
            throw AppException.Forbidden("Không xác định được khu của AI detection.");

        if (userId == Guid.Empty) throw AppException.Unauthorized();
        var feedback = new AiFeedback
        {
            AiDetectionId = detectionId.Value,
            UserId = userId,
            IsCorrect = req.AiAgreement ?? req.IsCorrect,
            CorrectLabel = req.CorrectLabel,
            Comment = req.Comment
        };
        await _uow.AiFeedbacks.AddAsync(feedback, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<object>.Ok(new { id = feedback.Id }, "Feedback saved.");
    }

    private static AiDetectionDto Map(
        AiDetection d, Device? dev = null, Box? box = null, FarmingRow? row = null, Crab? crab = null) => new(
        d.Id, d.BoxId, d.MediaId, d.DetectionType, d.Confidence,
        d.Status, d.ResultJson, d.DetectedAt, d.ModelVersion,
        dev?.Id ?? d.DeviceId, dev?.DeviceCode, d.ImagePath,
        box?.Code,
        crab?.Id ?? d.CrabId, crab is null ? null : (string.IsNullOrWhiteSpace(crab.Tag) ? crab.Code : crab.Tag),
        row?.Id, row?.Name, d.FarmingAreaId ?? row?.FarmingAreaId,
        d.InferenceJobId.HasValue || d.ModelVersion != "crabsense-heuristic-v1" ? "model" : "rules");
}
