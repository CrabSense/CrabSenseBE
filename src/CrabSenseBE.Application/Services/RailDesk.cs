using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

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
    int SpeedPercent,
    int SettleMs,
    bool UseIrLamp,
    bool Gap,
    int CaptureRetries,
    // 2026-11-29 20:15 (+07): thêm liên kết, vị trí và tình trạng kết nối của bộ điều khiển.
    Guid FarmingAreaId,
    Guid? FarmingRowId,
    Guid? ControllerDeviceId,
    Guid? KioskId,
    Guid? CameraDeviceId,
    string? CurrentPhase,
    Guid? CurrentRunId,
    decimal? PositionX,
    decimal? PositionZ,
    DateTime? LastHomedAt,
    DateTime? LastSeenAt,
    bool Online,
    bool MotorsReleased,
    // 2026-11-30 23:39 (+07): false là quản trị hệ thống đang tạm khóa khung này.
    bool Enabled,
    string? ErrorReason = null,
    // 2026-12-01 22:00 (+07): bốn góc controller đang giữ; null khi mất kết nối hoặc controller chưa báo.
    string? Corners = null,
    bool? LimitsEnabled = null,
    int? LimitOpen = null,
    string? ControllerCode = null,
    RailConnection? Connection = null,
    string CalibrationStatus = "Unverified",
    bool ControlDisabled = false);

// 2026-11-30 23:39 (+07): quản trị hệ thống chỉ thấy khung nào của khu nào, nối với thiết bị gì, đang cho dùng và còn kết nối
// không. Không có vị trí, hộp, cua, lịch hay ảnh.
public sealed record RailPlatformView(
    Guid Id,
    string Code,
    Guid FarmingAreaId,
    string FarmingAreaName,
    Guid? ControllerDeviceId,
    string ControllerCode,
    Guid? KioskId,
    Guid? CameraDeviceId,
    bool Enabled,
    DateTime? LastSeenAt,
    bool Online,
    decimal MaxX = 0,
    decimal MaxZ = 0,
    Guid? FarmingRowId = null);

public sealed record RailJob(
    Guid RailId,
    string Kind,
    Guid? BoxId,
    decimal? X,
    decimal? Z,
    string? Phase,
    string? Axis,
    decimal? Distance,
    // 2026-11-29 20:15 (+07): CrabSenseKiosk dùng RunId để không chạy trùng, và các thông số để chụp.
    Guid? RunId,
    int Attempts,
    int Retries,
    int SpeedPercent,
    int SettleMs,
    bool UseIrLamp,
    decimal MaxX,
    decimal MaxZ,
    string? CameraSnapshotUrl,
    string? CameraStreamUrl,
    string? BoxCode,
    bool Homed,
    // 2026-11-29 20:57 (+07): mốc phát việc, để hai lệnh giống nhau (chạy tay, về gốc) không bị coi là một.
    long? IssuedAt = null);

// 2026-11-29 20:15 (+07): một tin báo từ trại. RunId giúp bỏ tin báo của lượt cũ.
public sealed record RailReport(
    string DeviceCode,
    string Event,
    Guid? BoxId = null,
    Guid? MediaAssetId = null,
    Guid? RunId = null,
    decimal? X = null,
    decimal? Z = null,
    string? Reason = null,
    bool? LimitsEnabled = null,
    int? LimitOpen = null,
    decimal? MeasuredMaxX = null,
    decimal? MeasuredMaxZ = null);

/// <summary>Thông tin cần để lưu ảnh từ trại. ExistingMediaId khác null nghĩa là ảnh đã nhận rồi.</summary>
public sealed record RailUploadTicket(
    Guid RailId,
    Guid RunId,
    Guid DeviceId,
    Guid? CrabId,
    Guid? ExistingMediaId,
    Guid? StoredMediaId = null,
    string? DriveFolder = null);

public sealed record RailRunFilter(
    Guid? BoxId = null,
    string? Phase = null,
    DateTime? From = null,
    DateTime? To = null,
    int? Take = null);

public sealed record RailRunView(
    Guid Id,
    Guid? BoxId,
    string Kind,
    string Phase,
    int Attempts,
    bool Gap,
    DateTime StartedAt,
    DateTime? FinishedAt,
    Guid? MediaAssetId,
    string? BoxCode,
    string? Reason,
    string? AiStatus = null,
    string? AiError = null,
    DateTime? AiUpdatedAt = null,
    string? AiLabel = null,
    string? AiCrabCode = null,
    bool AiCrabMoved = false,
    string? AiCurrentBoxCode = null,
    DateTime? CapturedAtUtc = null);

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
    int Columns,
    string OperationMode = CameraRail.Hardware,
    decimal OffsetXmm = 0,
    decimal OffsetYmm = 0,
    decimal OffsetZmm = 0,
    string CalibrationStatus = "Unverified");

// 2026-11-30 00:20 (+07): dãy trong khu, dùng cho ô chọn dãy khi đăng ký khung ray.
public sealed record RailRowView(
    Guid Id,
    string Code,
    string Name);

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
    string StopStatus,
    // 2026-11-30 23:00 (+07): mã các con cua đang ở hộp. Đúng một con thì ảnh chụp được gắn với con đó.
    IReadOnlyList<string> CrabCodes);

/// <summary>
/// Ghi luật khung ray vào khu, hộp và bộ điều khiển đang có.
/// Không đưa lệnh tiến/lùi vào hàng rơ-le.
/// </summary>
public sealed partial class RailDesk
{
    /// <summary>Thời gian chờ heartbeat RailCam; thống nhất với ngưỡng Offline của danh sách Controller.</summary>
    public const int OnlineSeconds = 90;
    private const int HeartbeatSeconds = 10;
    private static readonly TimeSpan ReleaseTtl = TimeSpan.FromSeconds(30);
    private const int DefaultRunTake = 200;
    private const int MaxRunTake = 500;
    // 2026-12-01 19:10 (+07): dạng giờ mở trong khóa lượt mở tay.
    private const string ManualFormat = "yyyyMMddHHmmss";
    private static readonly System.Globalization.CultureInfo CultureInfo =
        System.Globalization.CultureInfo.InvariantCulture;

    public const string LockedMessage = "Quản trị hệ thống đang tạm khóa khung ray này.";

    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;
    private readonly IAlertService? _alerts;
    private readonly IConfiguration? _configuration;
    /// <summary>Chỉ dùng trong kiểm thử, chèn việc giữa lúc nạp và lúc ghi.</summary>
    internal Func<CancellationToken, Task>? BeforePersistAsync { get; set; }

