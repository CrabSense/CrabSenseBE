using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Tags("31. Dashboard")]
[Route("api/dashboard/ras-equipment")]
[Authorize(Roles = AppRoles.FarmAdministrator)]
public sealed class DashboardRasEquipmentController(IUnitOfWork uow, ICurrentUserService user,
    IConfiguration configuration) : ControllerBase
{
    /// <summary>Observed outputs of RAS equipment in one assigned area.</summary>
    [HttpGet]
    [ResponseCache(NoStore = true)]
    [ProducesResponseType(typeof(ApiResponse<DashboardRasEquipmentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] Guid farmingAreaId, CancellationToken ct = default)
    {
        try
        {
            var service = new DashboardRasEquipmentService(uow, user, configuration);
            return Ok(ApiResponse<DashboardRasEquipmentDto>.Ok(await service.ReadAsync(farmingAreaId, ct)));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
    }
}
