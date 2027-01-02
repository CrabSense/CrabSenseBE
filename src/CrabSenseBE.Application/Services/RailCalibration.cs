using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Services;

// Reference positions are the optical centres of the outer cells, in millimetres from home.
// Tiers start at the bottom. Empty corner cells can still be used to align a sparse rack.
public sealed record RailGridCalibration(
    int Tiers, int Columns, DateTime LastHomedAt,
    RailPoint? LowerLeft, RailPoint? LowerRight = null, RailPoint? UpperLeft = null)
{
    internal RailDecision Apply(RailRig rig, RailRole role)
    {
        if (role != RailRole.FarmAdmin)
            return new(false, "BR-73");
        if (Tiers < 1 || Columns < 1 || LowerLeft is not RailPoint origin
            || Columns > 1 && LowerRight == null || Tiers > 1 && UpperLeft == null)
            return new(false, "Chưa đủ mốc tâm ô của dãy.");
        if (rig.Slots.Count == 0)
            return new(false, "Dãy chưa có hộp để hiệu chuẩn.");
        var right = Columns > 1 ? LowerRight!.Value : origin;
        var top = Tiers > 1 ? UpperLeft!.Value : origin;
        foreach (var p in new[] { origin, right, top })
            if (!rig.InsideSoftLimit(p) || p.X != Math.Round(p.X, 2) || p.Z != Math.Round(p.Z, 2))
                return new(false, "Mốc phải nằm trong hành trình và có tối đa hai chữ số thập phân.");

        // Reject reversed axes and nearly parallel vectors, but allow a slightly skewed rack.
        if (Columns > 1 && right.X - origin.X <= Math.Abs(right.Z - origin.Z)
            || Tiers > 1 && top.Z - origin.Z <= Math.Abs(top.X - origin.X))
            return new(false, "Kiểm tra thứ tự mốc. X tăng sang phải và Z tăng lên trên.");

        RailPoint At(int tier, int column) =>
            RailRig.Interpolate(origin, right, top, column, tier, Tiers, Columns);
        if (!rig.InsideSoftLimit(At(Tiers - 1, Columns - 1)))
            return new(false, "Tâm ô trên cùng bên phải nằm ngoài hành trình.");

        var points = rig.Slots.Select(s => (Slot: s, Point: At(s.Tier, s.Column))).ToList();
        if (points.Any(p => !rig.InsideSoftLimit(p.Point))
            || points.Select(p => p.Point).Distinct().Count() != points.Count)
            return new(false, "Có điểm trùng nhau hoặc vượt hành trình. Kiểm tra lại các mốc.");
        foreach (var (slot, point) in points)
        {
            slot.StopX = point.X;
            slot.StopZ = point.Z;
            slot.StopStatus = "valid";
        }
        return new(true, "CalibrateRack");
    }
}

public sealed partial class RailDesk
{
    private enum RackStep { None, Home, MotorMode, Jog, Move, BoxMove, Teach, Grid, Settings, Cancel, StandaloneOnly }

    internal static bool LeavesOpenLimits(CameraRail rail) => LeavesOpenLimits(rail, rail.TargetXmm, rail.TargetZmm);

    private static bool LeavesOpenLimits(CameraRail rail, decimal? destinationX, decimal? destinationZ)
    {
        return rail.FarmingRowId.HasValue && rail.IsHomed
            && rail.LimitOpen is > 0 and <= 15 && rail.LimitOpen is int mask
            && rail.PositionXmm is decimal x && rail.PositionZmm is decimal z
            && destinationX is decimal targetX && destinationZ is decimal targetZ
            && ((mask & 1) == 0 || targetX > x) && ((mask & 2) == 0 || targetX < x)
            && ((mask & 4) == 0 || targetZ > z) && ((mask & 8) == 0 || targetZ < z);
    }

    // Same tolerance used by the Kiosk before taking a photo.
    private static bool ArrivedAtTarget(CameraRail rail, RailReport report)
    {
        if (report.X is not (>= 0 and <= 999999) || report.Z is not (>= 0 and <= 999999)) return false;
        if (rail.CurrentKind == "home") return report.X == 0 && report.Z == 0;
        return rail.TargetXmm is decimal x && rail.TargetZmm is decimal z
            && Math.Abs(report.X.Value - x) <= 0.1m && Math.Abs(report.Z.Value - z) <= 0.1m;
    }

    public Task CalibrateGridAsync(Guid railId, RailGridCalibration grid, CancellationToken ct = default)
        => ChangeAsync(railId, true, (rig, role) => grid.Apply(rig, role), ct,
            rail =>
            {
                if (rail.LastHomedAt != grid.LastHomedAt || rail.TierCount != grid.Tiers || rail.ColumnCount != grid.Columns)
                    throw AppException.Conflict("Gốc hoặc kích thước dãy đã thay đổi. Đo lại các mốc.");
            }, rackStep: RackStep.Grid);

