using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;

namespace CrabSenseBE.Application.Services;

// Coordinates in the request are a snapshot to detect edits, never a source of motor commands.
public sealed record RailPreviewTarget(Guid BoxId, int Tier, int Column, decimal X, decimal Z,
    DateTime LastHomedAt, int Count);

public sealed record RailPreviewStep(Guid RunId, Guid BoxId, string Phase,
    DateTime? TakenAt = null, string? JpegBase64 = null);

public sealed record RailPreviewPair(Guid BoxId, Guid PreviousRunId, Guid CurrentRunId, DateTime LastHomedAt,
    byte[] Previous, byte[] Current);

public sealed partial class RailDesk
{
    public async Task<RailPreviewStep> StartPreviewAsync(Guid railId, RailPreviewTarget target,
        RailPreviewStore preview, CancellationToken ct = default)
    {
        var runId = Guid.NewGuid();
        RailPoint point = default;
        try
        {
            await ChangeAsync(railId, true, (rig, role) =>
            {
                if (!rig.SchedulePaused || rig.Waiting.Any(w => w.Status == "waiting"))
                    return new(false, "Dừng lịch và xử lý các yêu cầu chụp đang chờ trước khi quét.");
                if (rig.Slots.Count != target.Count || rig.Slots.Count == 0
                    || rig.Slots.Any(s => !s.Enabled || s.Paused || s.StopStatus != "valid"
                        || s.StopX is not decimal x || s.StopZ is not decimal z || !rig.InsideSoftLimit(new(x, z)))
                    || rig.Slots.Select(s => (s.StopX, s.StopZ)).Distinct().Count() != rig.Slots.Count)
                    return new(false, "Kiểm tra số hộp, trạng thái chụp và điểm dừng của cả dãy.");
                var slot = rig.Slots.FirstOrDefault(s => s.BoxId == target.BoxId);
                if (slot == null || slot.Tier != target.Tier || slot.Column != target.Column
                    || slot.StopX != target.X || slot.StopZ != target.Z)
                    return new(false, "Vị trí hộp đã thay đổi. Tải lại dãy trước khi quét.");
                point = new(slot.StopX.Value, slot.StopZ.Value);
                // A goto has no capture job, BoxId, upload or AI processing.
                return rig.PointMove(role, point);
            }, ct, rail =>
            {
                if (rail.LastHomedAt != target.LastHomedAt)
                    throw AppException.Conflict("Gốc ray đã thay đổi. Tải lại dãy trước khi quét.");
                if (!preview.TryBeginVisit(railId, runId, target))
                    throw AppException.Conflict("Có lượt quét khác đang chờ ảnh trên ray này.");
                rail.TargetXmm = point.X;
                rail.TargetZmm = point.Z;
            }, rackStep: RackStep.BoxMove, newRunId: runId);
        }
        catch
        {
            preview.EndVisit(railId, runId);
            throw;
        }
        return new(runId, target.BoxId, "moving");
    }

