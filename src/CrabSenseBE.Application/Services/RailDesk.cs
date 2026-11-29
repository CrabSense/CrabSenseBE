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
    int Waiting,
    int Tiers,
    int Columns,
    int SpeedMmPerSec,
    int SettleMs,
    bool UseIrLamp,
    bool Gap,
    int CaptureRetries);

public sealed record RailJob(
    Guid RailId,
    string Kind,
    Guid? BoxId,
    decimal? X,
    decimal? Z,
    string? Phase,
    string? Axis,
    decimal? Distance);

public sealed record RailRunView(
    Guid Id,
    Guid? BoxId,
    string Kind,
    string Phase,
    int Attempts,
    bool Gap,
    DateTime StartedAt,
    DateTime? FinishedAt,
    Guid? MediaAssetId);

public sealed record RailScheduleView(
    Guid Id,
    int MinuteOfDay,
    string Days,
    bool Enabled);

public sealed record RailCaptureView(
    Guid Id,
    Guid RailId,
    Guid BoxId,
    string Status,
    DateTime RequestedAt,
    DateTime ExpiresAt);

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
        await AuditAsync(actor.Id, rail.Id, "register", "=> " + code, ct);
        await _uow.SaveChangesAsync(ct);
        return rail.Id;
    }

    public async Task<RailStatus> StatusAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await RequireViewAsync(rail.FarmingAreaId, ct);
        var waiting = await _uow.RailCaptureRequests.CountAsync(
            x => x.CameraRailId == railId && x.Status == "waiting", ct);
        return MapStatus(rail, waiting);
    }

    public Task SetLimitsAsync(Guid railId, decimal maxX, decimal maxZ, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, role) => rig.SetLimits(role, maxX, maxZ), ct);

    public async Task AssignSlotAsync(Guid railId, Guid boxId, int tier, int column, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await SameAreaBoxAsync(rail, boxId, ct);
        await ChangeAsync(railId, platform: false, manage: true,
            (rig, role) => rig.AssignSlot(role, new RailSlot
            {
                BoxId = boxId,
                Tier = tier,
                Column = column
            }), ct);
    }

    public Task ConfirmStopAsync(Guid railId, Guid boxId, decimal x, decimal z, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, role) => rig.ConfirmStop(role, boxId, x, z), ct);

    public Task HomeAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false, (rig, role) =>
        {
            if (role != RailRole.SystemAdmin)
                return new RailDecision(false, "BR-73");
            rig.Home();
            return new RailDecision(true, "BR-73");
        }, ct);

    public Task RequestCaptureAsync(Guid railId, Guid boxId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: false,
            (rig, role) => rig.RequestImmediate(role, boxId, DateTime.UtcNow), ct);

    public Task PauseBoxAsync(Guid railId, Guid boxId, bool paused, string? reason, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: false,
            (rig, role) => rig.PauseBox(role, boxId, paused, reason), ct);

    public async Task<IReadOnlyList<RailStatus>> ListAsync(CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        var rails = await _uow.CameraRails.GetAllAsync(ct);
        var visible = new List<RailStatus>();
        foreach (var rail in rails.OrderBy(x => x.Code))
        {
            var waiting = await _uow.RailCaptureRequests.CountAsync(
                x => x.CameraRailId == rail.Id && x.Status == "waiting", ct);
            visible.Add(MapStatus(rail, waiting));
        }
        return visible;
    }

    public Task MoveSlotAsync(Guid railId, Guid boxId, int tier, int column, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: true,
            (rig, role) => rig.MoveSlot(role, boxId, tier, column), ct);

    public Task SetEnabledAsync(Guid railId, Guid boxId, bool enabled, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: true,
            (rig, role) => rig.SetEnabled(role, boxId, enabled), ct);

    public Task SetLayoutAsync(Guid railId, int tiers, int columns, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: true,
            (rig, role) =>
            {
                if (tiers is < 1 or > 6 || columns is < 1 or > 8)
                    return new RailDecision(false, "BR-75");
                return rig.NoteLayout(role);
            },
            ct,
            rail =>
            {
                rail.TierCount = tiers;
                rail.ColumnCount = columns;
            });

    public async Task SetCaptureAsync(Guid railId, int speed, int settle, bool ir, int retries, CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        if (speed is < 1 or > 200 || settle is < 0 or > 5000 || retries is < 0 or > 5)
            throw AppException.BadRequest("BR-75");
        var rail = await LoadRailAsync(railId, ct);
        var before = $"{rail.SpeedMmPerSec},{rail.SettleMs},{rail.UseIrLamp},{rail.CaptureRetries}";
        rail.SpeedMmPerSec = speed;
        rail.SettleMs = settle;
        rail.UseIrLamp = ir;
        rail.CaptureRetries = retries;
        _uow.CameraRails.Update(rail);
        await AuditAsync(actor.Id, rail.Id, "BR-73", before + " => " + $"{speed},{settle},{ir},{retries}", ct);
        await _uow.SaveChangesAsync(ct);
    }

    public Task ResumeAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, role) => rig.ResumeSchedule(role), ct);

    public Task JogAsync(Guid railId, string axis, decimal distance, CancellationToken ct = default)
    {
        axis = axis.Trim().ToLowerInvariant();
        return ChangeAsync(railId, platform: true, manage: false,
            (rig, role) =>
            {
                if (axis is not ("x" or "z") || distance == 0 || Math.Abs(distance) > 2000)
                    return new RailDecision(false, "BR-75");
                return rig.ManualMove(role);
            },
            ct,
            rail =>
            {
                rail.JogAxis = axis;
                rail.JogDistanceMm = distance;
            });
    }

    public Task CancelAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, role) => rig.Cancel(role), ct);

    public Task InterpolateAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, role) => rig.FillFromCorners(role), ct);

    public async Task<RailStatus> StartNextAsync(Guid railId, CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        var rail = await LoadRailAsync(railId, ct);
        var rig = await LoadRigAsync(rail, ct);
        var before = Describe(rig);
        var schedules = await _uow.RailCaptureSchedules.FindAsync(x => x.CameraRailId == rail.Id, ct);
        var window = ScheduleWindow(schedules, DateTime.UtcNow);
        var decision = rig.StartNext(DateTime.UtcNow, window != null, window);
        if (!decision.Ok && decision.Code != "BR-90")
            throw AppException.BadRequest(decision.Code);
        await SaveRigAsync(rail, rig, ct);
        await SyncRunAsync(rail, rig, decision.Code, null, ct);
        await AuditAsync(actor.Id, rail.Id, decision.Code, before + " => " + Describe(rig), ct);
        await _uow.SaveChangesAsync(ct);
        var waiting = rig.Waiting.Count(x => x.Status == "waiting");
        return MapStatus(rail, waiting);
    }

    public Task MarkStoppedAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, _) => rig.MarkStoppedAtBox(), ct);

    public async Task AcceptImageAsync(Guid railId, Guid boxId, Guid? mediaId = null, CancellationToken ct = default)
    {
        if (mediaId is Guid id)
        {
            var media = await _uow.MediaAssets.GetByIdAsync(id, ct)
                ?? throw AppException.NotFound("MediaAsset");
            if (media.Category != "image" || media.BoxId != boxId)
                throw AppException.BadRequest("BR-77");
        }
        await ChangeAsync(railId, platform: true, manage: false,
            (rig, _) => rig.AcceptImage(boxId), ct, mediaId: mediaId);
    }

    public Task FailCaptureAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, _) => rig.FailCapture(), ct, saveCodes: "BR-84");

    public Task MotionFaultAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, _) => rig.MotionFault(), ct, saveCodes: "BR-85");

    public Task LostServerAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, _) => rig.KioskLostServer(), ct);

    public async Task<RailCaptureView> GetCaptureAsync(Guid requestId, CancellationToken ct = default)
    {
        var row = await _uow.RailCaptureRequests.GetByIdAsync(requestId, ct)
            ?? throw AppException.NotFound("RailCaptureRequest");
        var rail = await LoadRailAsync(row.CameraRailId, ct);
        await RequireViewAsync(rail.FarmingAreaId, ct);
        return new RailCaptureView(row.Id, row.CameraRailId, row.BoxId, row.Status, row.RequestedAt, row.ExpiresAt);
    }

    public Task CancelCaptureAsync(Guid railId, Guid requestId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: false,
            (rig, role) => rig.CancelAsk(role, requestId), ct);

    public async Task<Guid> AddScheduleAsync(Guid railId, int minuteOfDay, string days, CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        days = days.Trim();
        if (minuteOfDay is < 0 or > 1439 || days.Length != 7 || days.Any(ch => ch is not ('0' or '1')))
            throw AppException.BadRequest("BR-75");
        _ = await LoadRailAsync(railId, ct);
        var row = new RailCaptureSchedule
        {
            CameraRailId = railId,
            MinuteOfDay = minuteOfDay,
            Days = days
        };
        await _uow.RailCaptureSchedules.AddAsync(row, ct);
        await AuditAsync(actor.Id, railId, "BR-73", "=> schedule " + minuteOfDay, ct);
        await _uow.SaveChangesAsync(ct);
        return row.Id;
    }

    public async Task<IReadOnlyList<RailScheduleView>> SchedulesAsync(Guid railId, CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        _ = await LoadRailAsync(railId, ct);
        var rows = await _uow.RailCaptureSchedules.FindAsync(x => x.CameraRailId == railId, ct);
        return rows.OrderBy(x => x.MinuteOfDay)
            .Select(x => new RailScheduleView(x.Id, x.MinuteOfDay, x.Days, x.Enabled))
            .ToList();
    }

    public async Task UpdateScheduleAsync(
        Guid railId, Guid scheduleId, int minuteOfDay, string days, bool enabled, CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        days = days.Trim();
        if (minuteOfDay is < 0 or > 1439 || days.Length != 7 || days.Any(ch => ch is not ('0' or '1')))
            throw AppException.BadRequest("BR-75");
        var row = await _uow.RailCaptureSchedules.GetByIdAsync(scheduleId, ct)
            ?? throw AppException.NotFound("RailCaptureSchedule");
        if (row.CameraRailId != railId)
            throw AppException.NotFound("RailCaptureSchedule");
        var before = $"{row.MinuteOfDay},{row.Days},{row.Enabled}";
        row.MinuteOfDay = minuteOfDay;
        row.Days = days;
        row.Enabled = enabled;
        _uow.RailCaptureSchedules.Update(row);
        await AuditAsync(actor.Id, railId, "BR-73", before + " => " + $"{minuteOfDay},{days},{enabled}", ct);
        await _uow.SaveChangesAsync(ct);
    }

    public async Task DeleteScheduleAsync(Guid railId, Guid scheduleId, CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        var row = await _uow.RailCaptureSchedules.GetByIdAsync(scheduleId, ct)
            ?? throw AppException.NotFound("RailCaptureSchedule");
        if (row.CameraRailId != railId)
            throw AppException.NotFound("RailCaptureSchedule");
        _uow.RailCaptureSchedules.Remove(row);
        await AuditAsync(actor.Id, railId, "BR-73", row.MinuteOfDay + " => deleted", ct);
        await _uow.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RailRunView>> RunsAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await RequireViewAsync(rail.FarmingAreaId, ct);
        var rows = await _uow.RailCaptureRuns.FindAsync(x => x.CameraRailId == railId, ct);
        return rows.OrderByDescending(x => x.StartedAt)
            .Select(x => new RailRunView(x.Id, x.BoxId, x.Kind, x.Phase, x.Attempts, x.Gap, x.StartedAt, x.FinishedAt, x.MediaAssetId))
            .ToList();
    }

    public async Task<RailJob?> JobForDeviceAsync(string deviceCode, CancellationToken ct = default)
    {
        var code = deviceCode.Trim();
        var device = await _uow.Devices.FirstOrDefaultAsync(
            d => d.DeviceCode.ToLower() == code.ToLower(), ct);
        if (device is null)
            return null;
        var rail = await _uow.CameraRails.FirstOrDefaultAsync(x => x.ControllerDeviceId == device.Id, ct);
        if (rail?.CurrentKind is null)
            return null;
        var now = DateTime.UtcNow;
        if (rail.CurrentPhase is null or "moving")
        {
            rail.CurrentPhase = "received";
            rail.CurrentLeasedAt = now;
            _uow.CameraRails.Update(rail);
            await _uow.SaveChangesAsync(ct);
        }
        else if (rail.CurrentPhase == "received"
            && rail.CurrentLeasedAt is DateTime leased
            && now > leased.AddMinutes(5))
        {
            rail.CurrentPhase = "unknown";
            _uow.CameraRails.Update(rail);
            var moving = await _uow.RailCaptureRequests.FindAsync(
                x => x.CameraRailId == rail.Id && x.Status == "moving", ct);
            foreach (var ask in moving)
            {
                ask.Status = "unknown";
                _uow.RailCaptureRequests.Update(ask);
            }
            await _uow.SaveChangesAsync(ct);
        }
        decimal? x = null;
        decimal? z = null;
        if (rail.CurrentBoxId is Guid boxId)
        {
            var slot = await _uow.RailBoxSlots.FirstOrDefaultAsync(
                s => s.CameraRailId == rail.Id && s.BoxId == boxId, ct);
            x = slot?.StopXmm;
            z = slot?.StopZmm;
        }
        return new RailJob(
            rail.Id, rail.CurrentKind, rail.CurrentBoxId, x, z, rail.CurrentPhase,
            rail.CurrentKind == "manual" ? rail.JogAxis : null,
            rail.CurrentKind == "manual" ? rail.JogDistanceMm : null);
    }

    public async Task ReportFromDeviceAsync(string deviceCode, string evt, Guid? boxId, CancellationToken ct = default)
    {
        var code = deviceCode.Trim();
        var device = await _uow.Devices.FirstOrDefaultAsync(
            d => d.DeviceCode.ToLower() == code.ToLower(), ct)
            ?? throw AppException.NotFound("Device");
        var rail = await _uow.CameraRails.FirstOrDefaultAsync(x => x.ControllerDeviceId == device.Id, ct)
            ?? throw AppException.NotFound("CameraRail");
        var rig = await LoadRigAsync(rail, ct);
        var decision = evt switch
        {
            "stopped" => rig.MarkStoppedAtBox(),
            "image" when boxId is Guid id => rig.AcceptImage(id),
            "fail" => rig.FailCapture(),
            "fault" => rig.MotionFault(),
            "lost" => rig.KioskLostServer(),
            _ => throw AppException.BadRequest("BR-77")
        };
        if (!decision.Ok && decision.Code is not ("BR-84" or "BR-85"))
            throw AppException.BadRequest(decision.Code);
        await SaveRigAsync(rail, rig, ct);
        await SyncRunAsync(rail, rig, decision.Code, null, ct);
        await _uow.SaveChangesAsync(ct);
    }

    private async Task ChangeAsync(
        Guid railId,
        bool platform,
        bool manage,
        Func<RailRig, RailRole, RailDecision> act,
        CancellationToken ct,
        Action<CameraRail>? stamp = null,
        string? saveCodes = null,
        Guid? mediaId = null)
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
        var before = Describe(rig);
        var decision = act(rig, role);
        if (!decision.Ok && decision.Code != saveCodes)
            throw AppException.BadRequest(decision.Code);
        stamp?.Invoke(rail);
        await SaveRigAsync(rail, rig, ct);
        await SyncRunAsync(rail, rig, decision.Code, mediaId, ct);
        await AuditAsync(actor.Id, rail.Id, decision.Code, before + " => " + Describe(rig), ct);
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
            rail.CurrentGap,
            rail.MaxXmm,
            rail.MaxZmm,
            rail.CurrentKind is null ? null : new RailWork
            {
                Kind = rail.CurrentKind,
                BoxId = rail.CurrentBoxId,
                Phase = rail.CurrentPhase ?? "moving",
                Attempts = rail.CurrentAttempts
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
        rig.CaptureRetries = rail.CaptureRetries;
        rig.LoadRound(rail.ScheduleRound);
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
        rail.CurrentGap = rig.GapOpen;
        rail.ScheduleRound = rig.ExportRound();
        if (rig.Current?.Kind != "manual")
        {
            rail.JogAxis = null;
            rail.JogDistanceMm = null;
        }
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

    private async Task SyncRunAsync(CameraRail rail, RailRig rig, string code, Guid? mediaId, CancellationToken ct)
    {
        var open = (await _uow.RailCaptureRuns.FindAsync(
            x => x.CameraRailId == rail.Id && x.FinishedAt == null, ct)).FirstOrDefault();
        if (rig.Current != null)
        {
            if (open is null)
            {
                await _uow.RailCaptureRuns.AddAsync(new RailCaptureRun
                {
                    CameraRailId = rail.Id,
                    BoxId = rig.Current.BoxId,
                    Kind = rig.Current.Kind,
                    Phase = rig.Current.Phase,
                    Attempts = rig.Current.Attempts,
                    StartedAt = DateTime.UtcNow
                }, ct);
                return;
            }
            open.BoxId = rig.Current.BoxId;
            open.Kind = rig.Current.Kind;
            open.Phase = rig.Current.Phase;
            open.Attempts = rig.Current.Attempts;
            _uow.RailCaptureRuns.Update(open);
            return;
        }
        if (open is null)
            return;
        open.FinishedAt = DateTime.UtcNow;
        open.Gap = rig.GapOpen;
        open.Phase = code switch
        {
            "BR-77" => "done",
            "BR-84" => "gap",
            "BR-85" => "fault",
            "BR-86" => "lost",
            _ => "cleared"
        };
        open.MediaAssetId = mediaId;
        _uow.RailCaptureRuns.Update(open);
        if (open.Phase != "gap")
            return;
        await _uow.Alerts.AddAsync(new Alert
        {
            FarmingAreaId = rail.FarmingAreaId,
            IncidentType = "capture_gap",
            SourceType = "CameraRail",
            SourceId = rail.Id.ToString("N"),
            Message = "Khung ray " + rail.Code + " không chụp được sau số lần thử.",
            Severity = AlertSeverity.Warning,
            Status = AlertStatus.Active,
            OccurrenceCount = 1,
            LastOccurredAt = DateTime.UtcNow
        }, ct);
    }

    private async Task RequireViewAsync(Guid areaId, CancellationToken ct)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role == UserRole.SystemAdministrator)
            return;
        if (actor.Role != UserRole.FarmManager)
            throw AppException.Forbidden("BR-73");
        await _areas.EnsureAsync(areaId, manage: false, ct);
    }

    public async Task RunDueAsync(CancellationToken ct = default)
    {
        var rails = await _uow.CameraRails.GetAllAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var id in rails.Select(x => x.Id))
        {
            var rail = await LoadRailAsync(id, ct);
            var rig = await LoadRigAsync(rail, ct);
            var schedules = await _uow.RailCaptureSchedules.FindAsync(x => x.CameraRailId == rail.Id, ct);
            var window = ScheduleWindow(schedules, now);
            var decision = rig.StartNext(now, window != null, window);
            if (!decision.Ok)
                continue;
            await SaveRigAsync(rail, rig, ct);
            await SyncRunAsync(rail, rig, decision.Code, null, ct);
            await _uow.SaveChangesAsync(ct);
        }
    }

    internal static bool ScheduleAllows(IEnumerable<RailCaptureSchedule> rows, DateTime utc)
        => ScheduleWindow(rows, utc) != null;

    internal static string? ScheduleWindow(IEnumerable<RailCaptureSchedule> rows, DateTime utc)
    {
        var enabled = rows.Where(x => x.Enabled).ToList();
        if (enabled.Count == 0)
            return null;
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), FarmZone());
        var day = ((int)local.DayOfWeek + 6) % 7;
        var minute = local.Hour * 60 + local.Minute;
        var hit = enabled.FirstOrDefault(row => row.Days.Length == 7 && row.Days[day] == '1'
            && minute >= row.MinuteOfDay && minute < row.MinuteOfDay + 15);
        return hit == null ? null : local.ToString("yyyy-MM-dd") + ":" + hit.MinuteOfDay;
    }

    private static TimeZoneInfo FarmZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
        }
    }

    private static RailStatus MapStatus(CameraRail rail, int waiting)
        => new(
            rail.Id, rail.Code, rail.IsHomed, rail.InError, rail.SchedulePaused,
            rail.MaxXmm, rail.MaxZmm, rail.CurrentKind, rail.CurrentBoxId, waiting,
            rail.TierCount, rail.ColumnCount, rail.SpeedMmPerSec, rail.SettleMs, rail.UseIrLamp, rail.CurrentGap,
            rail.CaptureRetries);

    private static string Describe(RailRig rig)
        => $"home={(rig.IsHomed ? 1 : 0)};pause={(rig.SchedulePaused ? 1 : 0)};gap={(rig.GapOpen ? 1 : 0)};job={rig.Current?.Kind ?? "-"}";

    private static RailRole Map(UserRole role) => role switch
    {
        UserRole.SystemAdministrator => RailRole.SystemAdmin,
        UserRole.FarmAdministrator => RailRole.FarmAdmin,
        UserRole.FarmManager => RailRole.FarmManager,
        _ => RailRole.Staff
    };
}
