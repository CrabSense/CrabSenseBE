using CrabSenseBE.Application.DTOs.Mortality;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace CrabSenseBE.Api.Controllers;

/// <summary>
/// API quản lý ghi nhận cua chết.
/// </summary>
[ApiController]
[Route("api/mortality")]
[Authorize(Roles = AppRoles.FarmPortal)]
public class MortalityController : ControllerBase
{
    private readonly IMortalityService _service;

    public MortalityController(
        IMortalityService service)
    {
        _service = service;
    }

    /// <summary>
    /// Staff ghi nhận cua chết: BE xác nhận ngay, đánh dấu Dead và giải phóng hộp.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.FarmStaff + "," + AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> RecordMortality(
        [FromBody] RecordMortalityRequest request,
        CancellationToken cancellationToken)
    {
        if (User.IsInRole(AppRoles.FarmManager) && !request.HarvestAssignmentId.HasValue)
            return Forbid();

        // Lấy UserId từ JWT.
        var userIdClaim =
            User.FindFirstValue(
                ClaimTypes.NameIdentifier);

        if (!Guid.TryParse(
                userIdClaim,
                out var userId))
        {
            return Unauthorized();
        }

        var result =
            await _service.RecordMortalityAsync(
                userId,
                request,
                cancellationToken);

        return Ok(new
        {
            success = true,
            data = result
        });
    }

    /// <summary>
    /// Lấy danh sách các bản ghi cua chết.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult>
        GetMortalityRecords(
            CancellationToken cancellationToken)
    {
        var result =
            await _service
                .GetMortalityRecordsAsync(
                    cancellationToken);

        return Ok(new
        {
            success = true,
            data = result
        });
    }

    /// <summary>Chỉ dùng để giải quyết hồ sơ PendingDeath cũ; ghi nhận mới không cần Manager duyệt.</summary>
    [HttpPost("by-crab/{crabId:guid}/confirm")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> ConfirmPendingByCrab(
        Guid crabId,
        [FromBody] ConfirmMortalityRequest request,
        CancellationToken cancellationToken)
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized();
        return Ok(new
        {
            success = true,
            data = await _service.ConfirmPendingByCrabAsync(
                crabId, userId, request, cancellationToken)
        });
    }

    /// <summary>Chỉ dùng để giải quyết hồ sơ PendingDeath cũ; ghi nhận mới không cần Manager duyệt.</summary>
    [HttpPost("{id:guid}/confirm")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> ConfirmMortality(
        Guid id,
        [FromBody] ConfirmMortalityRequest request,
        CancellationToken cancellationToken)
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized();
        return Ok(new
        {
            success = true,
            data = await _service.ConfirmMortalityAsync(
                id, userId, request, cancellationToken)
        });
    }

}
