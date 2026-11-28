using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public sealed record RailStatus(
    Guid Id,
    string Code,
    bool Homed,
    bool Error,
    bool SchedulePaused,
    decimal MaxX,
    decimal MaxZ,
    string? CurrentKind,
    Guid? CurrentBoxId,
    int Waiting);

/// <summary>
/// Ghi luật khung ray vào khu, hộp và bộ điều khiển đang có.
/// Không đưa lệnh tiến/lùi vào hàng rơ-le.
/// </summary>
public sealed class RailDesk
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;

    public RailDesk(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    public async Task<Guid> RegisterAsync(
        Guid areaId,
        Guid controllerId,
        string code,
        Guid? rowId,
        Guid? kioskId,
        CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        code = code.Trim();
        if (code.Length is 0 or > 40)
            throw AppException.BadRequest("Mã khung ray tối đa 40 ký tự.");
        if (await _uow.CameraRails.AnyAsync(x => x.Code == code, ct))
            throw AppException.Conflict("Mã khung ray đã có.");
        _ = await _uow.FarmingAreas.GetByIdAsync(areaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        var device = await _uow.Devices.GetByIdAsync(controllerId, ct)
            ?? throw AppException.NotFound("Device");
        if (device.FarmingAreaId != areaId)
            throw AppException.BadRequest("Bộ điều khiển không thuộc khu này.");
        if (await _uow.CameraRails.AnyAsync(x => x.ControllerDeviceId == controllerId, ct))
            throw AppException.Conflict("Bộ điều khiển đã gắn khung ray khác.");
        if (rowId is Guid row)
        {
            var farmingRow = await _uow.FarmingRows.GetByIdAsync(row, ct)
                ?? throw AppException.NotFound("FarmingRow");
            if (farmingRow.FarmingAreaId != areaId)
                throw AppException.BadRequest("Dãy không thuộc khu này.");
        }
        if (kioskId is Guid kiosk)
        {
            var farmKiosk = await _uow.FarmKiosks.GetByIdAsync(kiosk, ct)
                ?? throw AppException.NotFound("FarmKiosk");
            if (farmKiosk.FarmingAreaId != areaId)
                throw AppException.BadRequest("Kiosk không thuộc khu này.");
        }

        var rail = new CameraRail
        {
            FarmingAreaId = areaId,
            FarmingRowId = rowId,
            ControllerDeviceId = controllerId,
            KioskId = kioskId,
            Code = code
        };
        await _uow.CameraRails.AddAsync(rail, ct);
        await AuditAsync(actor.Id, rail.Id, "register", code, ct);
        await _uow.SaveChangesAsync(ct);
        return rail.Id;
    }

    public async Task<RailStatus> StatusAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await _areas.EnsureReadAsync(rail.FarmingAreaId, ct);
        var waiting = await _uow.RailCaptureRequests.CountAsync(
            x => x.CameraRailId == railId && x.Status == "waiting", ct);
        return new RailStatus(
            rail.Id, rail.Code, rail.IsHomed, rail.InError, rail.SchedulePaused,
            rail.MaxXmm, rail.MaxZmm, rail.CurrentKind, rail.CurrentBoxId, waiting);
    }

    public Task SetLimitsAsync(Guid railId, decimal maxX, decimal maxZ, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false, $"limits {maxX},{maxZ}",
            (rig, role) => rig.SetLimits(role, maxX, maxZ), ct);

    public async Task AssignSlotAsync(Guid railId, Guid boxId, int tier, int column, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await SameAreaBoxAsync(rail, boxId, ct);
        await ChangeAsync(railId, platform: false, manage: true, $"slot {boxId} {tier},{column}",
            (rig, role) => rig.AssignSlot(role, new RailSlot
            {
                BoxId = boxId,
                Tier = tier,
                Column = column
            }), ct);
    }

    public Task ConfirmStopAsync(Guid railId, Guid boxId, decimal x, decimal z, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false, $"stop {boxId} {x},{z}",
            (rig, role) => rig.ConfirmStop(role, boxId, x, z), ct);

    public Task HomeAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false, "home", (rig, role) =>
        {
            if (role != RailRole.SystemAdmin)
                return new RailDecision(false, "BR-73");
            rig.Home();
            return new RailDecision(true, "BR-73");
        }, ct);

    public Task RequestCaptureAsync(Guid railId, Guid boxId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: false, $"capture {boxId}",
            (rig, role) => rig.RequestImmediate(role, boxId, DateTime.UtcNow), ct);

    public Task PauseBoxAsync(Guid railId, Guid boxId, bool paused, string? reason, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: false, $"pause {boxId} {paused}",
            (rig, role) => rig.PauseBox(role, boxId, paused, reason), ct);

    private async Task ChangeAsync(
        Guid railId,
        bool platform,
        bool manage,
        string detail,
        Func<RailRig, RailRole, RailDecision> act,
        CancellationToken ct)
    {
        var actor = await RequireAsync(ct);
        var rail = await LoadRailAsync(railId, ct);
        if (platform)
        {
            if (actor.Role != UserRole.SystemAdministrator)
                throw AppException.Forbidden("BR-73");
        }
        else
            await _areas.EnsureAsync(rail.FarmingAreaId, manage, ct);

        var role = Map(actor.Role);
        var rig = await LoadRigAsync(rail, ct);
        var decision = act(rig, role);
        if (!decision.Ok)
            throw AppException.BadRequest(decision.Code);
        await SaveRigAsync(rail, rig, ct);
        await AuditAsync(actor.Id, rail.Id, decision.Code, detail, ct);
        await _uow.SaveChangesAsync(ct);
    }

    private async Task<RailRig> LoadRigAsync(CameraRail rail, CancellationToken ct)
    {
        var slots = await _uow.RailBoxSlots.FindAsync(x => x.CameraRailId == rail.Id, ct);
        var asks = await _uow.RailCaptureRequests.FindAsync(x => x.CameraRailId == rail.Id, ct);
        var rig = new RailRig();
        rig.Restore(
            rail.IsHomed,
            rail.InError,
            rail.SchedulePaused,
            rail.MaxXmm,
            rail.MaxZmm,
            rail.CurrentKind is null ? null : new RailWork
            {
                Kind = rail.CurrentKind,
                BoxId = rail.CurrentBoxId,
                Phase = rail.CurrentPhase ?? "moving",
                Attempts = rail.CurrentAttempts,
                GapRecorded = rail.CurrentGap
            },
            slots.Select(x => new RailSlot
            {
                BoxId = x.BoxId,
                Tier = x.Tier,
                Column = x.Column,
                Enabled = x.Enabled,
                Paused = x.Paused,
                PauseReason = x.PauseReason,
                StopX = x.StopXmm,
                StopZ = x.StopZmm,
                StopStatus = x.StopStatus
            }),
            asks.Select(x => new CaptureAsk
            {
                Id = x.Id,
                BoxId = x.BoxId,
                RequestedAt = x.RequestedAt,
                ExpiresAt = x.ExpiresAt,
                Status = x.Status
            }));
        return rig;
    }

    private async Task SaveRigAsync(CameraRail rail, RailRig rig, CancellationToken ct)
    {
        rail.IsHomed = rig.IsHomed;
        rail.InError = rig.InError;
        rail.SchedulePaused = rig.SchedulePaused;
        rail.MaxXmm = rig.MaxX;
        rail.MaxZmm = rig.MaxZ;
        rail.CurrentKind = rig.Current?.Kind;
        rail.CurrentBoxId = rig.Current?.BoxId;
        rail.CurrentPhase = rig.Current?.Phase;
        rail.CurrentAttempts = rig.Current?.Attempts ?? 0;
        rail.CurrentGap = rig.Current?.GapRecorded ?? false;
        _uow.CameraRails.Update(rail);

        var slots = (await _uow.RailBoxSlots.FindAsync(x => x.CameraRailId == rail.Id, ct)).ToList();
        var seen = new HashSet<Guid>();
        foreach (var slot in rig.Slots)
        {
            seen.Add(slot.BoxId);
            var row = slots.FirstOrDefault(x => x.BoxId == slot.BoxId);
            if (row is null)
            {
                await _uow.RailBoxSlots.AddAsync(new RailBoxSlot
                {
                    CameraRailId = rail.Id,
                    BoxId = slot.BoxId,
                    Tier = slot.Tier,
                    Column = slot.Column,
                    Enabled = slot.Enabled,
                    Paused = slot.Paused,
                    PauseReason = slot.PauseReason,
                    StopXmm = slot.StopX,
                    StopZmm = slot.StopZ,
                    StopStatus = slot.StopStatus
                }, ct);
                continue;
            }
            row.Tier = slot.Tier;
            row.Column = slot.Column;
            row.Enabled = slot.Enabled;
            row.Paused = slot.Paused;
            row.PauseReason = slot.PauseReason;
            row.StopXmm = slot.StopX;
            row.StopZmm = slot.StopZ;
            row.StopStatus = slot.StopStatus;
            _uow.RailBoxSlots.Update(row);
        }
        foreach (var row in slots.Where(x => !seen.Contains(x.BoxId)))
            _uow.RailBoxSlots.Remove(row);

        var asks = (await _uow.RailCaptureRequests.FindAsync(x => x.CameraRailId == rail.Id, ct)).ToList();
        var askIds = new HashSet<Guid>();
        foreach (var ask in rig.Waiting)
        {
            askIds.Add(ask.Id);
            var row = asks.FirstOrDefault(x => x.Id == ask.Id);
            if (row is null)
            {
                await _uow.RailCaptureRequests.AddAsync(new RailCaptureRequest
                {
                    Id = ask.Id,
                    CameraRailId = rail.Id,
                    BoxId = ask.BoxId,
                    RequestedAt = ask.RequestedAt,
                    ExpiresAt = ask.ExpiresAt,
                    Status = ask.Status
                }, ct);
                continue;
            }
            row.Status = ask.Status;
            _uow.RailCaptureRequests.Update(row);
        }
        foreach (var row in asks.Where(x => !askIds.Contains(x.Id)))
            _uow.RailCaptureRequests.Remove(row);
    }

    private async Task SameAreaBoxAsync(CameraRail rail, Guid boxId, CancellationToken ct)
    {
        var box = await _uow.Boxes.GetByIdAsync(boxId, ct) ?? throw AppException.NotFound("Box");
        var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct)
            ?? throw AppException.NotFound("FarmingRow");
        if (row.FarmingAreaId != rail.FarmingAreaId)
            throw AppException.BadRequest("Hộp không thuộc khu của khung ray.");
    }

    private async Task<CameraRail> LoadRailAsync(Guid railId, CancellationToken ct)
        => await _uow.CameraRails.GetByIdAsync(railId, ct) ?? throw AppException.NotFound("CameraRail");

    private async Task<AppUser> RequireAsync(CancellationToken ct)
        => await _areas.CurrentUserAsync(ct) ?? throw AppException.Unauthorized("Không xác định được người dùng.");

    private async Task AuditAsync(Guid userId, Guid railId, string action, string detail, CancellationToken ct)
    {
        await _uow.OperationLogs.AddAsync(new OperationLog
        {
            UserId = userId,
            Action = action,
            EntityType = "CameraRail",
            EntityId = railId,
            Details = detail
        }, ct);
    }

    private static RailRole Map(UserRole role) => role switch
    {
        UserRole.SystemAdministrator => RailRole.SystemAdmin,
        UserRole.FarmAdministrator => RailRole.FarmAdmin,
        UserRole.FarmManager => RailRole.FarmManager,
        _ => RailRole.Staff
    };
}