    public async Task<RailPreviewStep> ReadPreviewAsync(Guid railId, Guid runId, RailPreviewStore preview,
        CancellationToken ct = default)
    {
        var (actor, rail) = await RequireSetupAsync(railId, ct);
        HardwareControlGuard.RequireRailEnabled(_configuration,
                rail.OperationMode == CameraRail.Hardware && rail.ControllerDeviceId.HasValue);
        var target = preview.Target(railId, runId)
            ?? throw AppException.Conflict("Lượt xem tạm đã kết thúc hoặc được thay thế.");
        var status = await MapStatusAsync(rail, 0, ct);
        if (!status.Online || !rail.IsHomed || rail.InError || rail.MotorsReleased
            || rail.LastHomedAt != target.LastHomedAt || !rail.SchedulePaused || rail.FarmingRowId == null)
            throw AppException.Conflict("Ray mất kết nối, đổi gốc hoặc chưa sẵn sàng. Kiểm tra lại trước khi tiếp tục.");
        // A report can commit between loading the rail and reading its open run.
        if (rail.CurrentKind == "goto" && (status.CurrentRunId == runId || status.CurrentRunId == null))
            return new(runId, target.BoxId, "moving");

        var run = await _uow.RailCaptureRuns.GetByIdAsync(runId, ct);
        if (rail.CurrentKind != null || run?.CameraRailId != railId || run.Kind != "goto"
            || run.Phase != "done" || run.FinishedAt is not DateTime arrived
            || rail.PositionXmm is not decimal x || Math.Abs(x - target.X) > 0.1m
            || rail.PositionZmm is not decimal z || Math.Abs(z - target.Z) > 0.1m)
            throw AppException.Conflict("Ray chưa xác nhận đúng điểm dừng hoặc lệnh đã bị hủy.");
        var elapsed = DateTime.UtcNow - arrived;
        if (elapsed < TimeSpan.FromMilliseconds(rail.SettleMs))
            return new(runId, target.BoxId, "settling");
        if (elapsed > TimeSpan.FromMilliseconds(rail.SettleMs) + TimeSpan.FromSeconds(45))
            throw AppException.Conflict("Quá thời gian chờ ảnh mới của hộp.");
        var slot = await _uow.RailBoxSlots.FirstOrDefaultAsync(
            s => s.CameraRailId == railId && s.BoxId == target.BoxId, ct);
        if (slot == null || !slot.Enabled || slot.Paused || slot.StopStatus != "valid"
            || slot.Tier != target.Tier || slot.Column != target.Column
            || slot.StopXmm != target.X || slot.StopZmm != target.Z)
            throw AppException.Conflict("Điểm dừng của hộp đã thay đổi trong lúc quét.");

        var frame = preview.RequestVisitFrame(railId, runId);
        if (frame != null)
        {
            var occupants = (await _uow.Crabs.FindAsync(AiMoltingCycle.ImageOccupant(target.BoxId, null), ct))
                .Where(c => c.StockedAt <= frame.TakenAt).Take(2).ToList();
            preview.MarkDelivered(railId, actor.Id, runId, target, frame.Jpeg,
                occupants.Count == 1 ? occupants[0].Id : null, frame.TakenAt);
        }
        return frame == null ? new(runId, target.BoxId, "waiting")
            : new(runId, target.BoxId, "ready", frame.TakenAt, Convert.ToBase64String(frame.Jpeg));
    }

    public async Task<PreviewMoltResult> ComparePreviewsAsync(Guid railId, RailPreviewPair pair,
        RailPreviewStore preview, ICrabMoltingDetectionClient detector, CancellationToken ct)
    {
        var (actor, rail) = await RequireSetupAsync(railId, ct);
        if (pair.Previous is not { Length: > 0 and <= RailPreviewStore.MaxBytes }
            || pair.Current is not { Length: > 0 and <= RailPreviewStore.MaxBytes }
            || !RailPreviewStore.IsJpeg(pair.Previous) || !RailPreviewStore.IsJpeg(pair.Current))
            throw AppException.BadRequest("Cần hai ảnh JPEG hợp lệ, tối đa 4 MB mỗi ảnh.");
        var target = preview.MatchedTarget(railId, actor.Id, pair);
        if (rail.FarmingRowId == null || rail.LastHomedAt != pair.LastHomedAt
            || pair.PreviousRunId == pair.CurrentRunId || target == null)
            throw AppException.Conflict("Cần hai ảnh mới nhất của cùng hộp, đúng thứ tự quét.");
        var slot = await _uow.RailBoxSlots.FirstOrDefaultAsync(
            s => s.CameraRailId == railId && s.BoxId == pair.BoxId, ct);
        if (slot == null || slot.StopStatus != "valid" || slot.Tier != target.Tier || slot.Column != target.Column
            || slot.StopXmm != target.X || slot.StopZmm != target.Z)
            throw AppException.Conflict("Hộp đã chuyển vị trí hoặc cần hiệu chuẩn lại.");
        var result = await detector.ComparePreviewAsync(pair.Previous, pair.Current, ct);
        preview.RecordComparison(railId, actor.Id, pair, result);
        return result;
    }

    public async Task EndPreviewAsync(Guid railId, Guid runId, RailPreviewStore preview, CancellationToken ct = default)
    {
        await EnsureSetupAsync(railId, ct);
        if (preview.Target(railId, runId) == null) return;
        await ChangeAsync(railId, true, (rig, role) => rig.Cancel(role), ct,
            rackStep: RackStep.Cancel, cancelRunId: runId);
        preview.EndVisit(railId, runId);
    }
}
