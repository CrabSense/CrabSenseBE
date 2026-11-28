using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/rails")]
[Authorize]
[Tags("10. Rail camera")]
public sealed class RailsController : ControllerBase
{
    private readonly RailDesk _desk;

    public RailsController(RailDesk desk) => _desk = desk;

    [HttpPost]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Register([FromBody] RegisterRailBody body, CancellationToken ct)
    {
        var id = await _desk.RegisterAsync(body.FarmingAreaId, body.ControllerDeviceId, body.Code, body.FarmingRowId, body.KioskId, ct);
        return Ok(ApiResponse<Guid>.Ok(id));
    }

    [HttpGet("{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, CancellationToken ct)
        => Ok(ApiResponse<RailStatus>.Ok(await _desk.StatusAsync(id, ct)));

    [HttpPut("{id:guid}/calibration")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Calibration(Guid id, [FromBody] CalibrationBody body, CancellationToken ct)
    {
        await _desk.SetLimitsAsync(id, body.MaxX, body.MaxZ, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/slots")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Slot(Guid id, [FromBody] SlotBody body, CancellationToken ct)
    {
        await _desk.AssignSlotAsync(id, body.BoxId, body.Tier, body.Column, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/stops/{boxId:guid}")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Stop(Guid id, Guid boxId, [FromBody] StopBody body, CancellationToken ct)
    {
        await _desk.ConfirmStopAsync(id, boxId, body.X, body.Z, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/home")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Home(Guid id, CancellationToken ct)
    {
        await _desk.HomeAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/capture-requests")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Capture(Guid id, [FromBody] CaptureBody body, CancellationToken ct)
    {
        await _desk.RequestCaptureAsync(id, body.BoxId, ct);
        return Accepted(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/boxes/{boxId:guid}/pause")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Pause(Guid id, Guid boxId, [FromBody] PauseBody body, CancellationToken ct)
    {
        await _desk.PauseBoxAsync(id, boxId, body.Paused, body.Reason, ct);
        return Ok(ApiResponse.Ok());
    }
}

public sealed record RegisterRailBody(Guid FarmingAreaId, Guid ControllerDeviceId, string Code, Guid? FarmingRowId, Guid? KioskId);
public sealed record CalibrationBody(decimal MaxX, decimal MaxZ);
public sealed record SlotBody(Guid BoxId, int Tier, int Column);
public sealed record StopBody(decimal X, decimal Z);
public sealed record CaptureBody(Guid BoxId);
public sealed record PauseBody(bool Paused, string? Reason);
