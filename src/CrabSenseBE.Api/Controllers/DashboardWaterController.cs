using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Tags("31. Dashboard")]
[Route("api/dashboard/water-quality")]
[Authorize(Roles = AppRoles.FarmAdministrator)]
public sealed class DashboardWaterController(AppDbContext db, IUnitOfWork uow,
    ICurrentUserService user, IMemoryCache cache) : ControllerBase
{
    /// <summary>One assigned area only. The rolling range applies to RAS sensors, not chemical samples.</summary>
    [HttpGet]
    [ResponseCache(NoStore = true)]
    [ProducesResponseType(typeof(ApiResponse<DashboardWaterDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> Get([FromQuery] Guid farmingAreaId,
        [FromQuery] string range = "24h", CancellationToken ct = default)
        => ReadWater(farmingAreaId, range, false, ct);

    /// <summary>Latest verified readings for a single assigned area, without history or chemical samples.</summary>
    [HttpGet("/api/monitoring/water")]
    [ResponseCache(NoStore = true)]
    [ProducesResponseType(typeof(ApiResponse<DashboardWaterDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> Live([FromQuery] Guid farmingAreaId, CancellationToken ct)
        => ReadWater(farmingAreaId, "1h", true, ct);

    private async Task<IActionResult> ReadWater(Guid farmingAreaId, string range, bool live, CancellationToken ct)
    {
        try
        {
            var scope = new FarmAreaScope(uow, user);
            await scope.DashboardSelectionAsync(farmingAreaId, ct);
            var water = new DashboardWaterQuality(db, cache);
            var snapshot = await water.ReadAsync(farmingAreaId, range, ct, live);
            return Ok(ApiResponse<DashboardWaterDto>.Ok(await AreaWaterPolicy.WithAlertsAsync(uow, snapshot, ct)));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
    }
}
