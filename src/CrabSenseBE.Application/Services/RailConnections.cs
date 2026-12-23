using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed record RailKioskOption(Guid Id, string Code, string? Name, string Status);
public sealed record RailKioskLink(Guid ControllerDeviceId, Guid KioskId, Guid? ExpectedKioskId, string? BoardMac = null);
public sealed record RailConnection(
    Guid RailId, Guid? ControllerDeviceId, string? ControllerCode, string ControllerStatus, DateTime? ControllerSeenAt,
    Guid? KioskId, Guid? ControllerKioskId, string? KioskCode, string KioskStatus, DateTime? KioskSeenAt,
    string State, bool Online, bool CanLink, bool NeedsMac, bool CanApprove);

public sealed partial class RailDesk
{
    private static bool Activated(FarmKiosk k) => k.Status is "Online" or "Offline";
    private static bool CanAttach(Device d) =>
        (IsRailController(d) || (d.EdgeState == "Unprovisioned" && d.Status != DeviceStatus.Maintenance
            && IsRailHardware(d)))
        && (d.KioskId.HasValue || (d.CredentialHash is null && d.PendingSecret is null));

    // This projection is shared by the overview and the selected rail. Never
    // expose a controller or Kiosk belonging to a different farming area.
    internal static RailConnection Connection(CameraRail rail, Device? device, FarmKiosk? kiosk, DateTime now)
    {
        if (device?.FarmingAreaId != rail.FarmingAreaId || device.Id != rail.ControllerDeviceId || !IsRailHardware(device))
            device = null;
        if (kiosk?.FarmingAreaId != rail.FarmingAreaId || kiosk.Id != (device?.KioskId ?? rail.KioskId))
            kiosk = null;
        var linked = kiosk != null && rail.KioskId == kiosk.Id && device?.KioskId == kiosk.Id;
        var needsMac = device != null && string.IsNullOrWhiteSpace(device.MacAddress);
        var boardState = device == null ? "Missing"
            : device.Status == DeviceStatus.Maintenance ? "Maintenance"
            : device.EdgeState is "Pending" or "Rejected" or "Revoked" ? device.EdgeState
            : needsMac && device.KioskId.HasValue ? "NoBoard"
            : device.EdgeState == "Unprovisioned" ? "Unprovisioned"
            : device.LastSeenAt == null && linked ? "Waiting"
            : KioskProvisioningService.LinkStatus(device, now);
        var kioskState = kiosk == null ? "Missing" : KioskProvisioningService.KioskLinkStatus(kiosk, now);
        var state = device == null ? "NoController"
            : boardState is "Rejected" or "Revoked" or "Maintenance" ? boardState
            : device.KioskId == null ? "Unlinked"
            : !linked ? "Mismatch"
            : kioskState is "Created" or "Provisioning" or "Revoked" ? "KioskUnavailable"
            : needsMac ? "NoBoard"
            : boardState is "Unprovisioned" or "Pending" ? boardState
            : kioskState == "Offline" ? "KioskOffline"
            : device.LastSeenAt == null ? "Waiting"
            : boardState == "Offline" ? "Offline"
            : kioskState == "Warning" && (device.EdgeState is "Approved" or "Online") ? "KioskDelayed"
            : boardState == "Warning" ? "Delayed"
            : boardState == "Online" && (device.EdgeState is "Approved" or "Online") ? "Online" : "Offline";
        var idle = rail.IsEnabled && rail.CurrentKind == null;
        var canLink = idle && device != null && CanAttach(device)
            && (device.KioskId == null || (kiosk != null && Activated(kiosk)))
            && (!linked || (needsMac && device.CredentialHash == null && device.PendingSecret == null));
        return new(rail.Id, device?.Id, device?.DeviceCode, boardState, device?.LastSeenAt,
            rail.KioskId, device?.KioskId, kiosk?.Code, kioskState, kiosk?.LastSeenAt,
            state, state is "Online" or "Delayed" or "KioskDelayed", canLink, needsMac, idle && state == "Pending");
    }

    public async Task<IReadOnlyList<RailConnection>> ConnectionsAsync(CancellationToken ct = default)
    {
        if ((await RequireAsync(ct)).Role != UserRole.FarmAdministrator) throw AppException.Forbidden("BR-73");
        var rails = (await VisibleRailsAsync(ct)).Where(r => r.OperationMode == CameraRail.Hardware).ToList();
        if (rails.Count == 0) return [];
        var ids = rails.Where(r => r.ControllerDeviceId.HasValue).Select(r => r.ControllerDeviceId!.Value).ToArray();
        var devices = (await _uow.Devices.FindAsync(d => ids.Contains(d.Id), ct)).ToDictionary(d => d.Id);
        var kioskIds = rails.Select(r => r.KioskId).Concat(devices.Values.Select(d => d.KioskId))
            .OfType<Guid>().Distinct().ToArray();
        var kiosks = (await _uow.FarmKiosks.FindAsync(k => kioskIds.Contains(k.Id), ct)).ToDictionary(k => k.Id);
        var now = DateTime.UtcNow;
        return rails.Select(r =>
        {
            var device = devices.GetValueOrDefault(r.ControllerDeviceId ?? Guid.Empty);
            var kiosk = kiosks.GetValueOrDefault(device?.KioskId ?? r.KioskId ?? Guid.Empty);
            return Connection(r, device, kiosk, now);
        }).ToArray();
    }