    // Resolve the target on the server so an old browser tab cannot send yesterday's coordinates.
    public Task MoveToBoxAsync(Guid railId, Guid boxId, CancellationToken ct = default)
    {
        RailPoint destination = default;
        return ChangeAsync(railId, true, (rig, role) =>
        {
            var slot = rig.Slots.FirstOrDefault(s => s.BoxId == boxId);
            if (slot is not { StopStatus: "valid", StopX: decimal x, StopZ: decimal z })
                return new(false, "Hộp chưa có điểm dừng hợp lệ trên ray này.");
            destination = new(x, z);
            return rig.PointMove(role, destination);
        }, ct, rail =>
        {
            rail.TargetXmm = destination.X;
            rail.TargetZmm = destination.Z;
        }, rackStep: RackStep.BoxMove);
    }

    private async Task CheckRackStepAsync(CameraRail rail, RailRig rig, RackStep step, RailRole role, CancellationToken ct)
    {
        if (step == RackStep.None) return;
        if (role != RailRole.FarmAdmin) throw AppException.Forbidden("BR-73");
        if (rail.FarmingRowId is not Guid rowId)
        {
            if (step is RackStep.Grid or RackStep.BoxMove)
                throw AppException.BadRequest("Chọn ray đã gắn với dãy.");
            return;
        }
        if (step == RackStep.Cancel)
        {
            if (rig.Current?.Kind == "goto" && rig.Current.Phase == "received") rig.LoseOrigin();
            return;
        }
        if (step == RackStep.StandaloneOnly)
            throw AppException.Conflict("Ray theo dãy cần lệnh về gốc và tọa độ được controller xác nhận.");
        if (rig.Current != null && !(step == RackStep.Home && rig.Current.Phase == "limit_wait"))
            throw AppException.Conflict("BR-78");
        if (step == RackStep.Settings) return;
        HardwareControlGuard.RequireRailEnabled(_configuration,
                rail.OperationMode == CameraRail.Hardware && rail.ControllerDeviceId.HasValue);
        if (!(await MapStatusAsync(rail, 0, ct)).Online)
            throw AppException.Conflict("Chờ Kiosk và controller của ray trực tuyến.");
        if (step == RackStep.MotorMode) return;
        if (rig.MotorsReleased) throw AppException.Conflict(RailRig.ReleasedMessage);
        if (step == RackStep.Jog) return;
        if (step == RackStep.Home)
        {
            rig.StopSchedule(role);
            return;
        }
        if (!rig.IsHomed || rig.InError || rail.LastHomedAt == null)
            throw AppException.Conflict("Đưa ray về gốc và chờ controller xác nhận trước.");
        if (rig.MaxX <= 0 || rig.MaxZ <= 0)
            throw AppException.Conflict("Chưa đặt hành trình X và Z của ray.");
        if (step == RackStep.Move) return;
        var row = await _uow.FarmingRows.GetByIdAsync(rowId, ct);
        var boxes = (await _uow.Boxes.FindAsync(b => b.FarmingRowId == rowId && b.TierNumber != null, ct))
            .ToDictionary(b => b.Id);
        if (row == null || !row.IsActive || row.FarmingAreaId != rail.FarmingAreaId
            || row.TierCount != rail.TierCount || row.ColumnCount != rail.ColumnCount
            || boxes.Count != rig.Slots.Count || rig.Slots.Any(s => !InsideLayout(rail, s.Tier, s.Column)
                || !boxes.TryGetValue(s.BoxId, out var box)
                || s.Tier + 1 != box.TierNumber || s.Column + 1 != box.ColumnNumber))
            throw AppException.Conflict("Vị trí hộp trên ray chưa khớp với dãy. Kiểm tra lại tầng và cột.");
    }

    private static string RackCalibrationStatus(RailRig rig)
    {
        var count = rig.Slots.Count(s => s.StopStatus == "valid" && s.StopX != null && s.StopZ != null);
        return count == 0 ? "Unverified" : count == rig.Slots.Count ? "Calibrated" : "Partial";
    }

    private async Task InvalidateRackAsync(CameraRail rail, CancellationToken ct)
    {
        if (rail.FarmingRowId == null) return;
        rail.CalibrationStatus = "Unverified";
        rail.SchedulePaused = true;
        foreach (var slot in await _uow.RailBoxSlots.FindAsync(s => s.CameraRailId == rail.Id, ct))
            if (slot.StopStatus == "valid") slot.StopStatus = "needs_check";
    }
}
