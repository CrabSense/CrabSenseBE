using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Services;

/// <summary>
/// 2026-11-29 20:30 (+07): ảnh khung ray đưa vào AI nhận diện cua đã lột (UC-50).
/// Chỉ xếp hàng khi camera của khung được gán đúng một dịch vụ AI đang sẵn sàng.
/// Không xếp được thì ảnh vẫn được giữ, lượt chụp không bị coi là lỗi.
/// </summary>
public sealed class RailAiQueue(AppDbContext db, ILogger<RailAiQueue> logger)
{
    public async Task<bool> TryQueueAsync(Guid mediaId, CancellationToken ct = default)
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
}
