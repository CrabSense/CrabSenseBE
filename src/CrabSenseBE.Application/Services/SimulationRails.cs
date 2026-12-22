using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public sealed record RailOffset(decimal OffsetXmm = 0, decimal OffsetYmm = 0, decimal OffsetZmm = 0)
{
    internal void Apply(CameraRail rail)
    {
        // Keep the carriage within the end margins, and the lens ahead of the rack.
        if (Math.Abs(OffsetXmm) > 80 || OffsetYmm is < 0 or > 150 || Math.Abs(OffsetZmm) > 100)
            throw AppException.BadRequest("Độ lệch ngang từ −80 đến 80 mm, ra trước từ 0 đến 150 mm, cao từ −100 đến 100 mm.");
        rail.OffsetXmm = Math.Round(OffsetXmm, 2);
        rail.OffsetYmm = Math.Round(OffsetYmm, 2);
        rail.OffsetZmm = Math.Round(OffsetZmm, 2);
    }
}

public sealed record RailControllerChoice(Guid Id, string DeviceCode, string? KioskCode, bool Online);

public sealed partial class RailDesk
{
    public async Task<Guid> CreateSimulationAsync(Guid rowId, string? code, RailOffset? offset = null,
        CancellationToken ct = default)
    {
        try
        {
            return await _uow.ExecuteSerializableAsync(async token =>
            {
                var row = await _uow.FarmingRows.GetByIdAsync(rowId, token) ?? throw AppException.NotFound("FarmingRow");
                var actor = await RequireSimulationAdminAsync(row.FarmingAreaId, token);
                var area = await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, token);
                if (area?.IsActive != true || !row.IsActive)
                    throw AppException.Conflict("Hãy chọn khu và dãy đang hoạt động.");
                var frame = RowFrame.FromCounts(row.TierCount, row.ColumnCount)
                    ?? throw AppException.BadRequest("Hãy nhập số tầng và số cột của dãy trước khi tạo ray.");
                var name = string.IsNullOrWhiteSpace(code) ? $"RAY-{row.Code}" : code.Trim();
                if (name.Length > 40) throw AppException.BadRequest("Mã khung ray tối đa 40 ký tự.");
                if (await _uow.CameraRails.AnyAsync(r => r.FarmingRowId == row.Id, token))
                    throw AppException.Conflict("Dãy đã có khung ray.");
                if (await _uow.CameraRails.AnyAsync(r => r.FarmingAreaId == row.FarmingAreaId && r.Code == name, token))
                    throw AppException.Conflict("Mã ray đã được sử dụng trong khu.");
                var rail = new CameraRail
                {
                    Code = name, FarmingAreaId = row.FarmingAreaId, FarmingRowId = row.Id,
                    OperationMode = CameraRail.Simulation, SchedulePaused = true, CalibrationStatus = "NotRequired"
                };
                (offset ?? new RailOffset()).Apply(rail);
                var boxes = (await _uow.Boxes.FindAsync(b => b.FarmingRowId == row.Id, token)).ToList();
                _ = new BoxPositions(frame, boxes);
                await _uow.CameraRails.AddAsync(rail, token);
                await SimulationSlots.ReconcileAsync(_uow, rail, frame, boxes, token);
                await AuditAsync(actor.Id, rail.Id, "CreateSimulationRail", $"row={row.Id}", token);
                await _uow.SaveChangesAsync(token);
                return rail.Id;
            }, ct);
        }
        catch (Exception ex) when (ex.GetBaseException() is System.Data.Common.DbException { SqlState: "23505" or "40001" })
        {
            throw AppException.Conflict("Dãy hoặc mã ray vừa thay đổi. Hãy tải lại trước khi lưu.");
        }
    }

    private async Task<AppUser> RequireSimulationAdminAsync(Guid areaId, CancellationToken ct)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.FarmAdministrator) throw AppException.Forbidden("BR-73");
        await _areas.EnsureAsync(areaId, manage: true, ct);
        return actor;
    }

    private async Task<(AppUser, CameraRail)> RequireSimulationAsync(Guid id, CancellationToken ct)
    {
        var rail = await FindRailAsync(id, ct);
        var actor = await RequireSimulationAdminAsync(rail.FarmingAreaId, ct);
        if (rail.OperationMode != CameraRail.Simulation)
            throw AppException.Conflict("Thao tác này chỉ dành cho ray mô phỏng.");
        return (actor, rail);
    }

    // Read the mode inside the same transaction as the write. A stale simulation
    // dialog must never move or delete a rail another admin has just paired.
    private async Task ChangeSimulationAsync(Guid id, Func<AppUser, CameraRail, CancellationToken, Task> change,
        CancellationToken ct)
    {
        try
        {
            await _uow.ExecuteSerializableAsync(async token =>
            {
                var (actor, rail) = await RequireSimulationAsync(id, token);
                await change(actor, rail, token);
                await _uow.SaveChangesAsync(token);
                return id;
            }, ct);
        }
        catch (Exception ex) when (ex.GetBaseException() is System.Data.Common.DbException { SqlState: "23505" or "40001" })
        {
            throw AppException.Conflict("Ray hoặc controller vừa thay đổi. Hãy tải lại danh sách.");
        }
    }

    public Task SetSimulationOffsetAsync(Guid id, RailOffset offset, CancellationToken ct = default)
        => ChangeSimulationAsync(id, async (actor, rail, token) =>
        {
            offset.Apply(rail);
            await AuditAsync(actor.Id, id, "MoveSimulationRail", offset.ToString(), token);
        }, ct);

    public Task DeleteSimulationAsync(Guid id, CancellationToken ct = default)
        => ChangeSimulationAsync(id, async (actor, rail, token) =>
        {
            foreach (var slot in await _uow.RailBoxSlots.FindAsync(s => s.CameraRailId == id, token))
                _uow.RailBoxSlots.Remove(slot);
            _uow.CameraRails.Remove(rail);
            await AuditAsync(actor.Id, id, "DeleteSimulationRail", $"row={rail.FarmingRowId}", token);
        }, ct);

    // Farm admins can use approved boards in their area, including offline ones.
    // Never provision a new device or change its area/approval from this endpoint.
    private static bool IsRailController(Device device) =>
        device.Status != DeviceStatus.Maintenance && (device.EdgeState is "Approved" or "Online" or "Offline")
        && IsRailHardware(device);

    internal static bool IsRailHardware(Device device) =>
        !CameraConfiguration.IsCamera(device) && !string.IsNullOrWhiteSpace(device.DeviceCode)
        && (string.Equals(device.DeviceType, "esp32-rail", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(device.DeviceType, "esp32", StringComparison.OrdinalIgnoreCase)
                && (device.DeviceCode.StartsWith("RailCam-", StringComparison.OrdinalIgnoreCase)
                    || device.HardwareModel == "ESP32-P4, OV5647, TMC2209")));

    public async Task<IReadOnlyList<RailControllerChoice>> AvailableControllersAsync(Guid id, CancellationToken ct = default)
    {
        var (_, rail) = await RequireSimulationAsync(id, ct);
        var area = rail.FarmingAreaId;
        var devices = (await _uow.Devices.FindAsync(d => d.FarmingAreaId == area, ct))
            .Where(IsRailController).ToList();
        if (devices.Count == 0) return [];
        var ids = devices.Select(d => d.Id).ToArray();
        var used = (await _uow.CameraRails.FindAsync(r => r.ControllerDeviceId.HasValue
            && ids.Contains(r.ControllerDeviceId.Value), ct)).Select(r => r.ControllerDeviceId).ToHashSet();
        var kiosks = (await _uow.FarmKiosks.FindAsync(k => k.FarmingAreaId == area && k.Status != "Revoked", ct))
            .ToDictionary(k => k.Id, k => k.Code);
        var cutoff = DateTime.UtcNow.AddSeconds(-OnlineSeconds);
        return devices.Where(d => !used.Contains(d.Id) && (d.KioskId == null || kiosks.ContainsKey(d.KioskId.Value)))
            .OrderBy(d => d.DeviceCode)
            .Select(d => new RailControllerChoice(d.Id, d.DeviceCode,
                d.KioskId is Guid kiosk ? kiosks[kiosk] : null,
                d.Status == DeviceStatus.Online && d.LastSeenAt > cutoff)).ToList();
    }

    public Task PairControllerAsync(Guid id, Guid controllerDeviceId, CancellationToken ct = default)
        => ChangeSimulationAsync(id, async (actor, rail, token) =>
        {
            if (!rail.IsEnabled || rail.CurrentKind != null || rail.ControllerDeviceId != null)
                throw AppException.Conflict("Ray chưa sẵn sàng để ghép controller.");
            var device = await _uow.Devices.FirstOrDefaultAsync(d => d.Id == controllerDeviceId
                && d.FarmingAreaId == rail.FarmingAreaId, token);
            if (device == null || !IsRailController(device))
                throw AppException.Conflict("Hãy chọn controller ray đã duyệt trong cùng khu nuôi.");
            await CheckLinksAsync(id, rail.FarmingAreaId, device, rail.Code, device.KioskId, null, token,
                requireControllerKiosk: device.KioskId.HasValue);

            var row = rail.FarmingRowId is Guid rowId ? await _uow.FarmingRows.GetByIdAsync(rowId, token) : null;
            if (row == null || !row.IsActive || row.FarmingAreaId != rail.FarmingAreaId
                || (await _uow.FarmingAreas.GetByIdAsync(rail.FarmingAreaId, token))?.IsActive != true)
                throw AppException.Conflict("Hãy kiểm tra khu và dãy đang gắn ray.");
            var frame = RowFrame.FromCounts(row.TierCount, row.ColumnCount);
            if (frame == null || frame.Tiers != rail.TierCount || frame.Columns != rail.ColumnCount)
                throw AppException.Conflict("Số tầng hoặc cột của dãy không khớp với ray.");
            var boxes = (await _uow.Boxes.FindAsync(b => b.FarmingRowId == row.Id, token)).ToList();
            _ = new BoxPositions(frame, boxes);
            var placed = boxes.Where(b => b.TierNumber.HasValue).ToDictionary(b => b.Id);
            var slots = (await _uow.RailBoxSlots.FindAsync(s => s.CameraRailId == id, token)).ToList();
            if (slots.Count != placed.Count || slots.Any(s => !placed.TryGetValue(s.BoxId, out var b)
                || s.Tier + 1 != b.TierNumber || s.Column + 1 != b.ColumnNumber))
                throw AppException.Conflict("Vị trí hộp trên ray chưa khớp với dãy. Hãy kiểm tra lại trước khi ghép.");

            // Preserve the row, offsets, slot IDs and logical grid. Simulated
            // coordinates cannot be used as measured motor stops.
            foreach (var slot in slots)
            {
                slot.StopXmm = slot.StopZmm = null;
                slot.StopStatus = "missing";
            }
            rail.OperationMode = CameraRail.Hardware;
            rail.ControllerDeviceId = device.Id;
            rail.KioskId = device.KioskId;
            rail.CalibrationStatus = "Unverified";
            rail.SchedulePaused = true;
            rail.IsHomed = false;
            rail.LastHomedAt = null;
            rail.PositionXmm = rail.PositionZmm = null;
            await AuditAsync(actor.Id, id, "PairRailController", $"{Links(rail)};slots={slots.Count}", token);
        }, ct);
}

