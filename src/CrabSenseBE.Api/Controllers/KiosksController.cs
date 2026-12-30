using System.Security.Cryptography;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/kiosks")]
[Authorize]
[Tags("09. Kiosk provisioning")]
public sealed class KiosksController : ControllerBase
{
    private readonly IKioskProvisioningService _kiosks;

    public KiosksController(IKioskProvisioningService kiosks) => _kiosks = kiosks;

    [HttpPost]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> Create([FromBody] CreateKioskRequest request, CancellationToken ct)
        => Execute(() => _kiosks.CreateAsync(request, ct));

    [HttpGet]
    [Authorize(Roles = AppRoles.FarmWriteWithPlatform)]
    public Task<IActionResult> List([FromQuery] Guid farmingAreaId, CancellationToken ct)
        => Execute(() => _kiosks.ListAsync(farmingAreaId, ct));

    [HttpPost("{id:guid}/provisioning-codes")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> IssueCode(Guid id, CancellationToken ct)
        => Execute(() => _kiosks.IssueCodeAsync(id, ct));

    [HttpPut("{id:guid}/name")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> Rename(Guid id, RenameKioskRequest request, CancellationToken ct)
        => Execute(() => _kiosks.RenameAsync(id, request, ct));

    [HttpPost("{id:guid}/reactivate")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> Reactivate(Guid id, CancellationToken ct)
        => Execute(() => _kiosks.ReactivateAsync(id, ct));

    [HttpPost("{id:guid}/revoke")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> Revoke(Guid id, CancellationToken ct)
        => Execute(() => _kiosks.RevokeAsync(id, ct));

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => Execute(() => _kiosks.DeleteAsync(id, ct));

    [HttpPost("reset")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> Reset([FromQuery] Guid farmingAreaId, CancellationToken ct)
        => Execute(() => _kiosks.ResetAreaAsync(farmingAreaId, ct));

    [HttpGet("controllers")]
    [Authorize(Roles = AppRoles.FarmWriteWithPlatform)]
    public Task<IActionResult> Controllers([FromQuery] Guid farmingAreaId, CancellationToken ct)
        => Execute(() => _kiosks.ListControllersAsync(farmingAreaId, ct));

    [HttpPost("/api/controllers/{id:guid}/approve")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> Approve(Guid id, CancellationToken ct)
        => Execute(() => _kiosks.ApproveControllerAsync(id, ct));

    [HttpPost("/api/controllers/{id:guid}/reject")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> Reject(Guid id, CancellationToken ct)
        => Execute(() => _kiosks.RejectControllerAsync(id, ct));

    [HttpPut("/api/controllers/{id:guid}/kiosk")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> ChangeControllerKiosk(Guid id, ChangeControllerKioskRequest request, CancellationToken ct)
        => Execute(() => _kiosks.ChangeControllerKioskAsync(id, request, ct));

    [HttpPost("/api/controllers/{id:guid}/rail-binding-ticket")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> IssueRailBindingTicket(Guid id, [FromServices] IDataProtectionProvider protection, CancellationToken ct)
        => Execute(async () =>
        {
            var scope = await _kiosks.GetRailBindingScopeAsync(id, ct);
            scope = scope with { AllowCrossAreaReuse = User.IsInRole(AppRoles.Platform) };
            var ticket = BindingProtector(protection).Protect(JsonSerializer.Serialize(scope), TimeSpan.FromMinutes(20));
            return ApiResponse<object>.Ok(new { ticket, scope.ProfileCode, scope.KioskId });
        });

    [HttpPost("/api/controllers/{id:guid}/device-binding-ticket")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> IssueDeviceBindingTicket(Guid id, [FromServices] IDataProtectionProvider protection, CancellationToken ct)
        => Execute(async () =>
        {
            var scope = await _kiosks.GetDeviceBindingScopeAsync(id, ct);
            scope = scope with { AllowCrossAreaReuse = User.IsInRole(AppRoles.Platform) };
            var ticket = DeviceBindingProtector(protection).Protect(JsonSerializer.Serialize(scope), TimeSpan.FromMinutes(20));
            return ApiResponse<object>.Ok(new { ticket, scope.ProfileCode, scope.KioskId });
        });

    [HttpPost("/api/controllers/bind-prepared-device")]
    [AllowAnonymous]
    public Task<IActionResult> BindPreparedDevice([FromBody] BindPreparedDeviceRequest request,
        [FromServices] IDataProtectionProvider protection, CancellationToken ct)
        => Execute(async () =>
        {
            if (string.IsNullOrWhiteSpace(request.Ticket) || request.Ticket.Length > 2048 || string.IsNullOrWhiteSpace(request.Mac))
                throw AppException.BadRequest("Thiếu mã ghép hoặc MAC của Device Controller.");
            DeviceBindingScope? scope;
            try
            {
                scope = JsonSerializer.Deserialize<DeviceBindingScope>(DeviceBindingProtector(protection).Unprotect(request.Ticket));
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                throw AppException.Forbidden("Lệnh ghép không còn hiệu lực. Sao chép lại lệnh trên Web.");
            }
            if (scope is null)
                throw AppException.Forbidden("Lệnh ghép không hợp lệ.");
            return await _kiosks.BindPreparedDeviceAsync(scope, request.Mac, ct, request.ReuseOwnerId, request.ReplaceTargetMac);
        });

    private static ITimeLimitedDataProtector DeviceBindingProtector(IDataProtectionProvider protection) =>
        protection.CreateProtector("CrabSense.DeviceBinding.v1").ToTimeLimitedDataProtector();

    public sealed record BindPreparedDeviceRequest(string Ticket, string? Mac, Guid? ReuseOwnerId = null, string? ReplaceTargetMac = null);

    [HttpPost("{id:guid}/rail-registration-ticket")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public Task<IActionResult> IssueAutomaticRailTicket(Guid id, [FromServices] IDataProtectionProvider protection, CancellationToken ct)
        => Execute(async () =>
        {
            var scope = await _kiosks.GetAutomaticRailBindingScopeAsync(id, ct);
            var ticket = BindingProtector(protection).Protect(JsonSerializer.Serialize(scope), TimeSpan.FromMinutes(20));
            return ApiResponse<object>.Ok(new { ticket, scope.ProfileCode, scope.KioskId });
        });

    [HttpPost("/api/controllers/bind-prepared-rail")]
    [AllowAnonymous]
    public Task<IActionResult> BindPreparedRail([FromBody] BindPreparedRailRequest request,
        [FromServices] IDataProtectionProvider protection, CancellationToken ct)
        => Execute(async () =>
        {
            if (string.IsNullOrWhiteSpace(request.Ticket) || request.Ticket.Length > 2048 || string.IsNullOrWhiteSpace(request.Mac))
                throw AppException.BadRequest("Thiếu địa chỉ MAC. Chạy lệnh nối RailCam để đọc thông tin mạch qua mạng rồi thử lại.");
            RailBindingScope? scope;
            try
            {
                scope = JsonSerializer.Deserialize<RailBindingScope>(BindingProtector(protection).Unprotect(request.Ticket));
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                throw AppException.Forbidden("Lệnh ghép không còn hiệu lực. Sao chép lại lệnh trên Web.");
            }
            if (scope is null)
                throw AppException.Forbidden("Lệnh ghép không hợp lệ.");
            return await _kiosks.BindPreparedRailAsync(scope, request.Mac, ct, request.ReuseOwnerId, request.StatusOnly);
        });

    private static ITimeLimitedDataProtector BindingProtector(IDataProtectionProvider protection) =>
        protection.CreateProtector("CrabSense.RailBinding.v1").ToTimeLimitedDataProtector();

    public sealed record BindPreparedRailRequest(string Ticket, string? Mac, Guid? ReuseOwnerId = null, bool StatusOnly = false);

    [AllowAnonymous]
    [HttpPost("/api/controllers/register")]
    public Task<IActionResult> Register([FromBody] RegisterControllerRequest request, CancellationToken ct)
        => Execute(() => _kiosks.RegisterControllerAsync(EdgeKey(), request, ct));

    [AllowAnonymous]
    [HttpPost("heartbeat")]
    public Task<IActionResult> Heartbeat([FromBody] KioskHeartbeatBody? body, CancellationToken ct)
        => Execute(() => _kiosks.TouchAsync(EdgeKey(), body?.LanIp, ct, body?.WaterBench, body?.RailPeers));

    [AllowAnonymous]
    [HttpGet("me")]
    public Task<IActionResult> Me(CancellationToken ct)
        => Execute(() => _kiosks.GetSessionAsync(EdgeKey(), ct));

    private string EdgeKey() => Request.Headers["X-Kiosk-Key"].FirstOrDefault() ?? "";

    private async Task<IActionResult> Execute<T>(Func<Task<T>> action)
    {
        try
        {
            return Ok(await action());
        }
        catch (RailBoardInUseException ex)
        {
            return Conflict(new { success = false, message = ex.Message, boardOwnerId = ex.OwnerId, canReuse = ex.CanReuse });
        }
        catch (CrabSenseBE.Application.Common.AppException ex)
        {
            return new ObjectResult(new { success = false, message = ex.Message })
            {
                StatusCode = ex.StatusCode
            };
        }
    }

    public sealed record KioskHeartbeatBody(string? LanIp, KioskWaterBenchPeers? WaterBench = null,
        IReadOnlyList<KioskRailPeer>? RailPeers = null);
}

[ApiController]
[Route("api/provision")]
[Tags("09. Kiosk provisioning")]
public sealed class KioskProvisionController : ControllerBase
{
    private readonly IKioskProvisioningService _kiosks;

    public KioskProvisionController(IKioskProvisioningService kiosks) => _kiosks = kiosks;

    [AllowAnonymous]
    [HttpPost("kiosk")]
    public async Task<IActionResult> Redeem([FromBody] RedeemKioskRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await _kiosks.RedeemAsync(request, ct));
        }
        catch (CrabSenseBE.Application.Common.AppException ex)
        {
            return new ObjectResult(new { success = false, message = ex.Message })
            {
                StatusCode = ex.StatusCode
            };
        }
    }
}
