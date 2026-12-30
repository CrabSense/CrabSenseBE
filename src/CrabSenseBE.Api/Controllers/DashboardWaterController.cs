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
    public async Task<IActionResult> Get([FromQuery] Guid farmingAreaId,
        [FromQuery] string range = "24h", CancellationToken ct = default)
    {
        try
        {
            var scope = new FarmAreaScope(uow, user);
            if ((await scope.CurrentUserAsync(ct))?.Role != UserRole.FarmAdministrator)
                throw AppException.Forbidden();
            if (farmingAreaId == Guid.Empty)
                throw AppException.BadRequest("Chọn một khu nuôi để xem chất lượng nước.");
            await scope.EnsureAsync(farmingAreaId, manage: false, ct);
            var water = new DashboardWaterQuality(db, cache);
            var snapshot = await water.ReadAsync(farmingAreaId, range, ct);
            return Ok(ApiResponse<DashboardWaterDto>.Ok(await AreaWaterPolicy.WithAlertsAsync(uow, snapshot, ct)));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
    }
}
