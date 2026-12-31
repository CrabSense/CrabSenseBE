using System.Net;
using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public sealed class KioskProvisioningService : IKioskProvisioningService
{
    private const int CodeTtlMinutes = 10;
    private static readonly char[] Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray();

    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;

    public KioskProvisioningService(
        IUnitOfWork uow,
        ICurrentUserService currentUser)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    public async Task<ApiResponse<KioskCreatedDto>> CreateAsync(CreateKioskRequest request, CancellationToken ct = default)
    {
        var area = await _uow.FarmingAreas.GetByIdAsync(request.FarmingAreaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        await _areas.EnsureReadAsync(area.Id, ct);

        var kiosk = new FarmKiosk
        {
            Code = await NextCodeAsync(ct),
            FarmingAreaId = area.Id,
            Name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim(),
            Status = "Created"
        };
        await _uow.FarmKiosks.AddAsync(kiosk, ct);
        var issued = Issue(kiosk.Id);
        await _uow.KioskProvisioningCodes.AddAsync(issued, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<KioskCreatedDto>.Ok(MapCreated(kiosk, area.Code, issued), "Provisioning code issued.");
    }

    public async Task<ApiResponse<IReadOnlyList<KioskListItemDto>>> ListAsync(Guid farmingAreaId, CancellationToken ct = default)
    {
        await _areas.EnsureReadAsync(farmingAreaId, ct);
        var kiosks = (await _uow.FarmKiosks.FindAsync(k => k.FarmingAreaId == farmingAreaId, ct))
            .OrderBy(k => k.Code)
            .ToList();
        var codes = await _uow.KioskProvisioningCodes.GetAllAsync(ct);
        var now = DateTime.UtcNow;
        var items = kiosks.Select(kiosk =>
        {
            var active = codes
                .Where(c => c.KioskId == kiosk.Id && c.UsedAt == null && c.RevokedAt == null && c.ExpiresAt > now)
                .OrderByDescending(c => c.ExpiresAt)
                .FirstOrDefault();
            return MapItem(kiosk, active);
        }).ToList();
        return ApiResponse<IReadOnlyList<KioskListItemDto>>.Ok(items);
    }

    public Task<ApiResponse<KioskCreatedDto>> IssueCodeAsync(Guid kioskId, CancellationToken ct = default)
        => IssueCodeAsync(kioskId, reactivate: false, ct);

    public Task<ApiResponse<KioskCreatedDto>> ReactivateAsync(Guid kioskId, CancellationToken ct = default)
        => IssueCodeAsync(kioskId, reactivate: true, ct);

    public async Task<ApiResponse<KioskListItemDto>> RenameAsync(Guid kioskId, RenameKioskRequest request, CancellationToken ct = default)
    {
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(kioskId, ct)
            ?? throw AppException.NotFound("Kiosk");
        await _areas.EnsureReadAsync(kiosk.FarmingAreaId, ct);
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100)
            throw AppException.BadRequest("Tên Kiosk phải có từ 1 đến 100 ký tự.");
        kiosk.Name = name;
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<KioskListItemDto>.Ok(MapItem(kiosk, null));
    }

    private async Task<ApiResponse<KioskCreatedDto>> IssueCodeAsync(Guid kioskId, bool reactivate, CancellationToken ct)
    {
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(kioskId, ct)
            ?? throw AppException.NotFound("Kiosk");
        await _areas.EnsureReadAsync(kiosk.FarmingAreaId, ct);
        if (kiosk.Status == "Revoked" && !reactivate)
            throw AppException.Conflict("Kiosk is revoked.");
        if (reactivate && kiosk.Status != "Revoked")
            throw AppException.Conflict("Chỉ khôi phục Kiosk đã thu hồi.");

        var area = await _uow.FarmingAreas.GetByIdAsync(kiosk.FarmingAreaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        await RevokeOpenCodesAsync(kiosk.Id, ct);
        var issued = Issue(kiosk.Id);
        await _uow.KioskProvisioningCodes.AddAsync(issued, ct);
        if (kiosk.Status is "Created" or "Offline" or "Revoked")
            kiosk.Status = "Provisioning";
        if (reactivate)
        {
            kiosk.LanIp = null;
            kiosk.LastSeenAt = null;
        }
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<KioskCreatedDto>.Ok(MapCreated(kiosk, area.Code, issued), "Provisioning code issued.");
    }

    public async Task<ApiResponse<RedeemKioskDto>> RedeemAsync(RedeemKioskRequest request, CancellationToken ct = default)
    {
        var code = request.Code?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code))
            throw AppException.BadRequest("Provisioning code is required.");

        var now = DateTime.UtcNow;
        var match = (await _uow.KioskProvisioningCodes.FindAsync(c => c.Code == code, ct))
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefault()
            ?? throw AppException.NotFoundMessage("Provisioning code not found.");
        if (match.UsedAt != null || match.RevokedAt != null || match.ExpiresAt <= now)
            throw AppException.Conflict("Provisioning code is used, revoked, or expired.");

        var kiosk = await _uow.FarmKiosks.GetByIdAsync(match.KioskId, ct)
            ?? throw AppException.NotFound("Kiosk");
        if (kiosk.Status == "Revoked")
            throw AppException.Conflict("Kiosk is revoked.");
        var area = await _uow.FarmingAreas.GetByIdAsync(kiosk.FarmingAreaId, ct)
            ?? throw AppException.NotFound("FarmingArea");

        match.UsedAt = now;
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        foreach (var old in await _uow.KioskCredentials.FindAsync(
                     c => c.KioskId == kiosk.Id && c.RevokedAt == null, ct))
            old.RevokedAt = now;
        await _uow.KioskCredentials.AddAsync(new KioskCredential
        {
            KioskId = kiosk.Id,
            SecretHash = Hash(secret)
        }, ct);

        kiosk.Status = "Online";
        kiosk.LastSeenAt = now;
        if (!string.IsNullOrWhiteSpace(request.LanIp))
            kiosk.LanIp = request.LanIp.Trim();
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<RedeemKioskDto>.Ok(
            new RedeemKioskDto(kiosk.Id, kiosk.Code, area.Code, secret),
            "Provisioning accepted.");
    }

    public async Task<ApiResponse<KioskSessionDto>> TouchAsync(string secret, string? lanIp, CancellationToken ct = default,
        KioskWaterBenchPeers? waterBench = null, IReadOnlyList<KioskRailPeer>? railPeers = null)
    {
        var (kiosk, area) = await GetActiveSessionEntitiesAsync(secret, ct);

        kiosk.Status = "Online";
        var now = DateTime.UtcNow;
        kiosk.LastSeenAt = now;
        if (!string.IsNullOrWhiteSpace(lanIp))
            kiosk.LanIp = lanIp.Trim();
        if (waterBench is not null)
        {
            if (!IsWaterBenchHardwareId(waterBench.MasterHardwareId) ||
                !IsWaterBenchHardwareId(waterBench.SlaveHardwareId) ||
                waterBench.MasterHardwareId == waterBench.SlaveHardwareId ||
                waterBench.MasterOnline.HasValue != waterBench.SlaveOnline.HasValue)
                throw AppException.BadRequest("Invalid WaterBench peer identities.");

            var masterCode = "waterbench-master-" + waterBench.MasterHardwareId;
            var slaveCode = "waterbench-slave-" + waterBench.SlaveHardwareId;
            var peers = (await _uow.Devices.FindAsync(d =>
                d.KioskId == kiosk.Id && d.FarmingAreaId == kiosk.FarmingAreaId &&
                d.FirmwareVersion == "waterbench-wifi-onboarding" &&
                d.Status != DeviceStatus.Maintenance &&
                (d.EdgeState == "Approved" || d.EdgeState == "Online") &&
                (d.DeviceCode == masterCode || d.DeviceCode == slaveCode), ct)).ToArray();
            // Legacy reports still require both eligible peers. Explicit flags never refresh
            // the other board's heartbeat and cannot bypass kiosk/area/approval scope.
            if (waterBench.MasterOnline.HasValue || peers.Length == 2)
            {
                foreach (var peer in peers)
                {
                    var isMaster = peer.DeviceCode == masterCode;
                    var online = isMaster ? waterBench.MasterOnline : waterBench.SlaveOnline;
                    if (online != false)
                    {
                        peer.LastSeenAt = now;
                        peer.Status = DeviceStatus.Online;
                        // Legacy paired heartbeats can refresh liveness, but only an explicit
                        // online report may replace the last known address for this peer.
                        var ip = isMaster ? waterBench.MasterIpAddress : waterBench.SlaveIpAddress;
                        if (online == true && ip != peer.IpAddress && IsWaterBenchLanIp(ip))
                            peer.IpAddress = ip;
                    }
                    else
                    {
                        // One authenticated loss per last successful heartbeat, even on repeated reports.
                        if (peer.LastSeenAt is DateTime seen)
                        {
                            var key = $"wb-loss:{seen.Ticks}";
                            if (!await _uow.ControllerEvents.AnyAsync(e => e.DeviceId == peer.Id && e.EventKey == key, ct))
                                await _uow.ControllerEvents.AddAsync(new ControllerEvent
                                {
                                    DeviceId = peer.Id, EventKey = key, Kind = DeviceConnectionPolicy.PeerLoss,
                                    InventoryRevision = peer.CapabilityVersion, CreatedAt = now,
                                    Summary = "Kiosk reported WaterBench peer disconnected"
                                }, ct);
                        }
                        peer.Status = DeviceStatus.Offline;
                    }
                }
            }
        }
        if (railPeers is { Count: > 0 })
            await RefreshRailCamHeartbeatAsync(kiosk, railPeers, now, ct);

        await _uow.SaveChangesAsync(ct);
        return ApiResponse<KioskSessionDto>.Ok(
            new KioskSessionDto(kiosk.Id, kiosk.Code, area.Code, kiosk.Status));
    }

    private async Task RefreshRailCamHeartbeatAsync(FarmKiosk kiosk, IReadOnlyList<KioskRailPeer> reports,
        DateTime now, CancellationToken ct)
    {
        var earliest = now.AddSeconds(-30);
        var latest = now.AddSeconds(5);
        var recent = new Dictionary<(string Code, string Mac), DateTime>();
        foreach (var report in reports.Take(64))
        {
            // The Kiosk resolves the factory code to a registered rail profile.
            // Named profiles still require the approved board, MAC, area and Kiosk.
            if (report is null || report.DeviceCode is not { Length: > 0 and <= 100 } code || code is "." or ".." ||
                !System.Text.RegularExpressions.Regex.IsMatch(code, @"\A[A-Za-z0-9_.:-]+\z"))
                continue;

            var seen = report.ReceivedAt.UtcDateTime;
            var mac = RailCamMacKey(report.Mac);
            if (seen < earliest || seen > latest || mac is not { Length: 12 } || !mac.All(Uri.IsHexDigit))
                continue;

            var key = (code.ToLowerInvariant(), mac);
            if (!recent.TryGetValue(key, out var previous) || seen > previous)
                recent[key] = seen;
        }
        if (recent.Count == 0)
            return;

        var codes = recent.Keys.Select(key => key.Code).Distinct().ToArray();
        var devices = await _uow.Devices.FindAsync(device =>
            device.KioskId == kiosk.Id && device.FarmingAreaId == kiosk.FarmingAreaId &&
            device.Status != DeviceStatus.Maintenance &&
            (device.EdgeState == "Approved" || device.EdgeState == "Online") &&
            codes.Contains(device.DeviceCode.ToLower()), ct);

        foreach (var device in devices)
        {
            if (!RailDesk.IsRailHardware(device)) continue;
            var mac = RailCamMacKey(device.MacAddress);
            if (mac is null || !recent.TryGetValue((device.DeviceCode.ToLowerInvariant(), mac), out var seen))
                continue;

            seen = seen > now ? now : seen;
            if (device.LastSeenAt is DateTime last && seen <= last)
                continue;

            device.LastSeenAt = seen;
            device.Status = DeviceStatus.Online;
        }
    }

    internal static string? RailCamMacKey(string? mac) =>
        mac?.Trim().Replace(":", "").Replace("-", "").ToLowerInvariant();

    private static bool IsWaterBenchHardwareId(string? value) =>
        value is { Length: 12 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsWaterBenchLanIp(string? value)
    {
        // Match the Kiosk controller registry's canonical private IPv4 addresses.
        if (value is not { Length: >= 7 and <= 15 } || !IPAddress.TryParse(value, out var address)
            || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
            || address.ToString() != value) return false;
        return address.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..];
    }

    public async Task<ApiResponse<KioskSessionDto>> GetSessionAsync(
        string secret,
        CancellationToken ct = default)
    {
        var (kiosk, area) = await GetActiveSessionEntitiesAsync(secret, ct);
        return ApiResponse<KioskSessionDto>.Ok(
            new KioskSessionDto(kiosk.Id, kiosk.Code, area.Code, kiosk.Status));
    }

    private async Task<(FarmKiosk Kiosk, FarmingArea Area)> GetActiveSessionEntitiesAsync(
        string secret,
        CancellationToken ct)
    {
        var credential = await FindCredentialAsync(secret, ct);
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(credential.KioskId, ct)
            ?? throw AppException.NotFound("Kiosk");
        if (kiosk.Status == "Revoked")
            throw AppException.Forbidden("Kiosk is revoked.");
        var area = await _uow.FarmingAreas.GetByIdAsync(kiosk.FarmingAreaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        return (kiosk, area);
    }

    public async Task<ApiResponse<KioskListItemDto>> RevokeAsync(Guid kioskId, CancellationToken ct = default)
    {
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(kioskId, ct)
            ?? throw AppException.NotFound("Kiosk");
        await _areas.EnsureReadAsync(kiosk.FarmingAreaId, ct);
        var now = DateTime.UtcNow;
        kiosk.Status = "Revoked";
        await RevokeOpenCodesAsync(kiosk.Id, ct);
        foreach (var credential in await _uow.KioskCredentials.FindAsync(
                     c => c.KioskId == kiosk.Id && c.RevokedAt == null, ct))
            credential.RevokedAt = now;
        // Revoking a gateway must also revoke credentials already issued to its controllers.
        // This is authorization only, not a physical emergency stop.
        foreach (var device in await _uow.Devices.FindAsync(d => d.KioskId == kiosk.Id, ct))
        {
            device.EdgeState = "Revoked";
            device.CredentialHash = null;
            device.PendingSecret = null;
            device.Status = DeviceStatus.Offline;
        }
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<KioskListItemDto>.Ok(MapItem(kiosk, null), "Kiosk revoked.");
    }

    public async Task<ApiResponse<KioskResetDto>> DeleteAsync(Guid kioskId, CancellationToken ct = default)
    {
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(kioskId, ct)
            ?? throw AppException.NotFound("Kiosk");
        await _areas.EnsureReadAsync(kiosk.FarmingAreaId, ct);
        return await RemoveKiosksAsync(new[] { kioskId }, ct);
    }

    public async Task<ApiResponse<KioskResetDto>> ResetAreaAsync(Guid farmingAreaId, CancellationToken ct = default)
    {
        _ = await _uow.FarmingAreas.GetByIdAsync(farmingAreaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        await _areas.EnsureReadAsync(farmingAreaId, ct);
        var ids = (await _uow.FarmKiosks.FindAsync(k => k.FarmingAreaId == farmingAreaId, ct))
            .Select(k => k.Id);
        return await RemoveKiosksAsync(ids, ct);
    }

    private async Task<ApiResponse<KioskResetDto>> RemoveKiosksAsync(
        IEnumerable<Guid> kioskIds,
        CancellationToken ct)
    {
        var ids = kioskIds.ToHashSet();
        if (ids.Count == 0)
            return ApiResponse<KioskResetDto>.Ok(new KioskResetDto(0, 0), "No kiosk to delete.");

        var rails = await _uow.CameraRails.FindAsync(rail => rail.KioskId.HasValue && ids.Contains(rail.KioskId.Value), ct);
        if (rails.Any())
            throw AppException.Conflict("Đổi hoặc gỡ Kiosk ở mục Khung ray camera trước khi xóa. Khung đang gắn: "
                + string.Join(", ", rails.Select(rail => rail.Code)) + ".");

        var devices = (await _uow.Devices.GetAllAsync(ct))
            .Where(d => d.KioskId is Guid id && ids.Contains(id))
            .ToList();
        foreach (var device in devices)
        {
            device.KioskId = null;
            device.EdgeState = "Unprovisioned";
            device.CredentialHash = null;
            device.PendingSecret = null;
            device.Status = DeviceStatus.Offline;
        }

        foreach (var code in (await _uow.KioskProvisioningCodes.GetAllAsync(ct)).Where(c => ids.Contains(c.KioskId)))
            _uow.KioskProvisioningCodes.Remove(code);
        foreach (var credential in (await _uow.KioskCredentials.GetAllAsync(ct)).Where(c => ids.Contains(c.KioskId)))
            _uow.KioskCredentials.Remove(credential);
        var removed = 0;
        foreach (var id in ids)
        {
            var kiosk = await _uow.FarmKiosks.GetByIdAsync(id, ct);
            if (kiosk is null)
                continue;
            _uow.FarmKiosks.Remove(kiosk);
            removed++;
        }
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<KioskResetDto>.Ok(
            new KioskResetDto(removed, devices.Count),
            "Kiosk deleted.");
    }

    public async Task<ApiResponse<RegisterControllerDto>> RegisterControllerAsync(
        string secret,
        RegisterControllerRequest request,
        CancellationToken ct = default)
    {
        var credential = await FindCredentialAsync(secret, ct);
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(credential.KioskId, ct)
            ?? throw AppException.NotFound("Kiosk");
        if (kiosk.Status == "Revoked")
            throw AppException.Forbidden("Kiosk is revoked.");

        var code = request.DeviceCode?.Trim();
        if (string.IsNullOrWhiteSpace(code))
            throw AppException.BadRequest("DeviceCode is required.");

        if (code.Length > 100 || code is "." or ".." || !System.Text.RegularExpressions.Regex.IsMatch(code, @"\A[A-Za-z0-9_.:-]+\z"))
            throw AppException.BadRequest("Controller code is invalid.");
        var now = DateTime.UtcNow;
        Device? device;
        if (request.ResolveRailProfile)
        {
            var macKey = RailCamMacKey(request.Mac);
            if (macKey is not { Length: 12 } || !macKey.All(Uri.IsHexDigit) ||
                !code.Equals("RailCam-" + macKey[^4..], StringComparison.OrdinalIgnoreCase))
                throw AppException.BadRequest("Mã gốc RailCam không khớp MAC.");
            var matches = (await _uow.Devices.FindAsync(d => d.MacAddress != null &&
                d.MacAddress.Trim().ToLower().Replace(":", "").Replace("-", "") == macKey, ct)).ToArray();
            if (matches.Length > 1)
                throw AppException.Conflict("MAC này thuộc nhiều hồ sơ.");
            device = matches.SingleOrDefault();
            if (device is null)
                return ApiResponse<RegisterControllerDto>.Ok(new RegisterControllerDto(Guid.Empty, code, "Unprovisioned", null));
            if ((!IsRailProfileCode(device) && !RailDesk.IsRailHardware(device)) ||
                device.KioskId != kiosk.Id || device.FarmingAreaId != kiosk.FarmingAreaId)
                throw AppException.Conflict("Mạch đã thuộc hồ sơ hoặc Kiosk khác. Chuyển hoặc gán lại mạch trên Web.");
            code = device.DeviceCode;
        }
        else
        {
            var codeKey = code.ToLowerInvariant();
            device = await _uow.Devices.FirstOrDefaultAsync(d => d.DeviceCode.ToLower() == codeKey, ct);
        }
        if (device != null && CameraConfiguration.IsCamera(device))
            throw AppException.Conflict("Mã thiết bị thuộc Camera, không thể đăng ký Controller.");
        if (!string.IsNullOrWhiteSpace(request.Mac))
        {
            var macKey = request.Mac.Trim().ToLowerInvariant().Replace(":", "").Replace("-", "");
            if (macKey.Length != 12 || !macKey.All(Uri.IsHexDigit)) throw AppException.BadRequest("MAC phải gồm 12 ký tự hex.");
            if (device != null && !string.IsNullOrWhiteSpace(device.MacAddress) && device.MacAddress.Trim().ToLowerInvariant().Replace(":", "").Replace("-", "") != macKey)
                throw AppException.Conflict("MAC không khớp hồ sơ Controller hiện tại.");
            var currentId = device?.Id ?? Guid.Empty;
            if (await _uow.Devices.AnyAsync(d => d.Id != currentId && d.MacAddress != null && d.MacAddress.ToLower().Replace(":", "").Replace("-", "") == macKey, ct))
                throw AppException.Conflict("MAC đã thuộc thiết bị khác.");
        }
        CameraConfiguration.ValidateMetadata(request.IpAddress, request.Mac, null);
        if (device is null)
        {
            device = new Device
            {
                DeviceCode = code,
                EdgeState = "Pending",
                KioskId = kiosk.Id,
                FarmingAreaId = kiosk.FarmingAreaId,
                Status = DeviceStatus.Offline
            };
            await _uow.Devices.AddAsync(device, ct);
        }
        else if (device.KioskId is Guid ownerKioskId && ownerKioskId != kiosk.Id)
        {
            throw AppException.Conflict(
                "Controller đang thuộc Kiosk khác. Phải dùng workflow thu hồi/chuyển quyền.");
        }
        else if (device.FarmingAreaId is Guid ownerAreaId && ownerAreaId != kiosk.FarmingAreaId)
        {
            throw AppException.Conflict(
                "Controller đang thuộc khu khác. Không được tự chuyển quyền sở hữu.");
        }
        else if (device.EdgeState is "Rejected" or "Revoked")
        {
            return ApiResponse<RegisterControllerDto>.Ok(new RegisterControllerDto(device.Id, device.DeviceCode, device.EdgeState, null));
        }
        else if (device.EdgeState == "Unprovisioned" || device.KioskId is null)
        {
            if (device.EdgeState == "Unprovisioned" && device.KioskId is null && device.CredentialHash is null
                && !device.DeviceCode.StartsWith("CTRL-", StringComparison.OrdinalIgnoreCase) && !IsRailProfileCode(device))
                device.DeviceCode = code;
            device.KioskId = kiosk.Id;
            device.FarmingAreaId = kiosk.FarmingAreaId;
            device.EdgeState = "Pending";
            device.CredentialHash = null;
            device.PendingSecret = null;
        }
        else
        {
            device.FarmingAreaId ??= kiosk.FarmingAreaId;
        }

        if (!string.IsNullOrWhiteSpace(request.Mac))
            device.MacAddress = request.Mac.Trim();
        if (!string.IsNullOrWhiteSpace(request.IpAddress))
            device.IpAddress = request.IpAddress.Trim();
        if (!string.IsNullOrWhiteSpace(request.Firmware))
            device.FirmwareVersion = request.Firmware.Trim();
        // Registration is not authenticated device telemetry. Only Edge V2 discovery/observations establish connectivity.
        var oneTime = device.EdgeState is ("Approved" or "Online") && device.Status != DeviceStatus.Maintenance ? device.PendingSecret : null;
        if (oneTime != null)
            device.PendingSecret = null;
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<RegisterControllerDto>.Ok(
            new RegisterControllerDto(device.Id, device.DeviceCode, device.Status == DeviceStatus.Maintenance ? "Maintenance" : device.EdgeState, oneTime));
    }

    public async Task<ApiResponse<IReadOnlyList<EdgeControllerDto>>> ListControllersAsync(
        Guid farmingAreaId,
        CancellationToken ct = default)
    {
        await _areas.EnsureReadAsync(farmingAreaId, ct);
        var kiosks = (await _uow.FarmKiosks.FindAsync(k => k.FarmingAreaId == farmingAreaId, ct))
            .ToDictionary(k => k.Id);
        var devices = (await _uow.Devices.GetAllAsync(ct))
            .Where(d => d.KioskId is Guid id ? kiosks.ContainsKey(id) :
                d.FarmingAreaId == farmingAreaId && !CameraConfiguration.IsCamera(d) &&
                (d.EdgeState == "Revoked" || IsUnassignedRailProfile(d)))
            .OrderBy(d => d.DeviceCode)
            .Select(d => MapController(d, d.KioskId is Guid id ? kiosks[id].Code : null))
            .ToList();
        return ApiResponse<IReadOnlyList<EdgeControllerDto>>.Ok(devices);
    }

    public async Task<ApiResponse<EdgeControllerDto>> ApproveControllerAsync(Guid deviceId, CancellationToken ct = default)
    {
        var device = await _uow.Devices.GetByIdAsync(deviceId, ct)
            ?? throw AppException.NotFound("Device");
        await EnsureDeviceAccessAsync(device, ct);
        if (IsRailProfileCode(device) && string.IsNullOrWhiteSpace(device.MacAddress))
            throw AppException.Conflict("Hồ sơ chưa có mạch. Chọn Gán mạch trước khi duyệt.");
        if (device.EdgeState is "Approved" or "Online")
            return ApiResponse<EdgeControllerDto>.Ok(MapController(device, await KioskCodeAsync(device.KioskId, ct)), "Controller already approved.");
        if (device.EdgeState is not ("Pending" or "Rejected" or "Revoked"))
            throw AppException.Conflict("Only pending or explicitly re-approved rejected controllers can be approved.");
        var owner = await _uow.FarmKiosks.GetByIdAsync(device.KioskId!.Value, ct);
        if (owner?.Status == "Revoked") throw AppException.Conflict("Kiosk is revoked.");
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        device.EdgeState = "Approved";
        device.CredentialHash = Hash(secret);
        device.PendingSecret = secret;
        device.Status = DeviceStatus.Offline;
        await _uow.SaveChangesAsync(ct);
        var kioskCode = await KioskCodeAsync(device.KioskId, ct);
        return ApiResponse<EdgeControllerDto>.Ok(MapController(device, kioskCode), "Controller approved.");
    }

    public async Task<ApiResponse<EdgeControllerDto>> RejectControllerAsync(Guid deviceId, CancellationToken ct = default)
    {
        var device = await _uow.Devices.GetByIdAsync(deviceId, ct)
            ?? throw AppException.NotFound("Device");
        await EnsureDeviceAccessAsync(device, ct);
        device.EdgeState = "Rejected";
        device.PendingSecret = null;
        device.CredentialHash = null;
        device.Status = DeviceStatus.Offline;
        await _uow.SaveChangesAsync(ct);
        var kioskCode = await KioskCodeAsync(device.KioskId, ct);
        return ApiResponse<EdgeControllerDto>.Ok(MapController(device, kioskCode), "Controller rejected.");
    }

    public Task<ApiResponse<EdgeControllerDto>> ChangeControllerKioskAsync(
        Guid deviceId, ChangeControllerKioskRequest request, CancellationToken ct = default) =>
        _uow.ExecuteSerializableAsync(token => ChangeControllerKioskCoreAsync(deviceId, request, token), ct);

    private async Task<ApiResponse<EdgeControllerDto>> ChangeControllerKioskCoreAsync(
        Guid deviceId, ChangeControllerKioskRequest request, CancellationToken ct)
    {
        var device = await _uow.Devices.GetByIdAsync(deviceId, ct)
            ?? throw AppException.NotFound("Device");
        if (device.FarmingAreaId is not Guid areaId || CameraConfiguration.IsCamera(device))
            throw AppException.BadRequest("Controller chưa có khu nuôi hợp lệ.");
        await _areas.EnsureReadAsync(areaId, ct);
        if (device.KioskId != request.ExpectedKioskId)
        {
            if (device.KioskId is Guid currentId && currentId == request.KioskId)
            {
                await EnsureDeviceAccessAsync(device, ct);
                return ApiResponse<EdgeControllerDto>.Ok(MapController(device, await KioskCodeAsync(currentId, ct)));
            }
            throw AppException.Conflict("Kiosk của controller đã thay đổi. Tải lại danh sách trước khi tiếp tục.");
        }
        if ((request.KioskId is null || device.KioskId is null) && device.EdgeState is not ("Rejected" or "Revoked")
            && !(request.KioskId is not null && IsUnassignedRailProfile(device)))
            throw AppException.Conflict("Hãy thu hồi controller trước khi gỡ hoặc gắn hồ sơ chưa có Kiosk.");
        if (device.KioskId is not null)
            await EnsureDeviceAccessAsync(device, ct);

        var now = DateTime.UtcNow;
        if (await _uow.EdgeCommands.AnyAsync(command => command.DeviceCode == device.DeviceCode &&
                command.ExpiresAt > now && (command.Status == "pending" || command.Status == "delivered"), ct))
            throw AppException.Conflict("Controller còn lệnh điều khiển chưa kết thúc. Đợi lệnh hoàn tất hoặc hết hạn trước khi đổi Kiosk.");

        FarmKiosk? target = null;
        if (request.KioskId is Guid targetId)
        {
            if (targetId == device.KioskId)
                throw AppException.BadRequest("Chọn một Kiosk khác.");
            target = await _uow.FarmKiosks.GetByIdAsync(targetId, ct)
                ?? throw AppException.NotFound("Kiosk");
            if (target.FarmingAreaId != areaId || target.Status == "Revoked")
                throw AppException.Conflict("Kiosk đích phải thuộc cùng khu nuôi và chưa bị thu hồi.");
        }

        var rails = await _uow.CameraRails.FindAsync(rail => rail.ControllerDeviceId == device.Id, ct);
        if (rails.Any(rail => rail.CurrentKind is not null))
            throw AppException.Conflict("Đợi khung ray hoàn tất tác vụ đang chạy trước khi đổi Kiosk.");
        if (target is null && rails.Any())
            throw AppException.Conflict("Controller còn gắn với khung ray. Vào Khung ray camera, mở Sửa rồi chọn Khóa và gỡ bộ mạch hoặc Gỡ bộ mạch. Sau đó quay lại để gỡ khỏi Kiosk.");
        if (rails.Any(rail => rail.FarmingAreaId != areaId))
            throw AppException.Conflict("Khung ray và controller đang thuộc hai khu khác nhau.");
        if (target is not null)
        {
            foreach (var rail in rails)
                rail.KioskId = target.Id;
        }

        device.KioskId = target?.Id;
        device.EdgeState = target is null ? "Revoked" : "Unprovisioned";
        device.CredentialHash = null;
        device.PendingSecret = null;
        device.Status = DeviceStatus.Offline;
        device.LastSeenAt = null;
        device.IpAddress = null;
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<EdgeControllerDto>.Ok(MapController(device, target?.Code));
    }

    private async Task<string?> KioskCodeAsync(Guid? kioskId, CancellationToken ct)
    {
        if (kioskId is not Guid id)
            return null;
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(id, ct);
        return kiosk?.Code;
    }

    public async Task<RailBindingScope> GetRailBindingScopeAsync(Guid deviceId, CancellationToken ct = default)
    {
        var device = await _uow.Devices.GetByIdAsync(deviceId, ct) ?? throw AppException.NotFound("Controller");
        await EnsureDeviceAccessAsync(device, ct);
        var kiosk = await LoadBindingKioskAsync(device, ct);
        EnsurePreparedRail(device);
        return new RailBindingScope(device.Id, kiosk.Id, device.DeviceCode);
    }

    public async Task<DeviceBindingScope> GetDeviceBindingScopeAsync(Guid deviceId, CancellationToken ct = default)
    {
        var device = await _uow.Devices.GetByIdAsync(deviceId, ct) ?? throw AppException.NotFound("Controller");
        await EnsureDeviceAccessAsync(device, ct);
        var kiosk = await LoadBindingKioskAsync(device, ct);
        EnsureDeviceBindingTarget(device);
        return new DeviceBindingScope(device.Id, kiosk.Id, device.DeviceCode);
    }

    public Task<ApiResponse<EdgeControllerDto>> BindPreparedDeviceAsync(
        DeviceBindingScope scope, string mac, CancellationToken ct = default, Guid? reuseOwnerId = null, string? replaceTargetMac = null) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            var macKey = RailCamMacKey(mac);
            if (macKey is not { Length: 12 } || !macKey.All(Uri.IsHexDigit))
                throw AppException.BadRequest("MAC của mạch phải gồm 12 ký tự hex.");
            var normalizedMac = string.Join(":", Enumerable.Range(0, 6)
                .Select(i => macKey.Substring(i * 2, 2))).ToUpperInvariant();
            var device = await _uow.Devices.GetByIdAsync(scope.DeviceId, token) ?? throw AppException.NotFound("Controller");
            var kiosk = await LoadBindingKioskAsync(device, token);
            if (kiosk.Id != scope.KioskId || !string.Equals(device.DeviceCode, scope.ProfileCode, StringComparison.Ordinal))
                throw AppException.Conflict("Hồ sơ đã đổi Kiosk hoặc mã. Sao chép lệnh mới trên Web.");
            var owners = (await _uow.Devices.FindAsync(item => item.MacAddress != null &&
                item.MacAddress.Trim().ToLower().Replace(":", "").Replace("-", "") == macKey, token)).ToArray();
            if (owners.Length > 1)
                throw AppException.Conflict("MAC này thuộc nhiều hồ sơ. Liên hệ quản trị để kiểm tra.");
            var owner = owners.SingleOrDefault();
            if (owners.Length == 1 && device.EdgeState is ("Pending" or "Approved" or "Online"))
            {
                if (owner?.Id == device.Id)
                    return ApiResponse<EdgeControllerDto>.Ok(MapController(device, kiosk.Code));
            }
            var currentTargetMac = RailCamMacKey(device.MacAddress);
            if (!string.IsNullOrWhiteSpace(replaceTargetMac) && RailCamMacKey(replaceTargetMac) != currentTargetMac)
                throw AppException.Conflict("MAC của hồ sơ đích đã thay đổi. Sao chép lại lệnh trên Web.");
            if (currentTargetMac is not null && currentTargetMac != macKey)
            {
                EnsureDeviceBindingTarget(device);
                if (RailCamMacKey(replaceTargetMac) != currentTargetMac)
                    throw AppException.Conflict($"Hồ sơ {device.DeviceCode} đang giữ MAC {device.MacAddress}. Cần xác nhận thay mạch trước khi chuyển.");
                await EnsureRailIdleAsync(device, owner, token);
            }
            else
                EnsurePreparedDevice(device);
            device.DeviceType = "esp32-ras";
            if (owner is not null && owner.Id != device.Id)
            {
                var reusableController = owner.DeviceType?.StartsWith("esp32-", StringComparison.OrdinalIgnoreCase) == true
                    || (string.Equals(owner.DeviceType, "esp32", StringComparison.OrdinalIgnoreCase) &&
                        owner.DeviceCode.StartsWith("CrabSense-", StringComparison.OrdinalIgnoreCase))
                    || (owner.DeviceType is null && owner.DeviceCode.StartsWith("CrabSense-", StringComparison.OrdinalIgnoreCase));
                if (!reusableController || CameraConfiguration.IsCamera(owner))
                    throw AppException.Conflict($"MAC đang thuộc {owner.DeviceCode} ({owner.DeviceType ?? "chưa khai báo loại"}). Kiểm tra hồ sơ này trước khi dùng mạch.");
                var crossesArea = owner.FarmingAreaId != kiosk.FarmingAreaId;
                if (crossesArea && !scope.AllowCrossAreaReuse)
                    throw AppException.Conflict("Mạch thuộc khu khác. Cần quản trị hệ thống cấp lệnh ghép mới.");
                var label = string.IsNullOrWhiteSpace(owner.Name) ? owner.DeviceCode : $"{owner.Name} ({owner.DeviceCode})";
                if (reuseOwnerId != owner.Id)
                    throw new RailBoardInUseException(owner.Id, true,
                        $"Mạch đang thuộc {label}. Xác nhận vô hiệu hóa hồ sơ cũ và chuyển MAC sang {device.DeviceCode}.");
                await EnsureRailIdleAsync(owner, device, token);
                await TransferDeviceSensorsAsync(owner, device, token);
                owner.CredentialHash = null;
                owner.PendingSecret = null;
                ResetRailConnection(owner, null);
                owner.EdgeState = "Revoked";
            }
            else if (reuseOwnerId is not null)
                throw AppException.Conflict("Hồ sơ giữ mạch đã thay đổi. Kiểm tra lại danh sách Controller.");
            device.CredentialHash = null;
            device.PendingSecret = null;
            ResetRailConnection(device, normalizedMac);
            device.EdgeState = "Unprovisioned";
            await _uow.SaveChangesAsync(token);
            return ApiResponse<EdgeControllerDto>.Ok(MapController(device, kiosk.Code));
        }, ct);

    private async Task TransferDeviceSensorsAsync(Device owner, Device target, CancellationToken ct)
    {
        // A confirmed move of the same physical RAS controller keeps its sensor
        // records and history. RailCam and cross-area moves have different wiring.
        if (owner.FarmingAreaId != target.FarmingAreaId ||
            !string.Equals(target.DeviceType, "esp32-ras", StringComparison.OrdinalIgnoreCase) ||
            !(string.Equals(owner.DeviceType, "esp32", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(owner.DeviceType, "esp32-ras", StringComparison.OrdinalIgnoreCase)))
            return;

        var sensors = await _uow.Sensors.FindAsync(s => s.DeviceId == owner.Id, ct);
        foreach (var sensor in sensors)
        {
            if (sensor.FarmingAreaId is Guid sensorArea && sensorArea != target.FarmingAreaId)
                throw AppException.Conflict($"Sensor {sensor.SensorCode} thuộc khu khác; kiểm tra cấu hình trước khi chuyển mạch.");

            sensor.DeviceId = target.Id;
            sensor.ControllerPortId = null;
            sensor.BusPortId = null;
            sensor.BusAddress = null;
            sensor.BusRegister = null;
            sensor.LastSeenAt = null;
            sensor.ConfigurationVersion++;
            sensor.AppliedConfigurationVersion = null;
            sensor.LastConfigurationAppliedAt = null;
            _uow.Sensors.Update(sensor);
        }
    }

    public async Task<RailBindingScope> GetAutomaticRailBindingScopeAsync(Guid kioskId, CancellationToken ct = default)
    {
        var kiosk = await LoadRegistrationKioskAsync(kioskId, ct);
        await _areas.EnsureReadAsync(kiosk.FarmingAreaId, ct);
        return new RailBindingScope(Guid.Empty, kiosk.Id, "");
    }

    public Task<ApiResponse<EdgeControllerDto>> BindPreparedRailAsync(
        RailBindingScope scope, string mac, CancellationToken ct = default, Guid? reuseOwnerId = null, bool statusOnly = false) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            var macKey = RailCamMacKey(mac);
            if (macKey is not { Length: 12 } || !macKey.All(Uri.IsHexDigit))
                throw AppException.BadRequest("MAC của mạch phải gồm 12 ký tự hex.");
            var normalizedMac = string.Join(":", Enumerable.Range(0, 6)
                .Select(i => macKey.Substring(i * 2, 2))).ToUpperInvariant();
            var owners = (await _uow.Devices.FindAsync(item => item.MacAddress != null &&
                item.MacAddress.Trim().ToLower().Replace(":", "").Replace("-", "") == macKey, token)).ToArray();
            if (owners.Length > 1)
                throw AppException.Conflict("MAC này thuộc nhiều hồ sơ. Liên hệ quản trị để kiểm tra.");
            var owner = owners.SingleOrDefault();
            if (scope.DeviceId == Guid.Empty)
            {
                if (statusOnly && owner is null)
                    throw AppException.Conflict("Mạch chưa có hồ sơ đăng ký.");
                return await BindAutomaticRailAsync(scope.KioskId, owner, normalizedMac, token);
            }

            var device = await _uow.Devices.GetByIdAsync(scope.DeviceId, token) ?? throw AppException.NotFound("Controller");
            var kiosk = await LoadBindingKioskAsync(device, token);
            if (kiosk.Id != scope.KioskId || !string.Equals(device.DeviceCode, scope.ProfileCode, StringComparison.Ordinal))
                throw AppException.Conflict("Hồ sơ đã đổi Kiosk hoặc mã. Sao chép lệnh mới trên Web.");
            if (owner?.Id == device.Id)
                return ApiResponse<EdgeControllerDto>.Ok(MapController(device, kiosk.Code));
            if (statusOnly)
                throw AppException.Conflict("Mạch chưa ghép với hồ sơ đã chọn.");
            EnsurePreparedRail(device);
            if (device.EdgeState == "Unprovisioned" && !string.IsNullOrWhiteSpace(device.MacAddress))
                throw AppException.Conflict("Hồ sơ đã giữ MAC của mạch khác. Thu hồi hồ sơ trước khi đổi mạch.");
            if (owner is not null)
            {
                if (owner.FarmingAreaId is null || !IsRailProfileCode(owner) || CameraConfiguration.IsCamera(owner))
                    throw AppException.Conflict("MAC đã thuộc thiết bị ngoài phạm vi ghép. Chọn mạch khác.");
                var crossesArea = owner.FarmingAreaId != kiosk.FarmingAreaId;
                if (crossesArea && !scope.AllowCrossAreaReuse)
                    throw AppException.Conflict("Mạch thuộc khu nuôi khác. Cần quản trị hệ thống sao chép lệnh ghép mới.");
                var label = string.IsNullOrWhiteSpace(owner.Name) ? owner.DeviceCode : $"{owner.Name} ({owner.DeviceCode})";
                if (owner.EdgeState is not ("Rejected" or "Revoked") || owner.CredentialHash is not null || owner.PendingSecret is not null)
                    throw new RailBoardInUseException(owner.Id, false,
                        $"Mạch đang thuộc {label}. Hãy thu hồi controller đó trên Web trước khi dùng lại mạch.");
                if (reuseOwnerId != owner.Id)
                    throw new RailBoardInUseException(owner.Id, true,
                        crossesArea
                            ? $"Controller {label} đã được thu hồi ở khu khác. Xác nhận chuyển mạch vật lý sang khu của Kiosk {kiosk.Code}."
                            : $"Controller {label} đã được thu hồi. Xác nhận dùng lại mạch cho hồ sơ đang cài.");
                await EnsureRailIdleAsync(owner, device, token);
                owner.EdgeState = "Revoked";
                ResetRailConnection(owner, null);
            }
            else if (reuseOwnerId is not null)
            {
                throw AppException.Conflict("Hồ sơ giữ mạch đã thay đổi. Kiểm tra lại danh sách Controller.");
            }
            else if (device.MacAddress is not null)
            {
                await EnsureRailIdleAsync(device, null, token);
            }

            ResetRailConnection(device, normalizedMac);
            device.EdgeState = "Unprovisioned";
            await _uow.SaveChangesAsync(token);
            return ApiResponse<EdgeControllerDto>.Ok(MapController(device, kiosk.Code));
        }, ct);

    private async Task<FarmKiosk> LoadRegistrationKioskAsync(Guid kioskId, CancellationToken ct)
    {
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(kioskId, ct) ?? throw AppException.NotFound("Kiosk");
        if (kiosk.Status == "Revoked")
            throw AppException.Conflict("Kiosk đã bị thu hồi.");
        return kiosk;
    }

    private async Task<ApiResponse<EdgeControllerDto>> BindAutomaticRailAsync(
        Guid kioskId, Device? owner, string mac, CancellationToken ct)
    {
        var kiosk = await LoadRegistrationKioskAsync(kioskId, ct);
        if (owner is not null)
        {
            if (owner.KioskId != kioskId || owner.FarmingAreaId != kiosk.FarmingAreaId ||
                !IsRailProfileCode(owner) || CameraConfiguration.IsCamera(owner))
                throw AppException.Conflict("MAC đã thuộc thiết bị khác. Dùng hồ sơ hiện có để chuyển Kiosk hoặc chọn mạch khác.");
            return ApiResponse<EdgeControllerDto>.Ok(MapController(owner, kiosk.Code));
        }
        var baseCode = "RailCam-" + mac.Replace(":", "")[^4..];
        var key = baseCode.ToLowerInvariant();
        var used = (await _uow.Devices.FindAsync(item => item.DeviceCode.ToLower() == key ||
            item.DeviceCode.ToLower().StartsWith(key + "-"), ct))
            .Select(item => item.DeviceCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var code = baseCode;
        for (var suffix = 2; used.Contains(code); suffix++)
            code = $"{baseCode}-{suffix}";
        var device = new Device
        {
            DeviceCode = code, DeviceType = "esp32-rail", MacAddress = mac, KioskId = kiosk.Id,
            FarmingAreaId = kiosk.FarmingAreaId, EdgeState = "Unprovisioned", Status = DeviceStatus.Offline
        };
        await _uow.Devices.AddAsync(device, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<EdgeControllerDto>.Ok(MapController(device, kiosk.Code));
    }

    private async Task EnsureRailIdleAsync(Device owner, Device? target, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var oldCode = owner.DeviceCode;
        var targetCode = target?.DeviceCode;
        var targetId = target?.Id;
        if (await _uow.EdgeCommands.AnyAsync(command => (command.DeviceCode == oldCode || command.DeviceCode == targetCode) &&
                command.ExpiresAt > now && (command.Status == "pending" || command.Status == "delivered"), ct) ||
            await _uow.CameraRails.AnyAsync(rail => (rail.ControllerDeviceId == owner.Id ||
                (targetId != null && rail.ControllerDeviceId == targetId)) && rail.CurrentKind != null, ct))
            throw new RailBoardInUseException(owner.Id, false,
                $"Mạch {oldCode} hoặc khung ray còn tác vụ. Chờ tác vụ hoàn tất rồi tiếp tục.");
    }

    private static void ResetRailConnection(Device device, string? mac)
    {
        device.MacAddress = mac;
        device.IpAddress = null;
        device.LastSeenAt = null;
        device.FirmwareVersion = null;
        device.Status = DeviceStatus.Offline;
    }

    private async Task<FarmKiosk> LoadBindingKioskAsync(Device device, CancellationToken ct)
    {
        if (device.KioskId is not Guid kioskId)
            throw AppException.Conflict("Hồ sơ chưa gán Kiosk.");
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(kioskId, ct) ?? throw AppException.NotFound("Kiosk");
        if (kiosk.Status == "Revoked" || kiosk.FarmingAreaId != device.FarmingAreaId)
            throw AppException.Conflict("Kiosk của hồ sơ không còn hợp lệ.");
        return kiosk;
    }

    private static bool IsRailProfileCode(Device device) =>
        device.DeviceCode.StartsWith("RailCam-", StringComparison.OrdinalIgnoreCase)
        || (device.DeviceType == "esp32-rail" && device.DeviceCode.StartsWith("CTRL-", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(device.DeviceCode[5..], "D", out _));

    private static bool IsUnassignedRailProfile(Device device) =>
        device.KioskId is null && device.EdgeState == "Unprovisioned" && IsRailProfileCode(device)
        && string.IsNullOrWhiteSpace(device.MacAddress) && device.CredentialHash is null && device.PendingSecret is null;

    private static void EnsurePreparedRail(Device device)
    {
        if (!IsRailProfileCode(device) || device.EdgeState is not ("Unprovisioned" or "Revoked" or "Rejected")
            || device.CredentialHash is not null || device.PendingSecret is not null)
            throw AppException.Conflict("Chỉ ghép được hồ sơ RailCam còn chờ lắp đặt.");
    }

    private static void EnsureDeviceBindingTarget(Device device)
    {
        if (!(string.Equals(device.DeviceType, "esp32-ras", StringComparison.OrdinalIgnoreCase)
              || string.Equals(device.DeviceType, "esp32", StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(device.DeviceCode) || device.DeviceCode.Length > 64
            || !device.DeviceCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw AppException.Conflict("Hồ sơ không thuộc Device Controller.");
    }

    private static void EnsurePreparedDevice(Device device)
    {
        EnsureDeviceBindingTarget(device);
        if (device.EdgeState is not ("Unprovisioned" or "Revoked" or "Rejected")
            || device.CredentialHash is not null || device.PendingSecret is not null)
            throw AppException.Conflict("Hồ sơ đã hoạt động; cần xác nhận thay mạch trước khi chuyển.");
    }

    private async Task EnsureDeviceAccessAsync(Device device, CancellationToken ct)
    {
        if (device.KioskId is not Guid kioskId)
            throw AppException.Forbidden("Controller chưa gắn kiosk và khu sở hữu.");
        var kiosk = await _uow.FarmKiosks.GetByIdAsync(kioskId, ct)
            ?? throw AppException.NotFound("Kiosk");
        await _areas.EnsureReadAsync(kiosk.FarmingAreaId, ct);
    }

    private static EdgeControllerDto MapController(Device device, string? kioskCode)
    {
        var status = LinkStatus(device);
        return new(device.Id, device.DeviceCode, device.MacAddress, device.IpAddress,
            device.EdgeState, status, device.KioskId, kioskCode, device.LastSeenAt,
            status switch
            {
                "Online" => "heartbeat_fresh",
                "Warning" => "heartbeat_delayed",
                "Offline" when device.LastSeenAt is null => "heartbeat_never_received",
                "Offline" when device.Status != DeviceStatus.Online => "link_not_reported_online",
                "Offline" => "heartbeat_expired",
                _ => "authorization_or_maintenance"
            }, device.DeviceType);
    }

    // 2026-12-03 14:05 (+07): "Kết nối" của controller tính theo heartbeat. Trước đây đã duyệt (Approved) thì luôn hiện Approved, không bao giờ Offline.
    private static string LinkStatus(Device device) => LinkStatus(device, DateTime.UtcNow);

    internal static string LinkStatus(Device device, DateTime now)
    {
        if (device.Status == DeviceStatus.Maintenance) return "Maintenance";
        // Chưa được phép (chờ duyệt, bị từ chối, đã thu hồi): chưa có chuyện kết nối.
        if (device.EdgeState is "Pending" or "Rejected" or "Revoked")
            return device.EdgeState;
        if (device.Status != DeviceStatus.Online || device.LastSeenAt is not DateTime seen)
            return "Offline";
        var age = now - seen;
        if (age > TimeSpan.FromSeconds(90))
            return "Offline";
        if (age > TimeSpan.FromSeconds(30))
            return "Warning";
        return "Online";
    }

    // 2026-12-03 14:05 (+07): trạng thái Kiosk tính theo heartbeat, không dùng chữ "Online" đã lưu (không bao giờ tự về Offline).
    internal static string KioskLinkStatus(FarmKiosk kiosk, DateTime now)
    {
        if (kiosk.Status is "Revoked" or "Created" or "Provisioning") return kiosk.Status;
        if (kiosk.LastSeenAt is not DateTime seen) return "Offline";
        var age = now - seen;
        if (age > TimeSpan.FromMinutes(5)) return "Offline";
        if (age > TimeSpan.FromSeconds(90)) return "Warning";
        return "Online";
    }

    private async Task<KioskCredential> FindCredentialAsync(string secret, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(secret))
            throw AppException.Unauthorized();
        var hash = Hash(secret.Trim());
        return await _uow.KioskCredentials.FirstOrDefaultAsync(
                c => c.SecretHash == hash && c.RevokedAt == null, ct)
            ?? throw AppException.Unauthorized();
    }

    private async Task RevokeOpenCodesAsync(Guid kioskId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var open = await _uow.KioskProvisioningCodes.FindAsync(
            c => c.KioskId == kioskId && c.UsedAt == null && c.RevokedAt == null, ct);
        foreach (var code in open)
            code.RevokedAt = now;
    }

    private async Task<string> NextCodeAsync(CancellationToken ct)
    {
        var codes = await _uow.FarmKiosks.GetAllAsync(ct);
        var max = 0;
        foreach (var code in codes.Select(k => k.Code))
        {
            if (code.StartsWith("KIOSK-", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(code.AsSpan(6), out var n))
                max = Math.Max(max, n);
        }
        return $"KIOSK-{(max + 1):000}";
    }

    private static KioskProvisioningCode Issue(Guid kioskId) => new()
    {
        KioskId = kioskId,
        Code = NewCode(),
        ExpiresAt = DateTime.UtcNow.AddMinutes(CodeTtlMinutes)
    };

    private static string NewCode()
    {
        Span<char> raw = stackalloc char[8];
        for (var i = 0; i < raw.Length; i++)
            raw[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return $"{new string(raw[..4])}-{new string(raw[4..])}";
    }

    private static string Hash(string secret)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(bytes);
    }

    private static KioskCreatedDto MapCreated(FarmKiosk kiosk, string siteCode, KioskProvisioningCode code) =>
        new(kiosk.Id, kiosk.Code, siteCode, kiosk.Status, code.Code, code.ExpiresAt);

    private static KioskListItemDto MapItem(FarmKiosk kiosk, KioskProvisioningCode? code) =>
        new(kiosk.Id, kiosk.Code, kiosk.Name, KioskLinkStatus(kiosk, DateTime.UtcNow), kiosk.LanIp, kiosk.LastSeenAt,
            code?.Code, code?.ExpiresAt);
}
