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
    DateTime ExpiresAt,
    Guid? MediaAssetId);

// 2026-11-29 19:48 (+07): hai kiểu đọc cấu hình, không kèm trạng thái chạy của khung ray.
public sealed record RailLayoutView(
    Guid Id,
    string Code,
    Guid FarmingAreaId,
    Guid? FarmingRowId,
    int Tiers,
    int Columns);

public sealed record RailSlotView(
    Guid BoxId,
    string BoxCode,
    int Tier,
    int Column,
    bool Enabled,
    bool Paused,
    string? PauseReason,
    decimal? StopX,
    decimal? StopZ,
    string StopStatus);

/// <summary>
/// Ghi luật khung ray vào khu, hộp và bộ điều khiển đang có.
/// Không đưa lệnh tiến/lùi vào hàng rơ-le.
/// </summary>
public sealed class RailDesk
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;
    /// <summary>Chỉ dùng trong kiểm thử, chèn việc giữa lúc nạp và lúc ghi.</summary>
    internal Func<CancellationToken, Task>? BeforePersistAsync { get; set; }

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
        }, ct, rail => rail.LastHomedAt = DateTime.UtcNow);

    // 2026-11-29 19:48 (+07): trả mã yêu cầu để màn hình theo dõi. Hộp đang có yêu cầu chờ
    // thì trả lại mã của yêu cầu đó.
    public async Task<Guid> RequestCaptureAsync(Guid railId, Guid boxId, CancellationToken ct = default)
    {
        var requestId = Guid.Empty;
        await ChangeAsync(railId, platform: false, manage: false, (rig, role) =>
        {
            var decision = rig.RequestImmediate(role, boxId, DateTime.UtcNow);
            if (decision.Ok)
                requestId = rig.Waiting.First(x => x.BoxId == boxId && x.Status == "waiting").Id;
            return decision;
        }, ct);
        return requestId;
    }

    public Task PauseBoxAsync(Guid railId, Guid boxId, bool paused, string? reason, CancellationToken ct = default)
        => ChangeAsync(railId, platform: false, manage: false,
            (rig, role) => rig.PauseBox(role, boxId, paused, reason), ct);

    // 2026-11-29 19:48 (+07): quản lý trại xem được trạng thái khung của khu mình được giao.
    public async Task<IReadOnlyList<RailStatus>> ListAsync(CancellationToken ct = default)
    {
        var rails = await VisibleRailsAsync(farmAdmin: false, ct);
        var visible = new List<RailStatus>();
        foreach (var rail in rails)
        {
            var waiting = await _uow.RailCaptureRequests.CountAsync(
                x => x.CameraRailId == rail.Id && x.Status == "waiting", ct);
            visible.Add(MapStatus(rail, waiting));
        }
        return visible;
    }

    // 2026-11-29 19:48 (+07): quản trị trại lắp hộp vào ô nên cần thấy danh sách khung và các ô.
    public async Task<IReadOnlyList<RailLayoutView>> LayoutsAsync(CancellationToken ct = default)
        => (await VisibleRailsAsync(farmAdmin: true, ct))
            .Select(x => new RailLayoutView(
                x.Id, x.Code, x.FarmingAreaId, x.FarmingRowId, x.TierCount, x.ColumnCount))
            .ToList();

    public async Task<IReadOnlyList<RailSlotView>> SlotsAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await RequireViewAsync(rail.FarmingAreaId, ct, farmAdmin: true);
        var slots = (await _uow.RailBoxSlots.FindAsync(x => x.CameraRailId == railId, ct)).ToList();
        var boxIds = slots.Select(x => x.BoxId).ToList();
        var codes = (await _uow.Boxes.FindAsync(x => boxIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id, x => x.Code);
        return slots.OrderBy(x => x.Tier).ThenBy(x => x.Column)
            .Select(x => new RailSlotView(
                x.BoxId, codes.GetValueOrDefault(x.BoxId, string.Empty), x.Tier, x.Column,
                x.Enabled, x.Paused, x.PauseReason, x.StopXmm, x.StopZmm, x.StopStatus))
            .ToList();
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
        var gaps = new List<string>();
        var (decision, _) = await AdvanceAsync(rail, rig, DateTime.UtcNow, gaps, ct);
        if (!decision.Ok && decision.Code is not ("BR-90" or "BR-74" or "BR-78"))
            throw AppException.BadRequest(decision.Code);
        await SaveRigAsync(rail, rig, ct);
        await SyncRunAsync(rail, rig, decision.Code, null, gaps, ct);
        await RaiseGapAlertAsync(rail, gaps, ct);
        await AuditAsync(actor.Id, rail.Id, decision.Code, before + " => " + Describe(rig), ct);
        await _uow.SaveChangesAsync(ct);
        if (!decision.Ok && decision.Code != "BR-90")
            throw AppException.BadRequest(decision.Code);
        var waiting = rig.Waiting.Count(x => x.Status == "waiting");
        return MapStatus(rail, waiting);
    }

    public Task MarkStoppedAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, platform: true, manage: false,
            (rig, _) => rig.MarkStoppedAtBox(), ct);

    public async Task AcceptImageAsync(Guid railId, Guid boxId, Guid? mediaId = null, CancellationToken ct = default)
    {
        if (mediaId is Guid id)
            await CheckImageAsync(id, boxId, ct);
        await ChangeAsync(railId, platform: true, manage: false,
            (rig, _) => rig.AcceptImage(boxId), ct, mediaId: mediaId);
    }

    // 2026-11-29 19:48 (+07): ảnh phải là ảnh của đúng hộp và chưa gắn vào lượt chụp nào.
    private async Task CheckImageAsync(Guid mediaId, Guid boxId, CancellationToken ct)
    {
        var media = await _uow.MediaAssets.GetByIdAsync(mediaId, ct)
            ?? throw AppException.NotFound("MediaAsset");
        if (media.Category != "image" || media.BoxId != boxId
            || await _uow.RailCaptureRuns.AnyAsync(x => x.MediaAssetId == mediaId, ct))
            throw AppException.BadRequest("BR-77");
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
        // 2026-11-29 19:48 (+07): bảng yêu cầu chưa có cột nối sang lượt chạy. Lượt chụp ngay hoàn
        // thành đầu tiên của đúng hộp, bắt đầu sau lúc yêu cầu, là lượt của yêu cầu này.
        Guid? mediaId = null;
        if (row.Status == "done")
        {
            var runs = await _uow.RailCaptureRuns.FindAsync(
                x => x.CameraRailId == row.CameraRailId && x.BoxId == row.BoxId
                    && x.Kind == "immediate" && x.Phase == "done" && x.StartedAt >= row.RequestedAt, ct);
            mediaId = runs.OrderBy(x => x.StartedAt).FirstOrDefault()?.MediaAssetId;
        }
        return new RailCaptureView(
            row.Id, row.CameraRailId, row.BoxId, row.Status, row.RequestedAt, row.ExpiresAt, mediaId);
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
        if (rail.CurrentPhase is null or "moving")
        {
            rail.CurrentPhase = "received";
            _uow.CameraRails.Update(rail);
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

    // 2026-11-29 19:48 (+07): sự kiện "image" nhận thêm mã ảnh để gắn vào lượt chụp.
    // Sự kiện khác bỏ qua mã ảnh. Không gửi mã ảnh thì chạy như trước.
    public async Task ReportFromDeviceAsync(
        string deviceCode, string evt, Guid? boxId, Guid? mediaId = null, CancellationToken ct = default)
    {
        var code = deviceCode.Trim();
        var device = await _uow.Devices.FirstOrDefaultAsync(
            d => d.DeviceCode.ToLower() == code.ToLower(), ct)
            ?? throw AppException.NotFound("Device");
        var rail = await _uow.CameraRails.FirstOrDefaultAsync(x => x.ControllerDeviceId == device.Id, ct)
            ?? throw AppException.NotFound("CameraRail");
        var image = evt == "image" ? mediaId : null;
        if (image is Guid media && boxId is Guid imageBox)
            await CheckImageAsync(media, imageBox, ct);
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
        var gaps = new List<string>();
        await SyncRunAsync(rail, rig, decision.Code, image, gaps, ct);
        await RaiseGapAlertAsync(rail, gaps, ct);
        await RaiseLostAlertAsync(rail, decision.Code, ct);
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
        var gaps = new List<string>();
        await SyncRunAsync(rail, rig, decision.Code, mediaId, gaps, ct);
        await RaiseGapAlertAsync(rail, gaps, ct);
        await RaiseLostAlertAsync(rail, decision.Code, ct);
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
        var sameStop = rail.CurrentPhase == "stopped"
            && rail.CurrentBoxId == rig.Current?.BoxId
            && rig.Current?.Phase == "stopped";
        rail.CurrentKind = rig.Current?.Kind;
        rail.CurrentBoxId = rig.Current?.BoxId;
        rail.CurrentPhase = rig.Current?.Phase;
        if (rig.Current?.Phase == "stopped")
            rail.CurrentStoppedAt = sameStop ? rail.CurrentStoppedAt ?? DateTime.UtcNow : DateTime.UtcNow;
        else
            rail.CurrentStoppedAt = null;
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
        // ponytail: chỉ xóa yêu cầu đã nạp rồi bị gỡ. Yêu cầu tạo sau lúc nạp được giữ.
        // Hai lần ghi cùng một yêu cầu đã nạp vẫn đè trạng thái. Chưa khóa đồng thời.
        foreach (var row in asks.Where(x => rig.LoadedAskIds.Contains(x.Id) && !askIds.Contains(x.Id)))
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

    private async Task SyncRunAsync(
        CameraRail rail, RailRig rig, string code, Guid? mediaId, List<string> gaps, CancellationToken ct,
        DateTime? clock = null)
    {
        var stamp = clock ?? DateTime.UtcNow;
        var open = (await _uow.RailCaptureRuns.FindAsync(
            x => x.CameraRailId == rail.Id && x.FinishedAt == null, ct))
            .FirstOrDefault(x => x.FinishedAt == null);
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
                    StartedAt = stamp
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
        open.FinishedAt = stamp;
        open.Gap = rig.GapOpen;
        open.Phase = code switch
        {
            "BR-77" => "done",
            "BR-84" => "gap",
            "BR-85" => "fault",
            "BR-86" => "lost",
            "unknown" => "unknown",
            _ => "cleared"
        };
        open.MediaAssetId = mediaId;
        _uow.RailCaptureRuns.Update(open);
        if (open.Phase == "gap")
            gaps.Add("Khung ray " + rail.Code + " không chụp được sau số lần thử.");
    }

    // 2026-11-29 19:25 (+07): gom ba chỗ ghi cảnh báo chụp hụt vào đây. Mỗi lần ghi dữ liệu chỉ gọi
    // một lần cho mỗi loại, vì cảnh báo vừa thêm mà chưa lưu thì truy vấn chưa thấy.
    private Task RaiseGapAlertAsync(CameraRail rail, List<string> gaps, CancellationToken ct)
        => gaps.Count == 0
            ? Task.CompletedTask
            : RaiseRailAlertAsync(rail, "capture_gap", string.Join(" ", gaps), gaps.Count, ct);

    // 2026-11-29 19:21 (+07): sự kiện mất liên lạc làm lịch tạm dừng nên hết cửa sổ không ghi hụt.
    // Báo riêng một loại để cảnh báo chụp hụt không đè mất nội dung.
    private Task RaiseLostAlertAsync(CameraRail rail, string code, CancellationToken ct)
        => code != "BR-86"
            ? Task.CompletedTask
            : RaiseRailAlertAsync(rail, "rail_lost",
                "Khung ray " + rail.Code + " mất liên lạc với máy chủ, lịch chụp đã tạm dừng. "
                    + "Cần đưa về gốc và cho chạy lại lịch.", 1, ct);

    // Bảng Alerts chỉ cho một cảnh báo chưa đóng trên mỗi khung và mỗi loại, nên đã có thì tăng số lần.
    private async Task RaiseRailAlertAsync(
        CameraRail rail, string incidentType, string message, int count, CancellationToken ct)
    {
        var source = rail.Id.ToString("N");
        var open = await _uow.Alerts.FirstOrDefaultAsync(
            a => a.FarmingAreaId == rail.FarmingAreaId
                && a.SourceType == "CameraRail"
                && a.SourceId == source
                && a.IncidentType == incidentType
                && (a.Status == AlertStatus.Active
                    || a.Status == AlertStatus.Acknowledged
                    || a.Status == AlertStatus.InProgress), ct);
        if (open is not null)
        {
            open.OccurrenceCount = Math.Max(1, open.OccurrenceCount) + count;
            open.Message = message;
            open.LastOccurredAt = DateTime.UtcNow;
            _uow.Alerts.Update(open);
            return;
        }
        await _uow.Alerts.AddAsync(new Alert
        {
            FarmingAreaId = rail.FarmingAreaId,
            IncidentType = incidentType,
            SourceType = "CameraRail",
            SourceId = source,
            Message = message,
            Severity = AlertSeverity.Warning,
            Status = AlertStatus.Active,
            OccurrenceCount = count,
            LastOccurredAt = DateTime.UtcNow
        }, ct);
    }

    // 2026-11-29 19:48 (+07): trạng thái và lịch sử chụp chỉ cho quản trị hệ thống và quản lý trại.
    // farmAdmin = true chỉ dùng khi đọc cấu hình ô, hộp. Nhân viên không xem phần nào.
    private async Task RequireViewAsync(Guid areaId, CancellationToken ct, bool farmAdmin = false)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role == UserRole.SystemAdministrator)
            return;
        if (!MayView(actor.Role, farmAdmin))
            throw AppException.Forbidden("BR-73");
        await _areas.EnsureAsync(areaId, manage: false, ct);
    }

    private async Task<IReadOnlyList<CameraRail>> VisibleRailsAsync(bool farmAdmin, CancellationToken ct)
    {
        var actor = await RequireAsync(ct);
        IEnumerable<CameraRail> rails;
        if (actor.Role == UserRole.SystemAdministrator)
            rails = await _uow.CameraRails.GetAllAsync(ct);
        else
        {
            if (!MayView(actor.Role, farmAdmin))
                throw AppException.Forbidden("BR-73");
            var areas = (await _areas.AreaIdsAsync(ct))?.ToList() ?? new List<Guid>();
            rails = await _uow.CameraRails.FindAsync(x => areas.Contains(x.FarmingAreaId), ct);
        }
        return rails.OrderBy(x => x.Code).ToList();
    }

    private static bool MayView(UserRole role, bool farmAdmin)
        => role == UserRole.FarmManager || (farmAdmin && role == UserRole.FarmAdministrator);

    private async Task<IReadOnlyList<Guid>> ListRailIdsAsync(CancellationToken ct)
        => (await _uow.CameraRails.GetAllAsync(ct)).Select(x => x.Id).ToList();

    private async Task<(RailDecision Decision, bool Dirty)> AdvanceAsync(
        CameraRail rail, RailRig rig, DateTime now, List<string> gaps, CancellationToken ct)
    {
        var schedules = await _uow.RailCaptureSchedules.FindAsync(x => x.CameraRailId == rail.Id, ct);
        var runs = (await _uow.RailCaptureRuns.FindAsync(x => x.CameraRailId == rail.Id, ct)).ToList();
        var dirty = ExpireStale(rail, rig, runs, now, gaps);
        var cluster = OpenCluster(schedules, now);
        // 2026-11-29 19:25 (+07): chỉ ghi hụt khi cửa sổ đang theo đã hết giờ thật. Trước đây sửa lịch
        // giữa chừng làm khóa đổi và ghi hụt sớm. Khóa rỗng hoặc đã gap: thì không có gì để đóng.
        if (TryParseKey(rig.RoundKey, out var openLocal))
        {
            var endLocal = openLocal.AddMinutes(rig.RoundMinutes);
            if (cluster != null && cluster.OpenLocal < endLocal)
            {
                // Còn cửa sổ chồng lên: vẫn là cửa sổ này. Giữ giờ mở, chỉ cập nhật giờ hết.
                cluster = cluster with { OpenLocal = openLocal, Key = rig.RoundKey };
                var minutes = MinutesOf(cluster);
                if (minutes != rig.RoundMinutes)
                {
                    rig.RememberWindow(cluster.Key, minutes);
                    dirty = true;
                }
            }
            else if (ToLocal(now) >= endLocal)
            {
                // Lịch đang tạm dừng thì không ghi hụt.
                if (!rig.SchedulePaused)
                    await WriteMissesAsync(rail, runs, openLocal, gaps, ct);
                rig.RememberWindow("gap:" + rig.RoundKey);
                dirty = true;
            }
            else
            {
                // Lịch bị tắt, xóa hoặc dời trước giờ hết: bỏ cửa sổ, không ghi hụt.
                rig.RememberWindow("");
                dirty = true;
            }
        }
        if (cluster != null && rig.RoundKey != cluster.Key)
        {
            rig.RememberWindow(cluster.Key, MinutesOf(cluster));
            dirty = true;
        }
        var visited = cluster == null ? null : Visited(runs, cluster, rail.LastHomedAt);
        var decision = rig.StartNext(now, cluster != null && !rig.SchedulePaused, visited);
        return (decision, dirty || decision.Ok);
    }

    private bool ExpireStale(
        CameraRail rail, RailRig rig, List<RailCaptureRun> runs, DateTime now, List<string> gaps)
    {
        if (rig.Current == null)
            return false;
        var open = runs.FirstOrDefault(x => x.FinishedAt == null);
        if (rig.Current.Phase == "stopped")
        {
            if (rail.CurrentStoppedAt is not DateTime stopped)
            {
                rail.CurrentStoppedAt = now;
                return true;
            }
            if (now <= stopped.AddMinutes(5))
                return false;
            rig.DropStoppedWithoutImage();
            FinishRun(open, "gap", true, now);
            gaps.Add("Khung ray " + rail.Code + " không nhận được ảnh sau khi dừng.");
            return true;
        }
        if (open == null || now <= open.StartedAt.AddMinutes(5))
            return false;
        rig.DropUnfinishedJob();
        FinishRun(open, "unknown", false, now);
        return true;
    }

    private void FinishRun(RailCaptureRun? open, string phase, bool gap, DateTime now)
    {
        if (open == null)
            return;
        open.FinishedAt = now;
        open.Phase = phase;
        open.Gap = gap;
        _uow.RailCaptureRuns.Update(open);
    }

    private async Task WriteMissesAsync(
        CameraRail rail, List<RailCaptureRun> runs, DateTime openLocal, List<string> gaps, CancellationToken ct)
    {
        var openUtc = ToUtc(openLocal);
        // 2026-11-29 19:25 (+07): hộp đã có ảnh hoặc đã ghi hụt trong cửa sổ này thì không ghi hụt nữa,
        // kể cả lượt trước lần về gốc. Lượt dở dang trước lần về gốc vẫn không được tính.
        var seen = runs.Where(x => Counts(x, openUtc, null, x.Phase is "done" or "gap" ? null : rail.LastHomedAt))
            .Select(x => x.BoxId!.Value).ToHashSet();
        var slots = await _uow.RailBoxSlots.FindAsync(x => x.CameraRailId == rail.Id, ct);
        var missed = slots.Where(s => s.Enabled && !s.Paused && s.StopStatus == "valid" && !seen.Contains(s.BoxId))
            .OrderBy(s => s.Tier).ThenBy(s => s.Column).ToList();
        if (missed.Count == 0)
            return;
        foreach (var slot in missed)
        {
            await _uow.RailCaptureRuns.AddAsync(new RailCaptureRun
            {
                CameraRailId = rail.Id,
                BoxId = slot.BoxId,
                Kind = "scheduled",
                Phase = "gap",
                Gap = true,
                StartedAt = openUtc,
                FinishedAt = DateTime.UtcNow
            }, ct);
        }
        gaps.Add("Khung ray " + rail.Code + " còn " + missed.Count + " hộp chưa chụp khi hết cửa sổ.");
    }

    private static HashSet<Guid> Visited(IEnumerable<RailCaptureRun> runs, ScheduleCluster cluster, DateTime? homed)
    {
        var openUtc = ToUtc(cluster.OpenLocal);
        var endUtc = ToUtc(cluster.EndLocal);
        return runs.Where(x => Counts(x, openUtc, endUtc, homed)).Select(x => x.BoxId!.Value).ToHashSet();
    }

    private static bool Counts(RailCaptureRun run, DateTime openUtc, DateTime? endUtc, DateTime? homed)
        => run.Kind == "scheduled" && run.BoxId != null && run.StartedAt >= openUtc
            && (endUtc == null || run.StartedAt < endUtc)
            && (homed == null || run.StartedAt > homed);

    private static bool TryParseKey(string key, out DateTime openLocal)
    {
        openLocal = default;
        var bar = key.IndexOf(':');
        if (bar < 0 || !int.TryParse(key[(bar + 1)..], out var minute))
            return false;
        if (!DateTime.TryParseExact(key[..bar], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var date))
            return false;
        openLocal = date.AddMinutes(minute);
        return true;
    }

    private static DateTime ToUtc(DateTime local)
        => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), FarmZone());

    private static DateTime ToLocal(DateTime utc)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), FarmZone());

    private static int MinutesOf(ScheduleCluster cluster)
        => (int)(cluster.EndLocal - cluster.OpenLocal).TotalMinutes;

    public Task<IReadOnlyList<Guid>> DueRailIdsAsync(CancellationToken ct = default)
        => ListRailIdsAsync(ct);

    public Task RunRailAsync(Guid railId, CancellationToken ct = default)
        => RunRailAsync(railId, DateTime.UtcNow, ct);

    public async Task RunRailAsync(Guid railId, DateTime now, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        var rig = await LoadRigAsync(rail, ct);
        var gaps = new List<string>();
        var (decision, dirty) = await AdvanceAsync(rail, rig, now, gaps, ct);
        if (!dirty && !decision.Ok)
            return;
        if (BeforePersistAsync != null)
            await BeforePersistAsync(ct);
        await SaveRigAsync(rail, rig, ct);
        await SyncRunAsync(rail, rig, decision.Code, null, gaps, ct, now);
        await RaiseGapAlertAsync(rail, gaps, ct);
        await _uow.SaveChangesAsync(ct);
    }

    public async Task RunDueAsync(CancellationToken ct = default)
    {
        foreach (var id in await ListRailIdsAsync(ct))
        {
            try
            {
                await RunRailAsync(id, ct);
            }
            catch (Exception)
            {
                _uow.AbandonChanges();
            }
        }
    }

    internal static bool ScheduleAllows(IEnumerable<RailCaptureSchedule> rows, DateTime utc)
        => OpenCluster(rows, utc) != null;

    internal static string? ScheduleWindow(IEnumerable<RailCaptureSchedule> rows, DateTime utc)
        => OpenCluster(rows, utc)?.Key;

    internal sealed record ScheduleCluster(DateTime OpenLocal, DateTime EndLocal, string Key);

    internal static ScheduleCluster? OpenCluster(IEnumerable<RailCaptureSchedule> rows, DateTime utc)
    {
        var local = ToLocal(utc);
        var intervals = new List<(DateTime Start, DateTime End)>();
        foreach (var day in new[] { local.Date.AddDays(-1), local.Date })
        {
            var bit = ((int)day.DayOfWeek + 6) % 7;
            foreach (var row in rows)
            {
                if (!row.Enabled || row.Days is not { Length: 7 } || row.Days[bit] != '1')
                    continue;
                if (row.MinuteOfDay is < 0 or >= 1440)
                    continue;
                var start = day.AddMinutes(row.MinuteOfDay);
                intervals.Add((start, start.AddMinutes(15)));
            }
        }
        intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<(DateTime Start, DateTime End)>();
        foreach (var interval in intervals)
        {
            if (merged.Count == 0 || interval.Start >= merged[^1].End)
                merged.Add(interval);
            else if (interval.End > merged[^1].End)
                merged[^1] = (merged[^1].Start, interval.End);
        }
        foreach (var cluster in merged)
        {
            if (local < cluster.Start || local >= cluster.End)
                continue;
            var minute = cluster.Start.Hour * 60 + cluster.Start.Minute;
            return new ScheduleCluster(cluster.Start, cluster.End, cluster.Start.ToString("yyyy-MM-dd") + ":" + minute);
        }
        return null;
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