    private async Task<(AppUser Actor, CameraRail Rail, Device Device)> LinkTargetAsync(Guid id, CancellationToken ct)
    {
        var (actor, rail) = await RequireSetupAsync(id, ct);
        if (actor.Role != UserRole.FarmAdministrator) throw AppException.Forbidden("BR-73");
        if (rail.CurrentKind != null)
            throw AppException.Conflict("Đợi ray hoàn tất tác vụ trước khi kết nối Kiosk.");
        var device = rail.ControllerDeviceId is Guid boardId ? await _uow.Devices.GetByIdAsync(boardId, ct) : null;
        if (device == null || device.FarmingAreaId != rail.FarmingAreaId || !CanAttach(device))
            throw AppException.Conflict("Kiểm tra controller, trạng thái duyệt và khu của ray trước khi kết nối.");
        return (actor, rail, device);
    }

    public async Task<IReadOnlyList<RailKioskOption>> KioskOptionsAsync(Guid id, CancellationToken ct = default)
    {
        var (_, rail, device) = await LinkTargetAsync(id, ct);
        var kiosks = await _uow.FarmKiosks.FindAsync(k => k.FarmingAreaId == rail.FarmingAreaId, ct);
        var now = DateTime.UtcNow;
        return kiosks.Where(k => Activated(k) && (device.KioskId == null || device.KioskId == k.Id))
            .OrderBy(k => k.Code).Select(k => new RailKioskOption(k.Id, k.Code, k.Name,
                KioskProvisioningService.KioskLinkStatus(k, now))).ToList();
    }

    public async Task ConnectKioskAsync(Guid id, RailKioskLink link, CancellationToken ct = default)
    {
        try
        {
            await _uow.ExecuteSerializableAsync(async token =>
            {
                var (actor, rail, device) = await LinkTargetAsync(id, token);
                if (device.Id != link.ControllerDeviceId || rail.KioskId != link.ExpectedKioskId)
                    throw AppException.Conflict("Liên kết của ray vừa thay đổi. Hãy tải lại danh sách.");
                if (device.KioskId.HasValue && device.KioskId != link.KioskId)
                    throw AppException.Conflict("Controller đã thuộc Kiosk khác. Hãy kiểm tra liên kết hiện tại.");
                var kiosk = await _uow.FarmKiosks.GetByIdAsync(link.KioskId, token);
                if (kiosk == null || kiosk.FarmingAreaId != rail.FarmingAreaId || !Activated(kiosk)
                    || (await _uow.FarmingAreas.GetByIdAsync(rail.FarmingAreaId, token))?.IsActive != true)
                    throw AppException.Conflict("Hãy chọn Kiosk đã kích hoạt trong cùng khu đang hoạt động.");
                var now = DateTime.UtcNow;
                if (await _uow.EdgeCommands.AnyAsync(c => c.DeviceCode == device.DeviceCode && c.ExpiresAt > now
                    && (c.Status == "pending" || c.Status == "delivered"), token))
                    throw AppException.Conflict("Controller còn lệnh chưa hoàn tất. Vui lòng thử lại sau.");

                var addMac = !string.IsNullOrWhiteSpace(link.BoardMac);
                if (addMac)
                {
                    if (!string.IsNullOrWhiteSpace(device.MacAddress) || device.CredentialHash != null || device.PendingSecret != null)
                        throw AppException.Conflict("Controller đã có mạch hoặc thông tin xác thực. Không thể thay mạch tại đây.");
                    var key = KioskProvisioningService.RailCamMacKey(link.BoardMac);
                    if (key is not { Length: 12 } || !key.All(Uri.IsHexDigit) || key is "000000000000" or "ffffffffffff")
                        throw AppException.BadRequest("MAC của mạch phải gồm 12 ký tự hex hợp lệ.");
                    if (await _uow.Devices.AnyAsync(d => d.Id != device.Id && d.MacAddress != null &&
                        d.MacAddress.Trim().ToLower().Replace(":", "").Replace("-", "") == key, token))
                        throw AppException.Conflict("MAC đã được gán cho một thiết bị khác.");
                    device.MacAddress = string.Join(":", Enumerable.Range(0, 6).Select(i => key.Substring(i * 2, 2))).ToUpperInvariant();
                }
                else if (device.KioskId == kiosk.Id && rail.KioskId == kiosk.Id) return id;

                if (device.KioskId == null || addMac)
                {
                    // A new physical board must register with this Kiosk and be approved.
                    if (addMac || string.IsNullOrWhiteSpace(device.MacAddress) || device.EdgeState == "Offline")
                        device.EdgeState = "Unprovisioned";
                    device.Status = DeviceStatus.Offline;
                    device.LastSeenAt = null;
                    device.IpAddress = null;
                }
                device.KioskId = kiosk.Id;
                rail.KioskId = kiosk.Id;
                await AuditAsync(actor.Id, rail.Id, "ConnectRailKiosk", Links(rail), token);
                await _uow.SaveChangesAsync(token);
                return id;
            }, ct);
        }
        catch (Exception ex) when (ex.GetBaseException() is System.Data.Common.DbException { SqlState: "23505" or "40001" })
        {
            throw AppException.Conflict("Liên kết vừa thay đổi. Hãy tải lại danh sách.");
        }
    }
}
