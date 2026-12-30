using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;

namespace CrabSenseBE.Application.Interfaces;

public interface IKioskProvisioningService
{
    Task<ApiResponse<KioskCreatedDto>> CreateAsync(CreateKioskRequest request, CancellationToken ct = default);
    Task<ApiResponse<IReadOnlyList<KioskListItemDto>>> ListAsync(Guid farmingAreaId, CancellationToken ct = default);
    Task<ApiResponse<KioskCreatedDto>> IssueCodeAsync(Guid kioskId, CancellationToken ct = default);
    Task<ApiResponse<KioskCreatedDto>> ReactivateAsync(Guid kioskId, CancellationToken ct = default);
    Task<ApiResponse<KioskListItemDto>> RenameAsync(Guid kioskId, RenameKioskRequest request, CancellationToken ct = default);
    Task<ApiResponse<RedeemKioskDto>> RedeemAsync(RedeemKioskRequest request, CancellationToken ct = default);
    Task<ApiResponse<KioskSessionDto>> GetSessionAsync(string secret, CancellationToken ct = default);
    Task<ApiResponse<KioskSessionDto>> TouchAsync(string secret, string? lanIp, CancellationToken ct = default,
        KioskWaterBenchPeers? waterBench = null, IReadOnlyList<KioskRailPeer>? railPeers = null);
    Task<ApiResponse<KioskListItemDto>> RevokeAsync(Guid kioskId, CancellationToken ct = default);
    Task<ApiResponse<KioskResetDto>> DeleteAsync(Guid kioskId, CancellationToken ct = default);
    Task<ApiResponse<KioskResetDto>> ResetAreaAsync(Guid farmingAreaId, CancellationToken ct = default);
    Task<ApiResponse<RegisterControllerDto>> RegisterControllerAsync(string secret, RegisterControllerRequest request, CancellationToken ct = default);
    Task<ApiResponse<IReadOnlyList<EdgeControllerDto>>> ListControllersAsync(Guid farmingAreaId, CancellationToken ct = default);
    Task<ApiResponse<EdgeControllerDto>> ApproveControllerAsync(Guid deviceId, CancellationToken ct = default);
    Task<ApiResponse<EdgeControllerDto>> RejectControllerAsync(Guid deviceId, CancellationToken ct = default);
    Task<ApiResponse<EdgeControllerDto>> ChangeControllerKioskAsync(Guid deviceId, ChangeControllerKioskRequest request, CancellationToken ct = default);
    Task<RailBindingScope> GetRailBindingScopeAsync(Guid deviceId, CancellationToken ct = default);
    Task<RailBindingScope> GetAutomaticRailBindingScopeAsync(Guid kioskId, CancellationToken ct = default);
    Task<ApiResponse<EdgeControllerDto>> BindPreparedRailAsync(RailBindingScope scope, string mac, CancellationToken ct = default, Guid? reuseOwnerId = null, bool statusOnly = false);
    Task<DeviceBindingScope> GetDeviceBindingScopeAsync(Guid deviceId, CancellationToken ct = default);
    Task<ApiResponse<EdgeControllerDto>> BindPreparedDeviceAsync(DeviceBindingScope scope, string mac, CancellationToken ct = default, Guid? reuseOwnerId = null, string? replaceTargetMac = null);
}