    public RailDesk(IUnitOfWork uow, ICurrentUserService? currentUser = null, IAlertService? alerts = null, IConfiguration? configuration = null)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
        _alerts = alerts;
        _configuration = configuration;
    }

    // 2026-12-01 10:25 (+07): một bộ mạch gồm cả camera và TMC2209. Chỉ cần gõ mã bộ mạch, chưa có thiết bị thì tự tạo.
    public async Task<Guid> RegisterAsync(
        Guid areaId,
        Guid? controllerId,
        string code,
        Guid? kioskId = null,
        Guid? cameraId = null,
        CancellationToken ct = default,
        string? controllerCode = null,
        decimal? maxX = null,
        decimal? maxZ = null)
    {
        var actor = await RequirePlatformAsync(ct);
        code = code.Trim();
        _ = await _uow.FarmingAreas.GetByIdAsync(areaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        var device = await ResolveControllerAsync(areaId, controllerId, controllerCode, code, ct);
        await CheckLinksAsync(null, areaId, device, code, kioskId, cameraId, ct);

        var rail = new CameraRail
        {
            FarmingAreaId = areaId,
            ControllerDeviceId = device.Id,
            KioskId = kioskId,
            CameraDeviceId = cameraId,
            Code = code
        };
        ApplyTravel(rail, maxX, maxZ);
        await _uow.CameraRails.AddAsync(rail, ct);
        await AuditAsync(actor.Id, rail.Id, "register", "=> " + code, ct);
        await _uow.SaveChangesAsync(ct);
        return rail.Id;
    }

    // 2026-11-29 20:15 (+07): sửa liên kết của khung. Đổi bộ điều khiển thì phải về gốc lại.
    public async Task<Guid> UpdateRailAsync(
        Guid railId,
        Guid? controllerId,
        string code,
        Guid? kioskId,
        Guid? cameraId,
        CancellationToken ct = default,
        string? controllerCode = null,
        decimal? maxX = null,
        decimal? maxZ = null,
        Guid? farmingAreaId = null)
    {
        var actor = await RequirePlatformAsync(ct);
        var rail = await LoadRailAsync(railId, ct);
        var targetArea = farmingAreaId ?? rail.FarmingAreaId;
        var areaChanged = targetArea != rail.FarmingAreaId;
        var before = "area=" + rail.FarmingAreaId + ";" + Links(rail);
        if (areaChanged)
        {
            if (rail.IsEnabled || rail.CurrentKind is not null)
                throw AppException.Conflict("Khóa khung và đợi khung dừng trước khi đổi khu.");
            var area = await _uow.FarmingAreas.GetByIdAsync(targetArea, ct)
                ?? throw AppException.NotFound("FarmingArea");
            if (!area.IsActive)
                throw AppException.Conflict("Chọn khu nuôi đang hoạt động.");
            if (await _uow.RailBoxSlots.AnyAsync(x => x.CameraRailId == railId, ct))
                throw AppException.Conflict("Gỡ hết hộp khỏi ô trước khi chuyển khung sang khu khác.");
        }

        code = code.Trim();
        var device = await ResolveControllerAsync(targetArea, controllerId, controllerCode, code, ct);
        if (areaChanged && device.FarmingAreaId != targetArea)
            throw AppException.Conflict("Hãy chọn bộ mạch thuộc khu mới. Bạn có thể gỡ liên kết Kiosk và đổi khu của mạch ở Quản lý Controller.");
        await CheckLinksAsync(rail.Id, targetArea, device, code, kioskId, cameraId, ct, requireControllerKiosk: areaChanged);
        var controllerChanged = rail.ControllerDeviceId != device.Id;
        var calibrationChanged = controllerChanged || rail.CameraDeviceId != cameraId
            || maxX.HasValue && maxX != rail.MaxXmm || maxZ.HasValue && maxZ != rail.MaxZmm;
        if ((calibrationChanged || areaChanged || rail.KioskId != kioskId) && rail.CurrentKind is not null)
            throw AppException.BadRequest("BR-78");

        if (areaChanged && await _uow.RailCaptureRuns.AnyAsync(x => x.CameraRailId == railId, ct))
        {
            if (!controllerChanged)
                throw AppException.Conflict("Hãy chọn bộ mạch của khu mới sau khi gỡ mạch khỏi khung cũ.");
            var moved = new CameraRail
            {
                FarmingAreaId = targetArea,
                Code = code,
                ControllerDeviceId = device.Id,
                KioskId = kioskId,
                CameraDeviceId = cameraId,
                IsEnabled = false,
                MaxXmm = rail.MaxXmm,
                MaxZmm = rail.MaxZmm,
            };
            ApplyTravel(moved, maxX, maxZ);
            rail.ControllerDeviceId = null;
            rail.KioskId = null;
            _uow.CameraRails.Update(rail);
            await _uow.CameraRails.AddAsync(moved, ct);
            await AuditAsync(actor.Id, rail.Id, "archive-after-area-move", before + " => new-rail=" + moved.Id, ct);
            await AuditAsync(actor.Id, moved.Id, "BR-73", before + " => area=" + targetArea + ";" + Links(moved), ct);
            await _uow.SaveChangesAsync(ct);
            return moved.Id;
        }

        if (calibrationChanged) await InvalidateRackAsync(rail, ct);
        rail.Code = code;
        rail.FarmingAreaId = targetArea;
        if (areaChanged)
            rail.FarmingRowId = null;
        rail.ControllerDeviceId = device.Id;
        rail.KioskId = kioskId;
        rail.CameraDeviceId = cameraId;
        ApplyTravel(rail, maxX, maxZ);
        if (controllerChanged || areaChanged)
        {
            rail.IsHomed = false;
            rail.LastHomedAt = null;
            rail.PositionXmm = null;
            rail.PositionZmm = null;
            rail.ScheduleRound = null;
        }
        _uow.CameraRails.Update(rail);
        await AuditAsync(actor.Id, rail.Id, "BR-73", before + " => area=" + targetArea + ";" + Links(rail), ct);
        await _uow.SaveChangesAsync(ct);
        return rail.Id;
    }

    public async Task DetachControllerAsync(Guid railId, Guid expectedControllerId, CancellationToken ct = default)
    {
        var actor = await RequirePlatformAsync(ct);
        var rail = await LoadRailAsync(railId, ct);
        if (rail.ControllerDeviceId is null)
            return;
        if (rail.ControllerDeviceId != expectedControllerId)
            throw AppException.Conflict("Bộ mạch đã thay đổi. Tải lại danh sách khung ray.");
        if (rail.CurrentKind is not null)
            throw AppException.Conflict("Khung đang chạy tác vụ. Đợi tác vụ kết thúc trước khi gỡ bộ mạch.");

        var before = Links(rail);
        if (rail.IsEnabled)
            await SuspendRailAsync(rail, ct);
        await InvalidateRackAsync(rail, ct);
        rail.ControllerDeviceId = null;
        rail.KioskId = null;
        if (rail.CameraDeviceId == expectedControllerId)
            rail.CameraDeviceId = null;
        rail.IsHomed = false;
        rail.LastHomedAt = null;
        rail.PositionXmm = null;
        rail.PositionZmm = null;
        rail.ScheduleRound = null;
        _uow.CameraRails.Update(rail);
        await AuditAsync(actor.Id, rail.Id, "detach-controller", before + " => " + Links(rail), ct);
        await _uow.SaveChangesAsync(ct);
    }

    // 2026-11-29 20:15 (+07): chỉ xóa khung chưa có lịch sử chụp, ví dụ đăng ký nhầm.
    public async Task DeleteRailAsync(Guid railId, CancellationToken ct = default)
    {
        var actor = await RequirePlatformAsync(ct);
        var rail = await LoadRailAsync(railId, ct);
        if (rail.CurrentKind is not null)
            throw AppException.BadRequest("BR-78");
        if (await _uow.RailCaptureRuns.AnyAsync(x => x.CameraRailId == railId, ct))
            throw AppException.Conflict("Khung ray đã có lịch sử chụp, không xóa được.");
        foreach (var row in await _uow.RailBoxSlots.FindAsync(x => x.CameraRailId == railId, ct))
            _uow.RailBoxSlots.Remove(row);
        foreach (var row in await _uow.RailCaptureRequests.FindAsync(x => x.CameraRailId == railId, ct))
            _uow.RailCaptureRequests.Remove(row);
        foreach (var row in await _uow.RailCaptureSchedules.FindAsync(x => x.CameraRailId == railId, ct))
            _uow.RailCaptureSchedules.Remove(row);
        await AuditAsync(actor.Id, rail.Id, "delete", Links(rail) + " => deleted", ct);
        _uow.CameraRails.Remove(rail);
        await _uow.SaveChangesAsync(ct);
    }

    // 2026-11-30 23:39 (+07): cho trại dùng hoặc tạm khóa. Khóa thì việc đang chạy và yêu cầu đang chờ bị bỏ; lịch sử vẫn giữ.
    // 2026-12-03 19:00 (+07): quản trị hệ thống xem camera của khung để chụp ảnh huấn luyện (không kiểm khu vì không thuộc trại nào).
    public async Task EnsurePlatformAsync(Guid railId, CancellationToken ct = default)
    {
        await RequirePlatformAsync(ct);
        await LoadRailAsync(railId, ct);
    }

    public async Task SetRailEnabledAsync(Guid railId, bool enabled, CancellationToken ct = default)
    {
        var actor = await RequirePlatformAsync(ct);
        var rail = await LoadRailAsync(railId, ct);
        if (enabled && rail.ControllerDeviceId is null)
            throw AppException.Conflict("Gắn bộ mạch trước khi cho dùng khung.");
        if (rail.IsEnabled == enabled)
            return;
        if (enabled)
            rail.IsEnabled = true;
        else
            await SuspendRailAsync(rail, ct);
        _uow.CameraRails.Update(rail);
        await AuditAsync(actor.Id, rail.Id, enabled ? "enable" : "disable", Links(rail), ct);
        await _uow.SaveChangesAsync(ct);
    }

    private async Task SuspendRailAsync(CameraRail rail, CancellationToken ct)
    {
        rail.IsEnabled = false;
        var rig = await LoadRigAsync(rail, ct);
        rig.Suspend();
        await SaveRigAsync(rail, rig, ct);
        await SyncRunAsync(rail, rig, "cleared", null, new List<string>(), ct, reason: LockedMessage);
    }

    public async Task<IReadOnlyList<RailPlatformView>> PlatformListAsync(CancellationToken ct = default)
    {
        await RequirePlatformAsync(ct);
        var rails = (await _uow.CameraRails.GetAllAsync(ct)).Where(r => r.OperationMode == CameraRail.Hardware).ToList();
        var areaIds = rails.Select(x => x.FarmingAreaId).Distinct().ToList();
        var deviceIds = rails.Select(x => x.ControllerDeviceId).OfType<Guid>().Distinct().ToList();
        var areas = (await _uow.FarmingAreas.FindAsync(x => areaIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id, x => x.Name);
        var devices = (await _uow.Devices.FindAsync(x => deviceIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id);
        var cutoff = DateTime.UtcNow.AddSeconds(-OnlineSeconds);
        return rails
            .Select(x =>
            {
                var device = x.ControllerDeviceId is Guid id ? devices.GetValueOrDefault(id) : null;
                return new RailPlatformView(
                    x.Id, x.Code, x.FarmingAreaId, areas.GetValueOrDefault(x.FarmingAreaId, string.Empty),
                    x.ControllerDeviceId, device?.DeviceCode ?? string.Empty, x.KioskId, x.CameraDeviceId,
                    x.IsEnabled, device?.LastSeenAt, device?.LastSeenAt > cutoff, x.MaxXmm, x.MaxZmm, x.FarmingRowId);
            })
            .OrderBy(x => x.FarmingAreaName).ThenBy(x => x.Code)
            .ToList();
    }

    // 2026-11-30 23:39 (+07): dãy mà khung chạy dọc là việc thiết lập của trại.
    public async Task SetRowAsync(Guid railId, Guid? rowId, CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        var rail = actor.Role == UserRole.SystemAdministrator
            ? await LoadRailAsync(railId, ct)
            : (await RequireSetupAsync(railId, ct)).Rail;
        RowFrame? frame = null;
        var boxes = new Dictionary<Guid, Box>();
        var layoutChanged = false;
        if (rowId is Guid row)
        {
            var farmingRow = await _uow.FarmingRows.GetByIdAsync(row, ct)
                ?? throw AppException.NotFound("FarmingRow");
            if (farmingRow.FarmingAreaId != rail.FarmingAreaId)
                throw AppException.BadRequest("Dãy không thuộc khu này.");
            if (await _uow.CameraRails.AnyAsync(x => x.FarmingRowId == row && x.Id != railId, ct))
                throw AppException.Conflict("Dãy đã có khung ray khác.");
            frame = RowFrame.FromCounts(farmingRow.TierCount, farmingRow.ColumnCount);
            if (frame is not null)
            {
                boxes = (await _uow.Boxes.FindAsync(box => box.FarmingRowId == row
                    && box.TierNumber.HasValue && box.ColumnNumber.HasValue, ct)).ToDictionary(box => box.Id);
                var slots = (await _uow.RailBoxSlots.FindAsync(slot => slot.CameraRailId == railId, ct)).ToList();
                layoutChanged = rail.TierCount != frame.Tiers || rail.ColumnCount != frame.Columns
                    || slots.Count != boxes.Count || slots.Any(slot => !boxes.TryGetValue(slot.BoxId, out var box)
                        || slot.Tier + 1 != box.TierNumber || slot.Column + 1 != box.ColumnNumber);
            }
        }
        var before = Links(rail);
        if (rail.FarmingRowId != rowId || layoutChanged)
        {
            if (rail.CurrentKind != null) throw AppException.Conflict("BR-78");
            await InvalidateRackAsync(rail, ct);
            rail.IsHomed = false;
            rail.LastHomedAt = null;
            rail.PositionXmm = rail.PositionZmm = null;
            rail.FarmingRowId = rowId;
            if (frame is not null)
            {
                rail.CalibrationStatus = "Unverified";
                rail.SchedulePaused = true;
                await SimulationSlots.ReconcileAsync(_uow, rail, frame, boxes.Values, ct);
            }
        }
        _uow.CameraRails.Update(rail);
        await AuditAsync(actor.Id, rail.Id, "BR-73", before + " => " + Links(rail), ct);
        await _uow.SaveChangesAsync(ct);
    }

    // 2026-12-01 10:39 (+07): quản trị viên trại chọn khu mà khung chạy, trong các khu mình quản. Chỉ đổi khi khung rảnh và
    // chưa có hộp nào trong ô. Bộ mạch đi theo khung; dãy, vị trí và gốc phải đặt lại.
    public async Task SetAreaAsync(Guid railId, Guid areaId, CancellationToken ct = default)
    {
        var (actor, rail) = await RequireSetupAsync(railId, ct);
        _ = await _uow.FarmingAreas.GetByIdAsync(areaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        await _areas.EnsureAsync(areaId, manage: true, ct);
        if (rail.FarmingAreaId == areaId)
            return;
        if (rail.CurrentKind is not null)
            throw AppException.BadRequest("BR-78");
        if (await _uow.RailBoxSlots.AnyAsync(x => x.CameraRailId == railId, ct))
            throw AppException.Conflict("Gỡ hết hộp khỏi ô trước khi chuyển khung sang khu khác.");
        if (await _uow.CameraRails.AnyAsync(
                x => x.FarmingAreaId == areaId && x.Code == rail.Code && x.Id != railId, ct))
            throw AppException.Conflict("Khu này đã có khung ray mang mã đó.");

        var before = "area=" + rail.FarmingAreaId + ";" + Links(rail);
        if (rail.ControllerDeviceId is Guid controllerId)
        {
            var device = await _uow.Devices.GetByIdAsync(controllerId, ct)
                ?? throw AppException.NotFound("Device");
            device.FarmingAreaId = areaId;
            _uow.Devices.Update(device);
        }
        // Camera khai riêng ở khu cũ thì bỏ liên kết, không kéo thiết bị khác đi theo.
        if (rail.CameraDeviceId is Guid cameraId && cameraId != rail.ControllerDeviceId
            && (await _uow.Devices.GetByIdAsync(cameraId, ct))?.FarmingAreaId != areaId)
            rail.CameraDeviceId = null;
        // Kiosk thuộc một khu. Khu mới có đúng một Kiosk đang dùng thì nối luôn.
        if (rail.KioskId is Guid kioskId
            && (await _uow.FarmKiosks.GetByIdAsync(kioskId, ct))?.FarmingAreaId != areaId)
            rail.KioskId = null;
        if (rail.KioskId is null)
        {
            var kiosks = (await _uow.FarmKiosks.FindAsync(
                x => x.FarmingAreaId == areaId && x.Status != "Revoked", ct)).Take(2).ToList();
            if (kiosks.Count == 1)
                rail.KioskId = kiosks[0].Id;
        }
        rail.FarmingAreaId = areaId;
        rail.FarmingRowId = null;
        rail.IsHomed = false;
        rail.PositionXmm = null;
        rail.PositionZmm = null;
        rail.ScheduleRound = null;
        _uow.CameraRails.Update(rail);
        await AuditAsync(actor.Id, rail.Id, "BR-73", before + " => area=" + areaId + ";" + Links(rail), ct);
        await _uow.SaveChangesAsync(ct);
    }

    private async Task<AppUser> RequirePlatformAsync(CancellationToken ct)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            throw AppException.Forbidden("BR-73");
        return actor;
    }

    // 2026-11-30 23:39 (+07): thiết lập khung chỉ dành cho quản trị viên của đúng khu, và khung đang được cho dùng.
    private async Task<(AppUser Actor, CameraRail Rail)> RequireSetupAsync(Guid railId, CancellationToken ct)
    {
        var actor = await RequireAsync(ct);
        var rail = await LoadRailAsync(railId, ct);
        await _areas.EnsureAsync(rail.FarmingAreaId, manage: true, ct);
        if (!rail.IsEnabled)
            throw AppException.Conflict(LockedMessage);
        return (actor, rail);
    }

    // 2026-12-01 10:25 (+07): tìm thiết bị theo mã bộ mạch; chưa có thì tạo cùng lúc với khung. Thiết bị chưa có khu thì nhận khu này.
    private async Task<Device> ResolveControllerAsync(
        Guid areaId,
        Guid? controllerId,
        string? controllerCode,
        string railCode,
        CancellationToken ct)
    {
        var typed = controllerCode?.Trim() ?? string.Empty;
        if (typed.Length == 0)
        {
            if (controllerId is not Guid id || id == Guid.Empty)
                throw AppException.BadRequest("Nhập mã bộ mạch.");
            return await _uow.Devices.GetByIdAsync(id, ct)
                ?? throw AppException.NotFound("Device");
        }

        if (typed.Length > 100 || typed is "." or ".."
            || !typed.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or ':' or '-'))
            throw AppException.BadRequest("Mã bộ mạch tối đa 100 ký tự chữ không dấu, số, dấu gạch, chấm hoặc hai chấm.");
        var key = typed.ToLowerInvariant();
        var device = await _uow.Devices.FirstOrDefaultAsync(d => d.DeviceCode.ToLower() == key, ct);
        if (device is null)
        {
            device = new Device
            {
                DeviceCode = typed,
                Name = "Camera khung ray " + railCode,
                DeviceType = "esp32",
                HardwareModel = "ESP32-P4, OV5647, TMC2209",
                FarmingAreaId = areaId,
                Status = DeviceStatus.Offline
            };
            await _uow.Devices.AddAsync(device, ct);
        }
        else if (device.FarmingAreaId is null)
        {
            device.FarmingAreaId = areaId;
            _uow.Devices.Update(device);
        }

        return device;
    }

    private async Task CheckLinksAsync(
        Guid? railId,
        Guid areaId,
        Device device,
        string code,
        Guid? kioskId,
        Guid? cameraId,
        CancellationToken ct,
        bool requireControllerKiosk = false)
    {
        if (requireControllerKiosk && (!kioskId.HasValue || device.KioskId != kioskId))
            throw AppException.Conflict("Chọn Kiosk ở khu mới và gắn bộ mạch vào đúng Kiosk đó ở Quản lý Controller trước khi chuyển khung.");
        if (code.Length is 0 or > 40)
            throw AppException.BadRequest("Mã khung ray tối đa 40 ký tự.");
        if (await _uow.CameraRails.AnyAsync(
                x => x.FarmingAreaId == areaId && x.Code == code && x.Id != railId, ct))
            throw AppException.Conflict("Khu này đã có khung ray mang mã đó.");
        if (device.FarmingAreaId != areaId)
            throw AppException.BadRequest("Bộ điều khiển không thuộc khu này.");
        var controllerId = device.Id;
        if (await _uow.CameraRails.AnyAsync(x => x.ControllerDeviceId == controllerId && x.Id != railId, ct))
            throw AppException.Conflict("Bộ điều khiển đã gắn khung ray khác.");
        if (kioskId is Guid kiosk)
        {
            var farmKiosk = await _uow.FarmKiosks.GetByIdAsync(kiosk, ct)
                ?? throw AppException.NotFound("FarmKiosk");
            if (farmKiosk.FarmingAreaId != areaId)
                throw AppException.BadRequest("Kiosk không thuộc khu này.");
            if (requireControllerKiosk && farmKiosk.Status == "Revoked")
                throw AppException.Conflict("Kiosk ở khu mới đã bị thu hồi. Chọn Kiosk khác hoặc khôi phục Kiosk trước khi chuyển khung.");
        }
        if (cameraId is Guid camera)
        {
            var cameraDevice = await _uow.Devices.GetByIdAsync(camera, ct)
                ?? throw AppException.NotFound("Device");
            if (cameraDevice.FarmingAreaId != areaId)
                throw AppException.BadRequest("Camera không thuộc khu này.");
        }
    }

    private static string Links(CameraRail rail)
        => $"code={rail.Code};controller={rail.ControllerDeviceId};row={rail.FarmingRowId};kiosk={rail.KioskId};camera={rail.CameraDeviceId}";

    public async Task<RailStatus> StatusAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await RequireViewAsync(rail.FarmingAreaId, ct);
        var waiting = await _uow.RailCaptureRequests.CountAsync(
            x => x.CameraRailId == railId && x.Status == "waiting", ct);
        return await MapStatusAsync(rail, waiting, ct);
    }

    public Task SetLimitsAsync(Guid railId, decimal maxX, decimal maxZ, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) =>
            {
                if (maxX > 999999 || maxZ > 999999 || maxX != Math.Round(maxX, 2) || maxZ != Math.Round(maxZ, 2))
                    return new(false, "BR-75");
                return rig.SetLimits(role, maxX, maxZ);
            }, ct, rackStep: RackStep.Settings);

    public async Task AssignSlotAsync(Guid railId, Guid boxId, int tier, int column, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await SameAreaBoxAsync(rail, boxId, ct);
        // 2026-11-29 20:15 (+07): ô phải nằm trong giá, và một hộp không nằm trên hai khung (BR-87).
        var elsewhere = await _uow.RailBoxSlots.AnyAsync(x => x.BoxId == boxId && x.CameraRailId != railId, ct);
        await ChangeAsync(railId, manage: true,
            (rig, role) => elsewhere || !InsideLayout(rail, tier, column)
                ? new RailDecision(false, "BR-87")
                : rig.AssignSlot(role, new RailSlot
                {
                    BoxId = boxId,
                    Tier = tier,
                    Column = column
                }), ct);
    }

    public Task RemoveSlotAsync(Guid railId, Guid boxId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.RemoveSlot(role, boxId), ct, allowDetachedSlotRemoval: true);

    private static bool InsideLayout(CameraRail rail, int tier, int column)
        => tier >= 0 && tier < rail.TierCount && column >= 0 && column < rail.ColumnCount;

    public Task ConfirmStopAsync(Guid railId, Guid boxId, decimal x, decimal z, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.ConfirmStop(role, boxId, x, z), ct, rail =>
            {
                if (rail.FarmingRowId != null && (x != rail.PositionXmm || z != rail.PositionZmm))
                    throw AppException.Conflict("Vị trí camera đã đổi. Tải lại trước khi ghi tâm hộp.");
            }, rackStep: RackStep.Teach);

    public Task ClearStopAsync(Guid railId, Guid boxId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.ClearStop(role, boxId), ct, rackStep: RackStep.Settings);

    // 2026-11-29 20:15 (+07): tạo việc về gốc cho mạch. Mạch báo "homed" thì mới tính là đã về gốc.
    public Task HomeAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.RequestHome(role), ct, rackStep: RackStep.Home);

    // 2026-11-30 17:07 (+07): gửi việc "đặt gốc" xuống mạch. Chỉ nhận khi khung đang kết nối, để lệnh không
    // nằm chờ rồi đặt gốc muộn ở một vị trí khác.
    public async Task SetZeroAsync(Guid railId, CancellationToken ct = default)
    {
        // 2026-11-30 23:49 (+07): xét quyền trước, để người không được điều khiển nhận đúng báo cấm.
        await RequireSetupAsync(railId, ct);
        var status = await StatusAsync(railId, ct);
        if (status.LimitsEnabled == true)
            throw AppException.Conflict("Công tắc hành trình đã bật. Hãy dùng Tự tìm gốc và đo khung.");
        if (!status.Online)
            throw AppException.Conflict("Khung ray đang mất kết nối, chưa đặt gốc được.");
        await ChangeAsync(railId, manage: true,
            (rig, role) => rig.RequestSetZero(role), ct, rackStep: RackStep.StandaloneOnly);
    }

    // 2026-11-30 22:47 (+07): bật, tắt chế độ chỉnh tay. Chỉ nhận khi khung đang kết nối, để động cơ không nhả muộn.
    public async Task SetManualModeAsync(Guid railId, bool enabled, CancellationToken ct = default)
    {
        await RequireSetupAsync(railId, ct);
        if (!(await StatusAsync(railId, ct)).Online)
            throw AppException.Conflict("Khung ray đang mất kết nối, chưa đổi chế độ động cơ được.");
        await ChangeAsync(railId, manage: true,
            (rig, role) => enabled ? rig.RequestRelease(role) : rig.RequestHold(role), ct, rackStep: RackStep.MotorMode);
    }

    public async Task SetLimitSwitchesAsync(Guid railId, string action, CancellationToken ct = default)
    {
        await RequireSetupAsync(railId, ct);
        var status = await StatusAsync(railId, ct);
        if (!status.Online)
            throw AppException.Conflict("Khung ray đang mất kết nối.");
        if (status.LimitsEnabled is null || status.LimitOpen is null)
            throw AppException.Conflict("Controller chưa báo trạng thái bốn công tắc. Kiểm tra firmware và Kiosk.");
        if (action == "on" && status.LimitOpen != 0)
            throw AppException.Conflict("Chưa đổi được bảo vệ: công tắc đang hở ở " +
                string.Join(", ", new[] { (1, "trái"), (2, "phải"), (4, "dưới"), (8, "trên") }
                    .Where(item => (status.LimitOpen.Value & item.Item1) != 0).Select(item => "biên " + item.Item2)) + ".");
        await ChangeAsync(railId, manage: true,
            (rig, role) => rig.RequestLimitSwitches(role, action), ct);
    }

    /// <summary>Quản trị viên trại xác nhận khung đã về gốc khi không có tin báo từ mạch.</summary>
    public Task MarkHomedAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, _) => rig.FinishHome(), ct, StampHomed, rackStep: RackStep.StandaloneOnly);

    private const string ScheduledHomeReason = "Về gốc sau vòng chụp theo lịch.";

    private static void StampHomed(CameraRail rail)
    {
        rail.LastHomedAt = DateTime.UtcNow;
        rail.PositionXmm = 0;
        rail.PositionZmm = 0;
    }

    // 2026-11-29 19:48 (+07): trả mã yêu cầu để màn hình theo dõi. Hộp đang có yêu cầu chờ
    // thì trả lại mã của yêu cầu đó.
    public async Task<Guid> RequestCaptureAsync(Guid railId, Guid boxId, CancellationToken ct = default)
    {
        var requestId = Guid.Empty;
        await ChangeAsync(railId, manage: false, (rig, role) =>
        {
            var decision = rig.RequestImmediate(role, boxId, DateTime.UtcNow);
            if (decision.Ok)
                requestId = rig.Waiting.First(x => x.BoxId == boxId && x.Status == "waiting").Id;
            return decision;
        }, ct);
        return requestId;
    }

    public Task PauseBoxAsync(Guid railId, Guid boxId, bool paused, string? reason, CancellationToken ct = default)
        => ChangeAsync(railId, manage: false,
            (rig, role) => rig.PauseBox(role, boxId, paused, reason), ct);

    // 2026-11-30 23:39 (+07): quản trị viên trại và quản lý trại xem khung của khu mình.
    public async Task<IReadOnlyList<RailStatus>> ListAsync(CancellationToken ct = default)
    {
        var rails = await VisibleRailsAsync(ct);
        var visible = new List<RailStatus>();
        foreach (var rail in rails.Where(r => r.OperationMode == CameraRail.Hardware))
        {
            var waiting = await _uow.RailCaptureRequests.CountAsync(
                x => x.CameraRailId == rail.Id && x.Status == "waiting", ct);
            visible.Add(await MapStatusAsync(rail, waiting, ct));
        }
        return visible;
    }

    // 2026-11-29 19:48 (+07): quản trị trại lắp hộp vào ô nên cần thấy danh sách khung và các ô.
    private static RailLayoutView MapLayout(CameraRail x) => new(
        x.Id, x.Code, x.FarmingAreaId, x.FarmingRowId, x.TierCount, x.ColumnCount,
        x.OperationMode, x.OffsetXmm, x.OffsetYmm, x.OffsetZmm, x.CalibrationStatus);

    public async Task<IReadOnlyList<RailLayoutView>> LayoutsAsync(
        Guid? farmingAreaId = null, CancellationToken ct = default, Guid[]? farmingAreaIds = null)
        => (await VisibleRailsAsync(ct, farmingAreaId, farmingAreaIds)).Select(MapLayout).ToList();

    public async Task<PagedResult<RailLayoutView>> LayoutPageAsync(
        Guid? farmingAreaId, Guid[]? farmingAreaIds, int page, int pageSize, CancellationToken ct)
    {
        var areas = await VisibleAreaIdsAsync(farmingAreaId, farmingAreaIds, ct);
        var rails = await _uow.CameraRails.Query().AsNoTracking()
            .Where(x => areas.Contains(x.FarmingAreaId)).OrderBy(x => x.Code).ThenBy(x => x.Id)
            .ReadPageAsync(page, pageSize, ct);
        return rails.MapItems(MapLayout);
    }

    // 2026-11-30 23:39 (+07): dãy trong khu cho ô chọn dãy ở màn thiết lập của trại.
    public async Task<IReadOnlyList<RailRowView>> RowsAsync(Guid areaId, CancellationToken ct = default)
    {
        var actor = await RequireAsync(ct);
        if (actor.Role != UserRole.SystemAdministrator)
            await _areas.EnsureAsync(areaId, manage: true, ct);
        return (await _uow.FarmingRows.FindAsync(x => x.FarmingAreaId == areaId, ct))
            .OrderBy(x => x.Code)
            .Select(x => new RailRowView(x.Id, x.Code, x.Name))
            .ToList();
    }

    public async Task<IReadOnlyList<RailSlotView>> SlotsAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await FindRailAsync(railId, ct);
        await RequireViewAsync(rail.FarmingAreaId, ct);
        var slots = (await _uow.RailBoxSlots.FindAsync(x => x.CameraRailId == railId, ct)).ToList();
        if (slots.Count == 0) return [];
        var boxIds = slots.Select(x => x.BoxId).ToList();
        var codes = (await _uow.Boxes.FindAsync(x => boxIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id, x => x.Code);
        // 2026-11-30 23:00 (+07): cùng cách tìm cua như khi gắn ảnh chụp.
        var crabs = (await _uow.Crabs.FindAsync(x => x.BoxId != null && boxIds.Contains(x.BoxId.Value), ct))
            .ToLookup(x => x.BoxId!.Value, x => x.Code);
        return slots.OrderBy(x => x.Tier).ThenBy(x => x.Column)
            .Select(x => new RailSlotView(
                x.BoxId, codes.GetValueOrDefault(x.BoxId, string.Empty), x.Tier, x.Column,
                x.Enabled, x.Paused, x.PauseReason, x.StopXmm, x.StopZmm, x.StopStatus,
                crabs[x.BoxId].OrderBy(code => code, StringComparer.Ordinal).ToList()))
            .ToList();
    }

    // 2026-12-01 22:00 (+07): ghi bốn góc: chỉ quản trị viên trại của khu, khung đang cho dùng và còn kết nối.
    public async Task RequireCornerWriteAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await _areas.EnsureAsync(rail.FarmingAreaId, manage: true, ct);
        if (!rail.IsEnabled)
            throw AppException.Conflict(LockedMessage);
        var seen = rail.ControllerDeviceId is Guid controllerId ? (await _uow.Devices.GetByIdAsync(controllerId, ct))?.LastSeenAt : null;
        if (seen is not DateTime last || last <= DateTime.UtcNow.AddSeconds(-OnlineSeconds))
            throw AppException.Conflict("Controller đang mất kết nối.");
    }

    /// <summary>Khung ray mà mạch này điều khiển (dùng cho hình xem trực tiếp).</summary>
    public async Task<Guid> RailOfDeviceAsync(string deviceCode, CancellationToken ct = default)
        => (await ControllerAsync(deviceCode, ct)).Rail.Id;

    public async Task EnsureKioskDeviceAsync(string deviceCode, Guid kioskId, CancellationToken ct = default)
    {
        var (device, rail) = await ControllerAsync(deviceCode, ct);
        if (kioskId == Guid.Empty || device.KioskId != kioskId || rail.KioskId != kioskId ||
            device.FarmingAreaId != rail.FarmingAreaId ||
            device.EdgeState is not ("Approved" or "Online") ||
            device.Status == DeviceStatus.Maintenance)
            throw AppException.Forbidden("Mạch không thuộc Kiosk đã xác thực.");
    }

    public async Task MoveSlotAsync(Guid railId, Guid boxId, int tier, int column, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await ChangeAsync(railId, manage: true,
            (rig, role) => !InsideLayout(rail, tier, column)
                ? new RailDecision(false, "BR-87")
                : rig.MoveSlot(role, boxId, tier, column), ct);
    }

    public Task SetEnabledAsync(Guid railId, Guid boxId, bool enabled, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.SetEnabled(role, boxId, enabled), ct);

    public Task SetLayoutAsync(Guid railId, int tiers, int columns, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) =>
            {
                if (tiers < 1 || columns < 1)
                    return new RailDecision(false, "BR-75");
                // 2026-11-29 20:15 (+07): không thu nhỏ giá khi còn hộp nằm ngoài kích thước mới.
                if (rig.Slots.Any(x => x.Tier >= tiers || x.Column >= columns))
                    return new RailDecision(false, "BR-87");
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
        var (actor, rail) = await RequireSetupAsync(railId, ct);
        // 2026-11-29 20:15 (+07): BR-84 cho thử lại tối đa 2 lần.
        if (speed is < 1 or > 100 || settle is < 0 or > 5000 || retries is < 0 or > RailRig.MaxRetries)
            throw AppException.BadRequest("BR-75");
        var before = $"{rail.SpeedPercent},{rail.SettleMs},{rail.UseIrLamp},{rail.CaptureRetries}";
        rail.SpeedPercent = speed;
        rail.SettleMs = settle;
        rail.UseIrLamp = ir;
        rail.CaptureRetries = retries;
        _uow.CameraRails.Update(rail);
        await AuditAsync(actor.Id, rail.Id, "BR-73", before + " => " + $"{speed},{settle},{ir},{retries}", ct);
        await _uow.SaveChangesAsync(ct);
    }

    public Task ResumeAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.ResumeSchedule(role), ct);

    // 2026-12-01 19:10 (+07): mở một lượt chụp theo lịch ngay, vòng quét 5 giây cho khung chạy.
    public Task RunScheduleNowAsync(Guid railId, CancellationToken ct = default)
        => RunScheduleNowAsync(railId, DateTime.UtcNow, ct);

    public Task RunScheduleNowAsync(Guid railId, DateTime now, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.RunScheduleNow(role, ToLocal(now).ToString(ManualFormat, CultureInfo)), ct);

    public Task StopScheduleAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.StopSchedule(role), ct);

    public async Task<Guid> JogAsync(Guid railId, string axis, decimal distance, CancellationToken ct = default)
    {
        axis = axis.Trim().ToLowerInvariant();
        var runId = Guid.NewGuid();
        await ChangeAsync(railId, manage: true,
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
            }, rackStep: RackStep.Jog, newRunId: runId);
        return runId;
    }

    // 2026-12-01 10:33 (+07): đưa camera tới tọa độ (mm). Mạch chạy hai trục cùng lúc theo đường thẳng.
    public Task MoveToAsync(Guid railId, decimal x, decimal z, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.PointMove(role, new RailPoint(x, z)),
            ct,
            rail =>
            {
                rail.TargetXmm = Math.Round(x, 2);
                rail.TargetZmm = Math.Round(z, 2);
            }, rackStep: RackStep.Move);

    public Task CancelAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, role) => rig.Cancel(role), ct, rackStep: RackStep.Cancel);

    public async Task InterpolateAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await ChangeAsync(railId, manage: true,
            (rig, role) => rig.FillFromCorners(role, rail.TierCount, rail.ColumnCount), ct, rackStep: RackStep.StandaloneOnly);
    }

    public async Task<RailStatus> StartNextAsync(Guid railId, CancellationToken ct = default)
    {
        var (actor, rail) = await RequireSetupAsync(railId, ct);
        var rig = await LoadRigAsync(rail, ct);
        var before = Describe(rail, rig);
        var gaps = new List<string>();
        var (decision, _) = await AdvanceAsync(rail, rig, DateTime.UtcNow, gaps, ct);
        if (!decision.Ok && decision.Code is not ("BR-90" or "BR-74" or "BR-78"))
            throw AppException.BadRequest(decision.Code);
        await SaveRigAsync(rail, rig, ct);
        await SyncRunAsync(rail, rig, decision.Code, null, gaps, ct);
        await RaiseGapAlertAsync(rail, gaps, ct);
        await AuditAsync(actor.Id, rail.Id, decision.Code, before + " => " + Describe(rail, rig), ct);
        await _uow.SaveChangesAsync(ct);
        if (!decision.Ok && decision.Code != "BR-90")
            throw AppException.BadRequest(decision.Code);
        var waiting = rig.Waiting.Count(x => x.Status == "waiting");
        return await MapStatusAsync(rail, waiting, ct);
    }

    public Task MarkStoppedAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, _) => rig.MarkStoppedAtBox(), ct);

    public async Task AcceptImageAsync(Guid railId, Guid boxId, Guid? mediaId = null, CancellationToken ct = default)
    {
        if (mediaId is Guid id)
            await CheckImageAsync(id, boxId, ct);
        await ChangeAsync(railId, manage: true,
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
        => ChangeAsync(railId, manage: true,
            (rig, _) => rig.FailCapture(), ct, saveCodes: "BR-84");

    public Task MotionFaultAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
            (rig, _) => rig.MotionFault(), ct, saveCodes: "BR-85");

    public Task LostServerAsync(Guid railId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: true,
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
        // 2026-11-30 00:55 (+07): quá hạn mà bộ chạy lịch chưa kịp ghi thì vẫn trả "hết hạn".
        var status = row.Status == "waiting" && DateTime.UtcNow > row.ExpiresAt ? "expired" : row.Status;
        return new RailCaptureView(
            row.Id, row.CameraRailId, row.BoxId, status, row.RequestedAt, row.ExpiresAt, mediaId);
    }

    // 2026-11-30 01:00 (+07): các yêu cầu chụp ngay chưa kết thúc của một khung, để máy khác và lần mở sau
    // vẫn thấy hộp đang chờ và hủy được.
    public async Task<IReadOnlyList<RailCaptureView>> OpenCapturesAsync(Guid railId, CancellationToken ct = default)
    {
        var rail = await LoadRailAsync(railId, ct);
        await RequireViewAsync(rail.FarmingAreaId, ct);
        var now = DateTime.UtcNow;
        var rows = await _uow.RailCaptureRequests.FindAsync(
            x => x.CameraRailId == railId
                && (x.Status == "moving" || x.Status == "capturing"
                    || (x.Status == "waiting" && x.ExpiresAt >= now)), ct);
        return rows.OrderBy(x => x.RequestedAt)
            .Select(x => new RailCaptureView(
                x.Id, x.CameraRailId, x.BoxId, x.Status, x.RequestedAt, x.ExpiresAt, null))
            .ToList();
    }

    public Task CancelCaptureAsync(Guid railId, Guid requestId, CancellationToken ct = default)
        => ChangeAsync(railId, manage: false,
            (rig, role) => rig.CancelAsk(role, requestId), ct);

    public async Task<Guid> AddScheduleAsync(Guid railId, int minuteOfDay, string days, CancellationToken ct = default)
    {
        var (actor, _) = await RequireSetupAsync(railId, ct);
        days = days.Trim();
        if (minuteOfDay is < 0 or > 1439 || days.Length != 7 || days.Any(ch => ch is not ('0' or '1')))
            throw AppException.BadRequest("BR-75");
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
        // Xem lịch vẫn được khi khung đang tạm khóa; sửa thì không.
        var rail = await LoadRailAsync(railId, ct);
        await _areas.EnsureAsync(rail.FarmingAreaId, manage: true, ct);
        var rows = await _uow.RailCaptureSchedules.FindAsync(x => x.CameraRailId == railId, ct);
        return rows.OrderBy(x => x.MinuteOfDay)
            .Select(x => new RailScheduleView(x.Id, x.MinuteOfDay, x.Days, x.Enabled))
            .ToList();
    }

    public async Task UpdateScheduleAsync(
        Guid railId, Guid scheduleId, int minuteOfDay, string days, bool enabled, CancellationToken ct = default)
    {
        var (actor, _) = await RequireSetupAsync(railId, ct);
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
        var (actor, _) = await RequireSetupAsync(railId, ct);
        var row = await _uow.RailCaptureSchedules.GetByIdAsync(scheduleId, ct)
            ?? throw AppException.NotFound("RailCaptureSchedule");
        if (row.CameraRailId != railId)
            throw AppException.NotFound("RailCaptureSchedule");
        _uow.RailCaptureSchedules.Remove(row);
        await AuditAsync(actor.Id, railId, "BR-73", row.MinuteOfDay + " => deleted", ct);
        await _uow.SaveChangesAsync(ct);
    }

    // 2026-11-29 20:15 (+07): lịch sử lọc theo hộp, kết quả, khoảng thời gian; kèm mã hộp và lý do.
    public async Task<IReadOnlyList<RailRunView>> RunsAsync(
        Guid railId, CancellationToken ct = default, RailRunFilter? filter = null)
    {
        var rail = await LoadRailAsync(railId, ct);
        await RequireViewAsync(rail.FarmingAreaId, ct);
        filter ??= new RailRunFilter();
        var query = _uow.RailCaptureRuns.Query().Where(x => x.CameraRailId == railId);
        if (filter.BoxId is Guid box)
            query = query.Where(x => x.BoxId == box);
        if (!string.IsNullOrWhiteSpace(filter.Phase))
        {
            var phase = filter.Phase.Trim().ToLowerInvariant();
            query = query.Where(x => x.Phase == phase);
        }
        if (filter.From is DateTime from)
        {
            var fromUtc = AsUtc(from);
            query = query.Where(x => x.StartedAt >= fromUtc);
        }
        if (filter.To is DateTime to)
        {
            var toUtc = AsUtc(to);
            query = query.Where(x => x.StartedAt <= toUtc);
        }
        var take = Math.Clamp(filter.Take ?? DefaultRunTake, 1, MaxRunTake);
        var rows = await query.OrderByDescending(x => x.StartedAt).Take(take).ToListAsync(ct);
        var boxIds = rows.Where(x => x.BoxId != null).Select(x => x.BoxId!.Value).Distinct().ToList();
        var codes = (await _uow.Boxes.FindAsync(x => boxIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id, x => x.Code);
        var mediaIds = rows.Where(x => x.MediaAssetId.HasValue).Select(x => x.MediaAssetId!.Value).ToList();
        var mediaAssets = (await _uow.MediaAssets.FindAsync(x => mediaIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id);
        var crabIds = mediaAssets.Values.Where(x => x.CrabId.HasValue)
            .Select(x => x.CrabId!.Value).Distinct().ToList();
        var imageCrabs = (await _uow.Crabs.FindAsync(x => crabIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id);
        var currentBoxIds = imageCrabs.Values.Where(x => x.BoxId.HasValue)
            .Select(x => x.BoxId!.Value).Distinct().ToList();
        var currentBoxCodes = (await _uow.Boxes.FindAsync(x => currentBoxIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id, x => x.Code);
        var detections = (await _uow.AiDetections.FindAsync(x => x.MediaId.HasValue
            && mediaIds.Contains(x.MediaId.Value) && x.InferenceJobId == null, ct))
            .GroupBy(x => x.MediaId!.Value)
            .ToDictionary(x => x.Key, x => x.OrderByDescending(d => d.DetectedAt).First());
        // 2026-12-03 18:05 (+07): quản trị viên trại nay xem được ảnh khung ray (MediaAssetAreaGuard), nên danh sách
        // lượt chụp trả mã ảnh cho mọi người xem được khung. Trước đây ẩn mã ảnh nên giao diện báo "Chưa có ảnh"
        // dù ảnh đã lên Drive. Quyền mở ảnh vẫn kiểm riêng ở /api/media/{id}/content.
        return rows.Select(x => new RailRunView(
                x.Id, x.BoxId, x.Kind, x.Phase, x.Attempts, x.Gap, x.StartedAt, x.FinishedAt,
                x.MediaAssetId,
                x.BoxId is Guid id ? codes.GetValueOrDefault(id) : null, x.Reason,
                x.MediaAssetId is Guid mid && detections.TryGetValue(mid, out var detection)
                    ? detection.Status : x.MediaAssetId is Guid imageId
                        ? !mediaAssets.TryGetValue(imageId, out var asset) || asset.CrabId == null ? "skipped" : "pending" : null,
                x.MediaAssetId is Guid failedId && detections.TryGetValue(failedId, out var failedDetection)
                    && failedDetection.Status == "failed" ? failedDetection.ResultJson : null,
                x.MediaAssetId is Guid updatedId && detections.TryGetValue(updatedId, out var updatedDetection)
                    ? updatedDetection.DetectedAt : null,
                x.MediaAssetId is Guid resultId && detections.TryGetValue(resultId, out var resultDetection)
                    && resultDetection.Status == "completed" ? resultDetection.DetectionType : null,
                x.MediaAssetId is Guid crabMediaId && mediaAssets.TryGetValue(crabMediaId, out var crabMedia)
                    && crabMedia.CrabId is Guid imageCrabId && imageCrabs.TryGetValue(imageCrabId, out var imageCrab)
                    ? imageCrab.Code : null,
                x.MediaAssetId is Guid movedMediaId && mediaAssets.TryGetValue(movedMediaId, out var movedMedia)
                    && movedMedia.CrabId is Guid movedCrabId && imageCrabs.TryGetValue(movedCrabId, out var movedCrab)
                    && movedCrab.BoxId != x.BoxId,
                x.MediaAssetId is Guid currentMediaId && mediaAssets.TryGetValue(currentMediaId, out var currentMedia)
                    && currentMedia.CrabId is Guid currentCrabId && imageCrabs.TryGetValue(currentCrabId, out var currentCrab)
                    && currentCrab.BoxId is Guid currentBox && currentBoxCodes.TryGetValue(currentBox, out var currentCode)
                    ? currentCode : null,
                x.MediaAssetId is Guid capturedMediaId && mediaAssets.TryGetValue(capturedMediaId, out var capturedMedia)
                    ? capturedMedia.CapturedAtUtc : null))
            .ToList();
    }

    // Giờ không ghi múi được hiểu là giờ tại trại.
    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => ToUtc(value)
    };

    public async Task<RailJob?> JobForDeviceAsync(string deviceCode, CancellationToken ct = default)
    {
        var code = deviceCode.Trim();
        var device = await _uow.Devices.FirstOrDefaultAsync(
            d => d.DeviceCode.ToLower() == code.ToLower(), ct);
        if (device is null)
            return null;
        var rail = await _uow.CameraRails.FirstOrDefaultAsync(x => x.ControllerDeviceId == device.Id && x.OperationMode == CameraRail.Hardware, ct);
        if (rail is null)
            return null;
        if (rail.FarmingRowId != null && HardwareControlGuard.IsRailDisabled(_configuration,
                rail.OperationMode == CameraRail.Hardware && rail.ControllerDeviceId.HasValue)) return null;
        // A legacy job poll identifies neither the Kiosk nor the board MAC.
        var heartbeat = device.KioskId == null && Seen(device);
        // 2026-11-30 22:47 (+07): lệnh nhả động cơ để quá lâu thì bỏ, không để động cơ nhả bất ngờ.
        var pendingRackMove = rail.FarmingRowId != null && rail.CurrentPhase == "moving"
            && rail.CurrentKind is "home" or "goto" or "manual";
        if ((rail.CurrentKind == "release" || pendingRackMove) && rail.CurrentLeasedAt is DateTime asked
            && asked < DateTime.UtcNow - ReleaseTtl)
        {
            var stale = await LoadRigAsync(rail, ct);
            stale.AbandonCurrent();
            await SaveRigAsync(rail, stale, ct);
            await SyncRunAsync(rail, stale, "unknown", null, new List<string>(), ct,
                reason: "Kiosk không nhận lệnh kịp, đã bỏ lệnh.");
            await _uow.SaveChangesAsync(ct);
            return null;
        }
        if (pendingRackMove && !(await MapStatusAsync(rail, 0, ct)).Online) return null;
        var boxSlot = rail.CurrentBoxId is Guid currentBox && rail.CurrentKind != "home"
            ? await _uow.RailBoxSlots.FirstOrDefaultAsync(s => s.CameraRailId == rail.Id && s.BoxId == currentBox, ct)
            : null;
        // Không giao bất kỳ việc có chuyển động nào khi ESP chưa xác nhận bảo vệ NC.
        // Giữ việc để tiếp tục sau khi sửa dây và bật bảo vệ; lệnh Dừng vẫn được giao.
        var ncOffBlocked = rail.LimitsEnabled == false
            && !(rail.CurrentKind is "manual" or "goto" || rail.CurrentKind == "home" && rail.IsHomed);
        // Once leased, Kiosk monitors the ESP and needs the same job to handle a limit stop.
        var handlingLimits = rail.CurrentPhase is ("received" or "limit_wait")
            && rail.CurrentKind is ("goto" or "scheduled" or "makeup" or "immediate");
        if (!handlingLimits && rail.CurrentKind is ("home" or "manual" or "goto" or "immediate" or "scheduled" or "makeup")
            && (rail.LimitsEnabled is null || (rail.LimitsEnabled == true
                && (rail.LimitOpen is null || (rail.CurrentKind is not ("manual" or "home") && rail.LimitOpen != 0
                    && !(rail.CurrentKind == "goto" && LeavesOpenLimits(rail))
                    && !(rail.CurrentKind == "scheduled" && LeavesOpenLimits(rail, boxSlot?.StopXmm, boxSlot?.StopZmm))))) || ncOffBlocked))
        {
            if (heartbeat)
                await _uow.SaveChangesAsync(ct);
            return null;
        }
        var lease = rail.CurrentKind is not null && rail.CurrentPhase is null or "moving";
        if (lease)
        {
            rail.CurrentPhase = "received";
            _uow.CameraRails.Update(rail);
        }
        if (heartbeat || lease)
            await _uow.SaveChangesAsync(ct);
        if (rail.CurrentKind is null)
            return null;
        decimal? x = null;
        decimal? z = null;
        string? boxCode = null;
        if (rail.CurrentKind == "goto")
        {
            x = rail.TargetXmm;
            z = rail.TargetZmm;
        }
        if (rail.CurrentBoxId is Guid boxId && rail.CurrentKind != "home")
        {
            x = boxSlot?.StopXmm;
            z = boxSlot?.StopZmm;
            boxCode = (await _uow.Boxes.GetByIdAsync(boxId, ct))?.Code;
        }
        var run = await OpenRunAsync(rail.Id, ct);
        var camera = rail.CameraDeviceId is Guid cameraId
            ? await _uow.Devices.GetByIdAsync(cameraId, ct)
            : null;
        return new RailJob(
            rail.Id, rail.CurrentKind, rail.CurrentBoxId, x, z, rail.CurrentPhase,
            rail.CurrentKind == "manual" ? rail.JogAxis : null,
            rail.CurrentKind == "manual" ? rail.JogDistanceMm : null,
            run?.Id, rail.CurrentAttempts, Math.Clamp(rail.CaptureRetries, 0, RailRig.MaxRetries),
            rail.SpeedPercent, rail.SettleMs, rail.UseIrLamp, rail.MaxXmm, rail.MaxZmm,
            camera?.SnapshotUrl, camera?.StreamUrl, boxCode, rail.IsHomed,
            rail.CurrentLeasedAt is DateTime issued
                ? new DateTimeOffset(DateTime.SpecifyKind(issued, DateTimeKind.Utc)).ToUnixTimeMilliseconds()
                : null);
    }

    // Chỉ ghi lại mốc khi mốc cũ đã quá vài giây, để không ghi dữ liệu mỗi lần hỏi.
    private static bool Seen(Device device)
    {
        var now = DateTime.UtcNow;
        // 2026-12-03 15:40 (+07): mạch đang hỏi việc thì coi là Online (Kết nối controller đòi Status Online);
        // trạng thái Bảo trì giữ nguyên. Đổi trạng thái thì phải lưu dù mốc cũ còn mới.
        var wasOffline = MarkOnline(device);
        if (!wasOffline && device.LastSeenAt is DateTime seen && seen > now.AddSeconds(-HeartbeatSeconds))
            return false;
        device.LastSeenAt = now;
        return true;
    }

    private static bool MarkOnline(Device device)
    {
        if (device.Status != DeviceStatus.Offline) return false;
        device.Status = DeviceStatus.Online;
        return true;
    }

    private async Task<RailCaptureRun?> OpenRunAsync(Guid railId, CancellationToken ct)
        => (await _uow.RailCaptureRuns.FindAsync(x => x.CameraRailId == railId && x.FinishedAt == null, ct))
            .FirstOrDefault(x => x.FinishedAt == null);

    private async Task<(Device Device, CameraRail Rail)> ControllerAsync(string deviceCode, CancellationToken ct)
    {
        var code = (deviceCode ?? string.Empty).Trim();
        var device = await _uow.Devices.FirstOrDefaultAsync(
            d => d.DeviceCode.ToLower() == code.ToLower(), ct)
            ?? throw AppException.NotFound("Device");
        var rail = await _uow.CameraRails.FirstOrDefaultAsync(x => x.ControllerDeviceId == device.Id && x.OperationMode == CameraRail.Hardware, ct)
            ?? throw AppException.NotFound("CameraRail");
        return (device, rail);
    }

    // 2026-11-29 19:48 (+07): sự kiện "image" nhận thêm mã ảnh để gắn vào lượt chụp.
    // Sự kiện khác bỏ qua mã ảnh. Không gửi mã ảnh thì chạy như trước.
    public Task ReportFromDeviceAsync(
        string deviceCode, string evt, Guid? boxId, Guid? mediaId = null, CancellationToken ct = default)
        => ReportAsync(new RailReport(deviceCode, evt, boxId, mediaId), ct);

    // 2026-11-29 20:15 (+07): thêm "homed", "moved", "position"; kiểm đúng lượt, đúng hộp; lưu vị trí và lý do.
    public Task ReportMachineAsync(RailReport report, CancellationToken ct = default)
        => ReportAsync(report, ct, machineCoordinates: true);

    public Task ReportAsync(RailReport report, CancellationToken ct = default)
        => ReportAsync(report, ct, machineCoordinates: false);

    private async Task ReportAsync(RailReport report, CancellationToken ct, bool machineCoordinates)
    {
        var (device, rail) = await ControllerAsync(report.DeviceCode, ct);
        // Controller coordinates increase left/down. Row calibration uses right/up.
        // Standalone rail clients still consume the original controller coordinates.
        if (machineCoordinates && rail.FarmingRowId.HasValue)
            report = report with { X = -report.X, Z = -report.Z };
        var evt = (report.Event ?? string.Empty).Trim().ToLowerInvariant();
        if (device.KioskId == null)
        {
            MarkOnline(device);
            device.LastSeenAt = DateTime.UtcNow;
        }
        if (report.LimitsEnabled is bool limitsEnabled) rail.LimitsEnabled = limitsEnabled;
        if (report.LimitOpen is int open && open is >= 0 and <= 15) rail.LimitOpen = open;
        if (evt is "limit_wait" or "limit_continue")
        {
            var run = await OpenRunAsync(rail.Id, ct);
            if (run is null || report.RunId != run.Id || run.Kind != rail.CurrentKind
                || !rail.IsEnabled || rail.MotorsReleased
                || rail.CurrentKind is not ("goto" or "scheduled" or "makeup" or "immediate")
                || rail.CurrentPhase is not ("received" or "limit_wait"))
                throw AppException.Conflict("Lượt điều khiển không còn hiệu lực.");
            rail.CurrentPhase = evt == "limit_wait" ? "limit_wait" : "received";
            run.Phase = evt;
            run.UpdatedAt = DateTime.UtcNow;
            StampPosition(rail, report);
            _uow.CameraRails.Update(rail);
            _uow.RailCaptureRuns.Update(run);
            await _uow.SaveChangesAsync(ct);
            return;
        }
        if (evt == "limits")
        {
            if (rail.LimitOpen == 0 && rail.FaultReason?.Contains("công tắc", StringComparison.OrdinalIgnoreCase) == true)
            {
                rail.FaultReason = null;
                rail.InError = false;
            }
            _uow.CameraRails.Update(rail);
            if (rail.LimitOpen is > 0 && _alerts is not null)
                await _alerts.RaiseOnceAsync("rail_limit", "CameraRail", rail.Id.ToString("D"),
                    "Công tắc hành trình khung " + rail.Code + " đang tác động hoặc dây bị hở. " +
                    (rail.LimitsEnabled == true ? "ESP đã khóa chuyển động. " : "Bảo vệ đang tắt; điều khiển tay không có tự dừng ở biên. ") +
                    "Kiểm tra bốn công tắc trước khi chạy lại.",
                    NotificationTypeCodes.RailCaptureFailed, rail.FarmingAreaId,
                    new Dictionary<string, string?> { ["targetType"] = "cameraRail", ["targetId"] = rail.Id.ToString("D") }, ct);
            else if (rail.LimitOpen == 0 && _alerts is not null)
                await _alerts.ClearAsync("rail_limit", "CameraRail", rail.Id.ToString("D"), ct);
            await _uow.SaveChangesAsync(ct);
            return;
        }
        if (evt is "position" or "position_sync")
        {
            // Position-only messages have no run ID. Never replace a confirmed stop with late progress.
            if (evt == "position" && rail.FarmingRowId != null && rail.CurrentKind == null) return;
            if (evt == "position_sync" && rail.CurrentKind != null) return;
            StampPosition(rail, report);
            _uow.CameraRails.Update(rail);
            await _uow.SaveChangesAsync(ct);
            return;
        }
        var image = evt == "image" ? report.MediaAssetId : null;
        if (image is Guid late && report.RunId is Guid pastId
            && await _uow.RailCaptureRuns.GetByIdAsync(pastId, ct) is { FinishedAt: not null } past
            && past.CameraRailId == rail.Id)
        {
            await AttachLateImageAsync(past, report.BoxId, late, ct);
            return;
        }
        // Lỗi chuyển động và mất liên lạc luôn được nhận, dù thuộc lượt nào.
        if (report.RunId is Guid runId && evt is not ("fault" or "limit_stopped" or "lost")
            && (await OpenRunAsync(rail.Id, ct))?.Id != runId)
            throw AppException.Conflict("BR-77");
        if (report.BoxId is Guid reported && evt is "stopped" or "fail" && rail.CurrentBoxId != reported)
            throw AppException.BadRequest("BR-77");
        if (image is Guid media && report.BoxId is Guid imageBox)
            await CheckImageAsync(media, imageBox, ct);
        if (rail.FarmingRowId != null && evt is "homed" or "moved")
        {
            if (report.RunId == null || rail.CurrentPhase != "received"
                || (evt == "homed" ? rail.CurrentKind != "home" : rail.CurrentKind is not ("goto" or "manual")))
                throw AppException.Conflict("Lượt điều khiển không khớp với phản hồi.");
            // Jog distances are relative and validated by Kiosk against the ESP's starting position.
            var arrived = rail.CurrentKind == "manual"
                ? report.X.HasValue && report.Z.HasValue
                : ArrivedAtTarget(rail, report);
            if (!arrived)
            {
                evt = "fault";
                report = report with { Reason = "Controller chưa xác nhận đúng tọa độ đích. Cần về gốc lại." };
            }
        }
        if (evt is "fault" or "limit_stopped") rail.FaultReason = report.Reason;
        if (evt == "homed") rail.FaultReason = null;
        var rig = await LoadRigAsync(rail, ct);
        var makeupBox = evt is "fail" or "fault" or "limit_stopped" && rig.Current?.Kind == "makeup" ? rig.Current.BoxId : null;
        if (evt == "limits_applied" && rig.Current?.Kind is string limitKind
            && ((limitKind == "limits_on" && report.LimitsEnabled != true)
                || (limitKind == "limits_off" && report.LimitsEnabled != false)))
            throw AppException.Conflict("ESP chưa xác nhận trạng thái công tắc hành trình.");
        var decision = evt switch
        {
            "stopped" => rig.MarkStoppedAtBox(),
            "image" when report.BoxId is Guid id => rig.AcceptImage(id),
            "fail" => rig.FailCapture(),
            "fault" => rig.MotionFault(),
            "limit_stopped" => rig.MotionFault(preserveOrigin: true),
            "lost" => rig.KioskLostServer(),
            "homed" => rig.FinishHome(),
            "moved" => rig.FinishManual(),
            "unhomed" => rig.LoseOrigin(),
            "released" => rig.NoteReleased(),
            "locked" => rig.NoteLocked(),
            "limits_applied" => rig.FinishLimitSwitches(),
            _ => throw AppException.BadRequest("BR-77")
        };
        if (!decision.Ok && decision.Code is not ("BR-84" or "BR-85"))
            throw AppException.BadRequest(decision.Code);
        if (decision.Code == "homed")
        {
            // The end-of-round home must not make boxes in that round eligible again.
            if ((await OpenRunAsync(rail.Id, ct))?.Reason != ScheduledHomeReason)
                StampHomed(rail);
            if (report.LimitsEnabled == true && report.MeasuredMaxX is >= 20 and <= 10000
                && report.MeasuredMaxZ is >= 20 and <= 10000)
            {
                var dimensions = rig.SetLimits(RailRole.FarmAdmin, report.MeasuredMaxX.Value, report.MeasuredMaxZ.Value);
                if (!dimensions.Ok) throw AppException.BadRequest(dimensions.Code);
            }
        }
        if (rail.FarmingRowId != null && evt == "fail" && rail.CurrentKind == "goto")
            rig.LoseOrigin();
        StampPosition(rail, report);
        await SaveRigAsync(rail, rig, ct);
        var gaps = new List<string>();
        await SyncRunAsync(rail, rig, decision.Code, image, gaps, ct, reason: report.Reason);
        await RaiseGapAlertAsync(rail, gaps, ct);
        await RaiseLostAlertAsync(rail, decision.Code, ct);
        await _uow.SaveChangesAsync(ct);
        if (evt == "homed" && _alerts is not null)
            await _alerts.ClearAsync("rail_motion_fault", "CameraRail", rail.Id.ToString("D"), ct);
        if (evt == "fault" && _alerts is not null)
            await _alerts.RaiseOnceAsync("rail_motion_fault", "CameraRail", rail.Id.ToString("D"),
                "Khung ray " + rail.Code + " đã dừng do lỗi: " + (report.Reason ?? "Chưa rõ nguyên nhân") +
                ". Kiểm tra mạch, công tắc và vị trí trước khi tự tìm gốc lại.",
                NotificationTypeCodes.RailCaptureFailed, rail.FarmingAreaId,
                new Dictionary<string, string?> { ["targetType"] = "cameraRail", ["targetId"] = rail.Id.ToString("D") }, ct);
        if (makeupBox is Guid failedBox && decision.Code is "BR-84" or "BR-85" && rig.Current == null)
            await RaiseMakeupFailedAsync(rail, failedBox, ct);
    }

    private static void StampPosition(CameraRail rail, RailReport report)
    {
        // Cột lưu được tối đa 999999.99 mm.
        if (report.X is >= -999999 and <= 999999 && report.Z is >= -999999 and <= 999999)
        {
            rail.PositionXmm = Math.Round(report.X.Value, 2);
            rail.PositionZmm = Math.Round(report.Z.Value, 2);
        }
    }

    // 2026-11-29 20:15 (+07): BR-86: mất liên lạc thì trại giữ ảnh và gửi bù. Ảnh bù gắn vào đúng lượt
    // đã đóng vì thiếu ảnh. Lượt bị hủy thì không nhận.
    private static bool AcceptsLateImage(string phase)
        => phase is "gap" or "lost" or "unknown" or "fault";

    private async Task AttachLateImageAsync(RailCaptureRun run, Guid? boxId, Guid mediaId, CancellationToken ct)
    {
        if (boxId is not Guid box || run.BoxId != box)
            throw AppException.BadRequest("BR-77");
        if (run.MediaAssetId == mediaId)
            return;
        if (run.MediaAssetId != null || !AcceptsLateImage(run.Phase))
            throw AppException.Conflict("BR-77");
        await CheckImageAsync(mediaId, box, ct);
        await ApplyLateImageAsync(run, mediaId, "Ảnh gửi bù sau khi lượt đã đóng.", ct);
        await _uow.SaveChangesAsync(ct);
    }

    // 2026-11-29 23:04 (+07): tách phần gắn ảnh vào lượt đã đóng để đối soát dùng chung.
    private async Task ApplyLateImageAsync(
        RailCaptureRun run, Guid mediaId, string reason, CancellationToken ct)
    {
        var box = run.BoxId;
        run.MediaAssetId = mediaId;
        run.Phase = "done";
        run.Gap = false;
        run.Reason = reason;
        _uow.RailCaptureRuns.Update(run);
        if (run.Kind == "immediate")
        {
            var asks = await _uow.RailCaptureRequests.FindAsync(
                x => x.CameraRailId == run.CameraRailId && x.BoxId == box
                    && x.RequestedAt <= run.StartedAt && (x.Status == "failed" || x.Status == "unknown"), ct);
            var ask = asks.OrderByDescending(x => x.RequestedAt).FirstOrDefault();
            if (ask != null)
            {
                ask.Status = "done";
                _uow.RailCaptureRequests.Update(ask);
            }
        }
    }

    /// <summary>
    /// Đối soát: tệp ảnh đã nằm trong kho nhưng chưa có bản ghi. Tạo bản ghi và gắn vào lượt đã đóng
    /// đang thiếu ảnh, trong một lần lưu. Không gắn vào lượt đang mở hoặc đã có ảnh.
    /// </summary>
    internal async Task<bool> RecoverImageAsync(Guid runId, MediaAsset asset, CancellationToken ct)
    {
        var run = await _uow.RailCaptureRuns.GetByIdAsync(runId, ct);
        if (run is null || !CanRecover(run))
            return false;
        var rail = await _uow.CameraRails.GetByIdAsync(run.CameraRailId, ct);
        if (rail is null)
            return false;
        asset.BoxId = run.BoxId;
        asset.DeviceId = rail.CameraDeviceId ?? rail.ControllerDeviceId;
        await _uow.MediaAssets.AddAsync(asset, ct);
        await ApplyLateImageAsync(run, asset.Id, "Ảnh khôi phục từ kho lưu khi đối soát.", ct);
        await _uow.SaveChangesAsync(ct);
        return true;
    }

    internal static bool CanRecover(RailCaptureRun run)
        => run.BoxId != null && run.FinishedAt != null && run.MediaAssetId == null
           && AcceptsLateImage(run.Phase);

    // 2026-11-29 20:15 (+07): kiểm trước khi lưu ảnh: ảnh phải thuộc lượt đang dừng đúng hộp (BR-77)
    // hoặc lượt đã đóng đang thiếu ảnh. Gửi lại ảnh đã nhận thì trả mã ảnh cũ.
    public async Task<RailUploadTicket> PrepareImageAsync(
        string deviceCode, Guid boxId, Guid? runId, CancellationToken ct = default, DateTime? capturedAtUtc = null)
    {
        var (_, rail) = await ControllerAsync(deviceCode, ct);
        var run = runId is Guid wanted
            ? await _uow.RailCaptureRuns.GetByIdAsync(wanted, ct)
            : await OpenRunAsync(rail.Id, ct);
        if (run is null || run.CameraRailId != rail.Id || run.BoxId != boxId)
            throw AppException.BadRequest("BR-77");
        if (run.MediaAssetId is null)
        {
            if (run.FinishedAt != null && !AcceptsLateImage(run.Phase))
                throw AppException.Conflict("BR-77");
            if (run.FinishedAt == null && (rail.CurrentPhase != "stopped" || rail.CurrentBoxId != boxId))
                throw AppException.BadRequest("BR-77");
        }
        if (capturedAtUtc is DateTime at && (at < run.StartedAt.AddSeconds(-2) || at > DateTime.UtcNow.AddSeconds(2)))
            throw AppException.BadRequest("Giờ chụp không thuộc lượt chạy. Kiểm tra đồng hồ Kiosk.");
        Guid? occupant = null;
        if (capturedAtUtc is DateTime captured)
        {
            var allocations = (await _uow.CrabBoxAllocations.FindAsync(x => x.BoxId == boxId
                && x.StartTime <= captured && (x.EndTime == null || captured < x.EndTime), ct))
                .Select(x => x.CrabId).Distinct().Take(2).ToArray();
            if (allocations.Length == 1) occupant = allocations[0];
        }
        // 2026-11-29 23:04 (+07): lần gửi trước đã lưu ảnh nhưng chưa kịp gắn vào lượt thì dùng lại,
        // không tải lên kho lần nữa.
        Guid? stored = null;
        if (run.MediaAssetId is null)
        {
            var mark = RunMark(run.Id);
            var saved = (await _uow.MediaAssets.FindAsync(
                    x => x.Notes == mark && x.BoxId == boxId && x.UploadedBy == null, ct))
                .OrderByDescending(x => x.CreatedAt).FirstOrDefault();
            if (saved != null && !await _uow.RailCaptureRuns.AnyAsync(x => x.MediaAssetId == saved.Id, ct))
                stored = saved.Id;
        }
        var box = await _uow.Boxes.GetByIdAsync(boxId, ct);
        var row = box?.FarmingRowId is Guid rid ? await _uow.FarmingRows.GetByIdAsync(rid, ct) : null;
        var area = await _uow.FarmingAreas.GetByIdAsync(rail.FarmingAreaId, ct);
        var folder = MediaStorageLayout.RailCapture(
            MediaFolderPath.Leaf(rail.FarmingAreaId, area?.Code),
            MediaFolderPath.Leaf(row?.Id, row?.Code),
            MediaFolderPath.Leaf(boxId, box?.Code),
            MediaFolderPath.Leaf(rail.Id, rail.Code),
            run.Id,
            capturedAtUtc ?? DateTime.UtcNow);
        return new RailUploadTicket(
            rail.Id, run.Id, rail.CameraDeviceId ?? rail.ControllerDeviceId ?? throw AppException.Conflict("Khung ray chưa gắn bộ mạch."),
            occupant, run.MediaAssetId, stored, DriveFolder: folder);
    }

    /// <summary>Ghi chú trên bản ghi ảnh để biết ảnh thuộc lượt chụp nào.</summary>
    public static string RunMark(Guid runId) => "rail-run:" + runId.ToString("N");

    private async Task ChangeAsync(
        Guid railId,
        bool manage,
        Func<RailRig, RailRole, RailDecision> act,
        CancellationToken ct,
        Action<CameraRail>? stamp = null,
        string? saveCodes = null,
        Guid? mediaId = null,
        RackStep rackStep = RackStep.None,
        Guid? newRunId = null, Guid? cancelRunId = null, bool allowDetachedSlotRemoval = false)
    {
        var actor = await RequireAsync(ct);
        var rail = await LoadRailAsync(railId, ct);
        // manage = true: chỉ quản trị viên của khu. Quản trị hệ thống không thao tác trên khung của trại.
        await _areas.EnsureAsync(rail.FarmingAreaId, manage, ct);
        var canRemoveDetachedSlot = allowDetachedSlotRemoval
            && rail.OperationMode == CameraRail.Hardware
            && rail.ControllerDeviceId == null
            && rail.CurrentKind == null;
        if (!rail.IsEnabled && !canRemoveDetachedSlot)
            throw AppException.Conflict(LockedMessage);

        var role = Map(actor.Role);
        var rig = await LoadRigAsync(rail, ct);
        var before = Describe(rail, rig);
        var slotsBefore = SlotMarks(rig);
        if (cancelRunId.HasValue && (rail.CurrentKind != "goto" || (await OpenRunAsync(railId, ct))?.Id != cancelRunId))
            return; // A late stop from the preview tab must never cancel another command.
        await CheckRackStepAsync(rail, rig, rackStep, role, ct);
        var decision = act(rig, role);
        if (!decision.Ok && decision.Code != saveCodes)
            throw AppException.BadRequest(decision.Code);
        var isRackGoto = rail.FarmingRowId.HasValue && rig.Current?.Kind == "goto"
            && rackStep is RackStep.Move or RackStep.BoxMove;
        if (isRackGoto) stamp?.Invoke(rail);
        var ncOffBlocked = rail.LimitsEnabled == false
            && !(rig.Current?.Kind is "manual" or "goto" || rig.Current?.Kind == "home" && rail.IsHomed);
        if (rail.OperationMode == CameraRail.Hardware
            && rig.Current?.Kind is ("home" or "manual" or "goto" or "immediate" or "scheduled" or "makeup")
            && (rail.LimitsEnabled is null || (rail.LimitsEnabled == true
                && (rail.LimitOpen is null || (rig.Current?.Kind is not ("manual" or "home") && rail.LimitOpen != 0
                    && !(isRackGoto && LeavesOpenLimits(rail))))) || ncOffBlocked))
            throw AppException.Conflict("Chưa thể chạy khung: chưa nhận trạng thái NC từ ESP, hoặc bảo vệ đang bật và có biên hở.");
        if (!isRackGoto) stamp?.Invoke(rail);
        if (rackStep == RackStep.Teach && rail.FarmingRowId != null
            && rig.Slots.Where(s => s.StopStatus == "valid").GroupBy(s => (s.StopX, s.StopZ)).Any(g => g.Count() > 1))
            throw AppException.BadRequest("Điểm này đã thuộc hộp khác. Chỉnh lại camera trước khi ghi.");
        await SaveRigAsync(rail, rig, ct);
        var gaps = new List<string>();
        await SyncRunAsync(rail, rig, decision.Code, mediaId, gaps, ct, newRunId: newRunId);
        await RaiseGapAlertAsync(rail, gaps, ct);
        await RaiseLostAlertAsync(rail, decision.Code, ct);
        await AuditAsync(
            actor.Id, rail.Id, decision.Code,
            before + " => " + Describe(rail, rig) + SlotChanges(slotsBefore, SlotMarks(rig)), ct);
        await _uow.SaveChangesAsync(ct);
    }

    private async Task<RailRig> LoadRigAsync(CameraRail rail, CancellationToken ct)
    {
        var slots = await _uow.RailBoxSlots.FindAsync(x => x.CameraRailId == rail.Id, ct);
        var asks = await _uow.RailCaptureRequests.FindAsync(x => x.CameraRailId == rail.Id
            && (x.Status == "waiting" || x.Status == "moving" || x.Status == "capturing"
                || x.Status == "makeup-waiting" || x.Status == "makeup-moving" || x.Status == "makeup-capturing"), ct);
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
        rig.CaptureRetries = Math.Clamp(rail.CaptureRetries, 0, RailRig.MaxRetries);
        rig.MotorsReleased = rail.MotorsReleased;
        rig.LoadRound(rail.ScheduleRound);
        return rig;
    }

    private async Task SaveRigAsync(CameraRail rail, RailRig rig, CancellationToken ct)
    {
        rail.IsHomed = rig.IsHomed;
        rail.InError = rig.InError;
        rail.MotorsReleased = rig.MotorsReleased;
        rail.SchedulePaused = rig.SchedulePaused;
        rail.MaxXmm = rig.MaxX;
        rail.MaxZmm = rig.MaxZ;
        if (rail.FarmingRowId != null) rail.CalibrationStatus = RackCalibrationStatus(rig);
        var sameStop = rail.CurrentPhase == "stopped"
            && rail.CurrentBoxId == rig.Current?.BoxId
            && rig.Current?.Phase == "stopped";
        // 2026-11-29 20:57 (+07): ghi mốc khi phát sinh việc mới, giữ nguyên khi việc cũ đổi trạng thái.
        if (rig.Current is null)
            rail.CurrentLeasedAt = null;
        else if (rail.CurrentLeasedAt is null
                 || rail.CurrentKind != rig.Current.Kind
                 || rail.CurrentBoxId != rig.Current.BoxId)
            rail.CurrentLeasedAt = DateTime.UtcNow;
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
        if (rig.Current?.Kind != "goto")
        {
            rail.TargetXmm = null;
            rail.TargetZmm = null;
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

        var changedAsks = rig.Waiting.Where(a => rig.LoadedAskStatus.GetValueOrDefault(a.Id) != a.Status).ToList();
        if (changedAsks.Count == 0) return;
        var changedIds = changedAsks.Select(a => a.Id).ToArray();
        var asks = await _uow.RailCaptureRequests.FindAsync(x => x.CameraRailId == rail.Id && changedIds.Contains(x.Id), ct);
        foreach (var ask in changedAsks)
        {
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
    }

    private async Task SameAreaBoxAsync(CameraRail rail, Guid boxId, CancellationToken ct)
    {
        var box = await _uow.Boxes.GetByIdAsync(boxId, ct) ?? throw AppException.NotFound("Box");
        var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct)
            ?? throw AppException.NotFound("FarmingRow");
        if (row.FarmingAreaId != rail.FarmingAreaId)
            throw AppException.BadRequest("Hộp không thuộc khu của khung ray.");
    }

    // Legacy commands, calibration and hardware registration must never target a virtual rail.
    private async Task<CameraRail> LoadRailAsync(Guid railId, CancellationToken ct)
    {
        var rail = await FindRailAsync(railId, ct);
        if (rail.OperationMode != CameraRail.Hardware)
            throw AppException.Conflict("Ray mô phỏng không nhận lệnh phần cứng.");
        return rail;
    }

    private async Task<CameraRail> FindRailAsync(Guid railId, CancellationToken ct)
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
        DateTime? clock = null, string? reason = null, Guid? newRunId = null)
    {
        var stamp = clock ?? DateTime.UtcNow;
        var open = await OpenRunAsync(rail.Id, ct);
        if (newRunId.HasValue && open != null)
            throw AppException.Conflict("Ray đang có lệnh chưa kết thúc.");
        var note = Clip(reason, 200);
        // 2026-11-29 20:15 (+07): việc đang chạy bị thay bằng việc khác (ví dụ về gốc) thì đóng lượt cũ.
        if (open != null && rig.Current != null
            && (open.Kind != rig.Current.Kind || open.BoxId != rig.Current.BoxId))
        {
            FinishRun(open, "cleared", false, stamp, null);
            open = null;
        }
        if (rig.Current != null)
        {
            if (open is null)
            {
                await _uow.RailCaptureRuns.AddAsync(new RailCaptureRun
                {
                    Id = newRunId ?? Guid.NewGuid(),
                    CameraRailId = rail.Id,
                    BoxId = rig.Current.BoxId,
                    Kind = rig.Current.Kind,
                    Phase = rig.Current.Phase,
                    Attempts = rig.Current.Attempts,
                    StartedAt = stamp,
                    Reason = code == RailRig.ReturnHomeCode ? ScheduledHomeReason : null
                }, ct);
                return;
            }
            open.BoxId = rig.Current.BoxId;
            open.Kind = rig.Current.Kind;
            if (open.Phase != "limit_continue" || rig.Current.Phase != "received")
                open.Phase = rig.Current.Phase;
            open.Attempts = rig.Current.Attempts;
            if (open.Reason != ScheduledHomeReason)
                open.Reason = note ?? open.Reason;
            _uow.RailCaptureRuns.Update(open);
            return;
        }
        if (open is null)
        {
            if (note != null && code is "BR-85" or "BR-86" or "failed" or "unhomed")
                await _uow.RailCaptureRuns.AddAsync(new RailCaptureRun
                {
                    CameraRailId = rail.Id,
                    Kind = code == "BR-85" ? "fault" : "status",
                    Phase = code == "BR-85" ? "fault" : "failed",
                    Reason = note,
                    StartedAt = stamp,
                    FinishedAt = stamp
                }, ct);
            return;
        }
        open.FinishedAt = stamp;
        open.Gap = rig.GapOpen;
        open.Phase = code switch
        {
            "BR-77" or "homed" or "moved" or "released" or "locked" or "limits_applied" => "done",
            "failed" => "failed",
            "BR-84" => "gap",
            "BR-85" => "fault",
            "BR-86" => "lost",
            "unhomed" => "failed",
            "unknown" => "unknown",
            _ => "cleared"
        };
        open.MediaAssetId = mediaId;
        // Lượt thành công thì bỏ lý do lỗi của các lần thử trước.
        open.Reason = open.Phase == "done" ? null : note ?? open.Reason;
        _uow.RailCaptureRuns.Update(open);
        // Chụp bù báo riêng theo từng hộp sau khi lượt bù kết thúc. Lượt chụp thường hết lần thử vẫn ghi cảnh báo hụt.
        if (open.Phase == "gap" && open.Kind != "makeup")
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

    // 2026-11-30 23:39 (+07): trạng thái, ô, lịch sử chỉ cho quản trị viên trại và quản lý trại của đúng khu.
    // Quản trị hệ thống và nhân viên không xem.
    private async Task RequireViewAsync(Guid areaId, CancellationToken ct)
    {
        var actor = await RequireAsync(ct);
        if (!MayView(actor.Role))
            throw AppException.Forbidden("BR-73");
        await _areas.EnsureAsync(areaId, manage: false, ct);
    }

    private async Task<Guid[]> VisibleAreaIdsAsync(Guid? farmingAreaId, Guid[]? farmingAreaIds, CancellationToken ct)
    {
        var actor = await RequireAsync(ct);
        if (!MayView(actor.Role))
            throw AppException.Forbidden("BR-73");
        return (await _areas.SelectionAsync(farmingAreaId, ct, farmingAreaIds))?.ToArray() ?? [];
    }

    private async Task<IReadOnlyList<CameraRail>> VisibleRailsAsync(
        CancellationToken ct, Guid? farmingAreaId = null, Guid[]? farmingAreaIds = null)
    {
        var areas = await VisibleAreaIdsAsync(farmingAreaId, farmingAreaIds, ct);
        var rails = await _uow.CameraRails.FindAsync(x => areas.Contains(x.FarmingAreaId), ct);
        return rails.OrderBy(x => x.Code).ToList();
    }

    private static bool MayView(UserRole role)
        => role is UserRole.FarmManager or UserRole.FarmAdministrator;

    /// <summary>Khung đang được cho dùng, người gọi là quản trị viên của khu (để xem camera).</summary>
    public async Task EnsureSetupAsync(Guid railId, CancellationToken ct = default)
        => await RequireSetupAsync(railId, ct);

    private async Task<IReadOnlyList<Guid>> ListRailIdsAsync(CancellationToken ct)
        => await _uow.CameraRails.Query().Where(x => x.OperationMode == CameraRail.Hardware)
            .Select(x => x.Id).ReadListAsync(ct);

    private async Task<(RailDecision Decision, bool Dirty)> AdvanceAsync(
        CameraRail rail, RailRig rig, DateTime now, List<string> gaps, CancellationToken ct)
    {
        var schedules = await _uow.RailCaptureSchedules.FindAsync(x => x.CameraRailId == rail.Id, ct);
        var openRun = rig.Current is null ? null : await OpenRunAsync(rail.Id, ct);
        var dirty = ExpireStale(rail, rig, openRun, now, gaps);
        // 2026-11-30 00:55 (+07): lưu cả khi chỉ có yêu cầu chụp hết hạn mà không có việc mới.
        dirty |= rig.ExpireWaiting(now);
        var cluster = OpenCluster(schedules, now);
        // 2026-12-01 19:10 (+07): lượt mở tay sống tới hết giờ của nó, không phụ thuộc bảng giờ.
        if (rig.RoundKey.StartsWith(RailRig.ManualRound) && TryParseKey(rig.RoundKey, out var manualOpen)
            && ToLocal(now) < manualOpen.AddMinutes(rig.RoundMinutes))
            cluster = new ScheduleCluster(manualOpen, manualOpen.AddMinutes(rig.RoundMinutes), rig.RoundKey);
        // Lượt đã bấm "Dừng lịch" thì không mở lại.
        if (cluster != null && rig.RoundKey == RailRig.StoppedRound + cluster.Key)
            cluster = null;
        // 2026-11-29 19:25 (+07): chỉ ghi hụt khi cửa sổ đang theo đã hết giờ thật. Trước đây sửa lịch
        // giữa chừng làm khóa đổi và ghi hụt sớm. Khóa rỗng hoặc đã gap: thì không có gì để đóng.
        var queuedMakeup = false;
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
                // Let the current box finish before deciding which boxes require makeup.
                if (rig.Current?.Kind == "scheduled" && openRun?.Phase is ("limit_wait" or "limit_continue"))
                    return (new RailDecision(false, "BR-78"), dirty);
                // Lịch đang tạm dừng thì không ghi hụt.
                if (!rig.SchedulePaused)
                    queuedMakeup = await WriteMissesAsync(rail, openLocal, gaps, ct);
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
        HashSet<Guid>? visited = null;
        HashSet<Guid>? occupied = null;
        if (!rig.SchedulePaused && rig.Current is null && rig.IsHomed && !rig.InError)
        {
            if (cluster is not null)
                visited = await VisitedAsync(rail, cluster, ct);
            if (rail.FarmingRowId.HasValue && (cluster is not null || rig.Waiting.Any(x => x.Status == "makeup-waiting")))
                occupied = await OccupiedRailBoxesAsync(rig.Slots.Select(slot => slot.BoxId).ToArray(), ct);
        }
        var decision = rig.StartNext(now, cluster != null && !rig.SchedulePaused, visited, occupied);
        // Chỉ dò gốc một lần sau khi hết hộp chụp theo lịch hoặc chụp bù.
        if (!decision.Ok && decision.Code == "BR-90" && !queuedMakeup
            && await FinishedScheduledLastAsync(rail.Id, ct)
            && !await _uow.RailCaptureRequests.AnyAsync(x => x.CameraRailId == rail.Id
                && x.Status == "makeup-waiting", ct))
        {
            var home = rig.StartReturnToOrigin();
            if (home.Ok)
                return (home, true);
        }
        return (decision, dirty || decision.Ok);
    }

    private async Task<bool> FinishedScheduledLastAsync(Guid railId, CancellationToken ct)
    {
        // Keep tracking so an expiry in this tick is visible before SaveChanges.
        var last = await _uow.RailCaptureRuns.Query().Where(x => x.CameraRailId == railId)
            .OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        return last is { Kind: "scheduled" or "makeup", FinishedAt: not null, Phase: "done" or "gap" };
    }

    private bool ExpireStale(
        CameraRail rail, RailRig rig, RailCaptureRun? open, DateTime now, List<string> gaps)
    {
        if (rig.Current == null)
            return false;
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
            FinishRun(open, "gap", true, now, "Không nhận được ảnh sau khi dừng.");
            gaps.Add("Khung ray " + rail.Code + " không nhận được ảnh sau khi dừng.");
            return true;
        }
        if (open != null && rig.Current.Kind == "release" && now > open.StartedAt + ReleaseTtl)
        {
            rig.AbandonCurrent();
            FinishRun(open, "unknown", false, now, "Kiosk không nhận lệnh kịp, đã bỏ lệnh nhả động cơ.");
            return true;
        }
        var lastProgress = open?.Phase is "limit_wait" or "limit_continue"
            ? open.UpdatedAt ?? open.StartedAt : open?.StartedAt;
        if (open == null || now <= lastProgress + MoveAllowance(rail))
            return false;
        rig.DropUnfinishedJob();
        FinishRun(open, "unknown", false, now, "Quá thời gian cho phép mà chưa có kết quả từ trại.");
        return true;
    }

    // 2026-11-30 22:47 (+07): tốc độ rất thấp thì một lượt chạy hết hành trình lâu hơn 5 phút.
    // 100 % là khoảng 200 mm/s ở trục ngang và 40 mm/s ở trục đứng; nhân đôi để dư cho khung hiệu chỉnh khác.
    private static TimeSpan MoveAllowance(CameraRail rail)
    {
        var percent = Math.Clamp(rail.SpeedPercent, 1, 100);
        var travel = Math.Max((double)rail.MaxXmm / (2.0 * percent), (double)rail.MaxZmm / (0.4 * percent));
        return TimeSpan.FromSeconds(Math.Max(300, 2 * travel + 60));
    }

    private void FinishRun(RailCaptureRun? open, string phase, bool gap, DateTime now, string? reason)
    {
        if (open == null)
            return;
        open.FinishedAt = now;
        open.Phase = phase;
        open.Gap = gap;
        open.Reason = reason ?? open.Reason;
        _uow.RailCaptureRuns.Update(open);
    }

    private async Task<bool> WriteMissesAsync(
        CameraRail rail, DateTime openLocal, List<string> gaps, CancellationToken ct)
    {
        var openUtc = ToUtc(openLocal);
        var runs = await _uow.RailCaptureRuns.FindAsync(x => x.CameraRailId == rail.Id
            && x.Kind == "scheduled" && x.BoxId != null && x.StartedAt >= openUtc, ct);
        // An image may arrive after the run closed; do not photograph that box twice.
        var completed = runs.Where(x => Counts(x, openUtc, null, null)
                && x.MediaAssetId != null)
            .Select(x => x.BoxId!.Value).ToHashSet();
        // A stopped camera can still upload its buffered image. Wait for that result instead
        // of treating a network delay as a camera failure.
        var awaitingImage = runs.Where(x => Counts(x, openUtc, null, null)
                && (x.Phase == "stopped" || x.Reason == "Không nhận được ảnh sau khi dừng."))
            .Select(x => x.BoxId!.Value).ToHashSet();
        var seen = runs.Where(x => Counts(x, openUtc, null, x.Phase is "done" or "gap" ? null : rail.LastHomedAt))
            .Select(x => x.BoxId!.Value).ToHashSet();
        var slots = await _uow.RailBoxSlots.FindAsync(x => x.CameraRailId == rail.Id, ct);
        var occupied = rail.FarmingRowId.HasValue
            ? await OccupiedRailBoxesAsync(slots.Select(slot => slot.BoxId).ToArray(), ct) : null;
        var missed = slots.Where(s => s.Enabled && !s.Paused && s.StopStatus == "valid" && !seen.Contains(s.BoxId)
                && occupied?.Contains(s.BoxId) != false)
            .OrderBy(s => s.Tier).ThenBy(s => s.Column).ToList();
        var requests = await _uow.RailCaptureRequests.FindAsync(x => x.CameraRailId == rail.Id
            && x.RequestedAt >= openUtc && x.Status.StartsWith("makeup-"), ct);
        var queued = false;
        foreach (var slot in slots.Where(s => s.Enabled && !s.Paused && s.StopStatus == "valid"
            && occupied?.Contains(s.BoxId) != false && !completed.Contains(s.BoxId) && !awaitingImage.Contains(s.BoxId)))
        {
            if (requests.Any(x => x.BoxId == slot.BoxId && x.RequestedAt >= openUtc
                && x.Status.StartsWith("makeup-"))) continue;
            await _uow.RailCaptureRequests.AddAsync(new RailCaptureRequest
            {
                CameraRailId = rail.Id, BoxId = slot.BoxId, RequestedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.MaxValue, Status = "makeup-waiting"
            }, ct);
            queued = true;
        }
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
                FinishedAt = DateTime.UtcNow,
                Reason = "Hết cửa sổ chụp, hộp chưa được chụp."
            }, ct);
        }
        // The individual box alert is raised only after its makeup attempt also fails.
        return queued;
    }

    private async Task<HashSet<Guid>> OccupiedRailBoxesAsync(Guid[] boxIds, CancellationToken ct)
    {
        if (boxIds.Length == 0) return [];
        var allocated = await _uow.CrabBoxAllocations.Query().AsNoTracking()
            .Where(a => boxIds.Contains(a.BoxId) && a.EndTime == null)
            .Select(a => a.BoxId).Distinct().ToListAsync(ct);
        var current = await _uow.Crabs.Query().AsNoTracking()
            .Where(c => c.BoxId.HasValue && boxIds.Contains(c.BoxId.Value)
                && (c.Status == CrabStatus.Alive || c.Status == CrabStatus.Molting
                    || c.Status == CrabStatus.Quarantined || c.Status == CrabStatus.PendingDeath))
            .Select(c => c.BoxId!.Value).Distinct().ToListAsync(ct);
        return allocated.Concat(current).ToHashSet();
    }

    private async Task<HashSet<Guid>> VisitedAsync(CameraRail rail, ScheduleCluster cluster, CancellationToken ct)
    {
        var openUtc = ToUtc(cluster.OpenLocal);
        var endUtc = ToUtc(cluster.EndLocal);
        var query = _uow.RailCaptureRuns.Query().Where(x => x.CameraRailId == rail.Id
            && x.Kind == "scheduled" && x.BoxId != null && x.StartedAt >= openUtc && x.StartedAt < endUtc);
        if (rail.LastHomedAt is DateTime homed)
            query = query.Where(x => x.StartedAt > homed
                || (rail.FarmingRowId.HasValue && x.Phase == "done" && x.MediaAssetId != null));
        return (await query.Select(x => x.BoxId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
    }

    private static bool Counts(RailCaptureRun run, DateTime openUtc, DateTime? endUtc, DateTime? homed)
        => run.Kind == "scheduled" && run.BoxId != null && run.StartedAt >= openUtc
            && (endUtc == null || run.StartedAt < endUtc)
            && (homed == null || run.StartedAt > homed);

    private static bool TryParseKey(string key, out DateTime openLocal)
    {
        openLocal = default;
        // 2026-12-01 19:10 (+07): khóa của lượt mở tay là "now:yyyyMMddHHmmss".
        if (key.StartsWith(RailRig.ManualRound))
            return DateTime.TryParseExact(key[RailRig.ManualRound.Length..], ManualFormat, CultureInfo,
                System.Globalization.DateTimeStyles.None, out openLocal);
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
        if (!rail.IsEnabled)
            return;
        var rig = await LoadRigAsync(rail, ct);
        var stoppedMakeupBox = rig.Current is { Kind: "makeup", Phase: "stopped" }
            ? rig.Current.BoxId : null;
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
        if (stoppedMakeupBox is Guid failedBox
            && (await _uow.RailCaptureRequests.FindAsync(x => x.CameraRailId == rail.Id
                && x.BoxId == failedBox && x.Status == "makeup-failed", ct)).Any())
            await RaiseMakeupFailedAsync(rail, failedBox, ct);
    }

    private async Task RaiseMakeupFailedAsync(CameraRail rail, Guid boxId, CancellationToken ct)
    {
        if (_alerts is null) return;
        var boxCode = (await _uow.Boxes.GetByIdAsync(boxId, ct))?.Code ?? boxId.ToString("D");
        await _alerts.RaiseOnceAsync("rail_capture_failed", "Box", boxId.ToString("D"),
            $"Khung ray {rail.Code} không chụp được hộp {boxCode} sau phiên chụp bù. Kiểm tra camera, vị trí và nguồn điện.",
            NotificationTypeCodes.RailCaptureFailed, rail.FarmingAreaId,
            new Dictionary<string, string?> { ["box"] = boxCode, ["targetType"] = "box", ["targetId"] = boxId.ToString("D") }, ct);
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

    private async Task<RailStatus> MapStatusAsync(CameraRail rail, int waiting, CancellationToken ct)
    {
        var device = rail.ControllerDeviceId is Guid controllerId ? await _uow.Devices.GetByIdAsync(controllerId, ct) : null;
        var run = rail.CurrentKind is null ? null : await OpenRunAsync(rail.Id, ct);
        var kiosk = (device?.KioskId ?? rail.KioskId) is Guid kioskId
            ? await _uow.FarmKiosks.GetByIdAsync(kioskId, ct) : null;
        var now = DateTime.UtcNow;
        var link = Connection(rail, device, kiosk, now);
        // Older standalone rails still report directly via the job endpoint.
        var online = rail.FarmingRowId == null && device?.KioskId == null && rail.KioskId == null
            ? link.ControllerSeenAt > now.AddSeconds(-OnlineSeconds) : link.Online;
        string? errorReason = rail.InError ? rail.FaultReason : null;
        if (rail.InError)
        {
            errorReason ??= (await _uow.RailCaptureRuns.Query()
                .Where(x => x.CameraRailId == rail.Id && x.Reason != null)
                .OrderByDescending(x => x.FinishedAt ?? x.StartedAt).ThenByDescending(x => x.Id)
                .Select(x => x.Reason).Take(1).ReadListAsync(ct)).FirstOrDefault();
        }
        return new RailStatus(
            rail.Id, rail.Code, rail.IsHomed, rail.InError, rail.SchedulePaused,
            rail.MaxXmm, rail.MaxZmm, rail.CurrentKind, rail.CurrentBoxId, waiting,
            rail.TierCount, rail.ColumnCount, rail.SpeedPercent, rail.SettleMs, rail.UseIrLamp, rail.CurrentGap,
            rail.CaptureRetries,
            rail.FarmingAreaId, rail.FarmingRowId, rail.ControllerDeviceId, rail.KioskId, rail.CameraDeviceId,
            rail.CurrentPhase, run?.Id, rail.PositionXmm, rail.PositionZmm, rail.LastHomedAt, link.ControllerSeenAt,
            online, rail.MotorsReleased, rail.IsEnabled, errorReason, LimitsEnabled: rail.LimitsEnabled, LimitOpen: rail.LimitOpen,
            ControllerCode: link.ControllerCode, Connection: link,
            CalibrationStatus: rail.CalibrationStatus, ControlDisabled: rail.FarmingRowId != null && HardwareControlGuard.IsRailDisabled(_configuration,
                rail.OperationMode == CameraRail.Hardware && rail.ControllerDeviceId.HasValue));
    }

    // 2026-11-29 20:15 (+07): BR-91 ghi giá trị cũ và mới của giới hạn, kích thước giá, ô và điểm dừng.
    private static string Describe(CameraRail rail, RailRig rig)
        => FormattableString.Invariant(
            $"home={(rig.IsHomed ? 1 : 0)};pause={(rig.SchedulePaused ? 1 : 0)};gap={(rig.GapOpen ? 1 : 0)};job={rig.Current?.Kind ?? "-"};max={rig.MaxX:0.##}x{rig.MaxZ:0.##};layout={rail.TierCount}x{rail.ColumnCount}");

    private static Dictionary<Guid, string> SlotMarks(RailRig rig)
        => rig.Slots.GroupBy(x => x.BoxId).ToDictionary(x => x.Key, x => SlotMark(x.First()));

    private static string SlotMark(RailSlot slot)
        => FormattableString.Invariant(
            $"cell={slot.Tier},{slot.Column};stop={slot.StopX:0.##},{slot.StopZ:0.##};{slot.StopStatus};on={(slot.Enabled ? 1 : 0)};paused={(slot.Paused ? 1 : 0)};reason={slot.PauseReason}");

    private static string SlotChanges(Dictionary<Guid, string> before, Dictionary<Guid, string> after)
    {
        var changes = before.Keys.Union(after.Keys)
            .Where(id => before.GetValueOrDefault(id) != after.GetValueOrDefault(id))
            .Select(id => $"box {id}: {before.GetValueOrDefault(id, "-")} => {after.GetValueOrDefault(id, "-")}")
            .ToList();
        return changes.Count == 0 ? string.Empty : " | " + string.Join(" | ", changes);
    }

    private static void ApplyTravel(CameraRail rail, decimal? maxX, decimal? maxZ)
    {
        if (maxX is null && maxZ is null)
            return;
        if (maxX is not decimal x || maxZ is not decimal z
            || x <= RailRig.SoftMarginMm * 2 || z <= RailRig.SoftMarginMm * 2)
            throw AppException.BadRequest("BR-75");
        rail.MaxXmm = x;
        rail.MaxZmm = z;
    }

    private static string? Clip(string? value, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        return text.Length <= max ? text : text[..max];
    }

    private static RailRole Map(UserRole role) => role switch
    {
        UserRole.SystemAdministrator => RailRole.SystemAdmin,
        UserRole.FarmAdministrator => RailRole.FarmAdmin,
        UserRole.FarmManager => RailRole.FarmManager,
        _ => RailRole.Staff
    };
}
