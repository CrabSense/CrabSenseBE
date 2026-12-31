namespace CrabSenseBE.Application.DTOs.Kiosk;

public record CreateKioskRequest(Guid FarmingAreaId, string? Name);
public record RenameKioskRequest(string Name);
public record ChangeControllerKioskRequest(Guid? KioskId, Guid? ExpectedKioskId);
public sealed record RailBindingScope(Guid DeviceId, Guid KioskId, string ProfileCode, bool AllowCrossAreaReuse = false);
public sealed record DeviceBindingScope(Guid DeviceId, Guid KioskId, string ProfileCode, bool AllowCrossAreaReuse = false);

public sealed class RailBoardInUseException(Guid ownerId, bool canReuse, string message)
    : CrabSenseBE.Application.Common.AppException(message, 409)
{
    public Guid OwnerId { get; } = ownerId;
    public bool CanReuse { get; } = canReuse;
}

public record KioskCreatedDto(
    Guid Id,
    string Code,
    string SiteCode,
    string Status,
    string ProvisioningCode,
    DateTime ExpiresAt);

public record KioskListItemDto(
    Guid Id,
    string Code,
    string? Name,
    string Status,
    string? LanIp,
    DateTime? LastSeenAt,
    string? ProvisioningCode,
    DateTime? ProvisioningExpiresAt);

public record RedeemKioskRequest(string Code, string? LanIp);

public record RedeemKioskDto(
    Guid KioskId,
    string KioskCode,
    string SiteCode,
    string Secret);

public record KioskSessionDto(
    Guid KioskId,
    string KioskCode,
    string SiteCode,
    string Status);

public sealed record KioskRailPeer(string DeviceCode, string Mac, DateTimeOffset ReceivedAt);

public sealed record KioskWaterBenchPeers(string MasterHardwareId, string SlaveHardwareId,
    bool? MasterOnline = null, bool? SlaveOnline = null,
    string? MasterIpAddress = null, string? SlaveIpAddress = null);

public record KioskResetDto(int KiosksRemoved, int ControllersUnlinked);

public record RegisterControllerRequest(
    string? DeviceCode,
    string? Mac,
    string? Firmware,
    string? Hardware,
    string? IpAddress,
    bool ResolveRailProfile = false);

public record RegisterControllerDto(
    Guid DeviceId,
    string DeviceCode,
    string EdgeState,
    string? Secret);

public record EdgeControllerDto(
    Guid Id,
    string DeviceCode,
    string? Mac,
    string? IpAddress,
    string EdgeState,
    string LinkStatus,
    Guid? KioskId,
    string? KioskCode,
    DateTime? LastSeenAt,
    string? LinkReason = null,
    string? DeviceType = null);