// Reuse the farming transaction and its in-memory post-edit list, including newly created boxes.
// Machine calibration and hardware slots are managed separately by the existing RailDesk.
internal static class SimulationSlots
{
    public static async Task SyncAsync(IUnitOfWork uow, FarmingRow row, IEnumerable<Box> boxes, CancellationToken ct)
    {
        var rail = await uow.CameraRails.FirstOrDefaultAsync(
            r => r.FarmingRowId == row.Id && r.OperationMode == CameraRail.Simulation, ct);
        if (rail != null && RowFrame.FromCounts(row.TierCount, row.ColumnCount) is { } frame)
            await ReconcileAsync(uow, rail, frame, boxes, ct);
    }

    public static async Task ReconcileAsync(IUnitOfWork uow, CameraRail rail, RowFrame frame, IEnumerable<Box> boxes, CancellationToken ct)
    {
        rail.TierCount = frame.Tiers;
        rail.ColumnCount = frame.Columns;
        var target = boxes.Where(b => b.FarmingRowId == rail.FarmingRowId && b.TierNumber.HasValue && b.ColumnNumber.HasValue)
            .ToDictionary(b => b.Id);
        var ids = target.Keys.ToArray();
        var slots = ids.Length == 0
            ? await uow.RailBoxSlots.FindAsync(s => s.CameraRailId == rail.Id, ct)
            : await uow.RailBoxSlots.FindAsync(s => s.CameraRailId == rail.Id || ids.Contains(s.BoxId), ct);
        foreach (var slot in slots)
        {
            if (slot.CameraRailId != rail.Id)
                throw AppException.Conflict("Có hộp đang thuộc khung ray khác. Hãy kiểm tra liên kết của hộp trước.");
            if (target.Remove(slot.BoxId, out var box)) SetCell(slot, box);
            else uow.RailBoxSlots.Remove(slot);
        }
        foreach (var box in target.Values)
        {
            var slot = new RailBoxSlot { CameraRailId = rail.Id, BoxId = box.Id };
            SetCell(slot, box);
            await uow.RailBoxSlots.AddAsync(slot, ct);
        }
    }

    private static void SetCell(RailBoxSlot slot, Box box)
    {
        // Boxes start at 1 at the bottom left; the rail API uses zero-based indices.
        slot.Tier = box.TierNumber!.Value - 1;
        slot.Column = box.ColumnNumber!.Value - 1;
    }
}
