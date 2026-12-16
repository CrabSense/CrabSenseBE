using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CrabSenseBE.Api.Controllers;

public sealed record ApplyHarvestSizeConfigRequest(int ExpectedVersion, HarvestSizeThresholds Thresholds);

[ApiController]
[Route("api/farms/{farmId:guid}/harvest-size-config")]
[Authorize(Roles = AppRoles.FarmPortal)]
public sealed class HarvestSizeConfigController(
    HarvestSizeConfiguration configurations, IUnitOfWork uow, ICurrentUserService user) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid farmId, CancellationToken ct)
    {
        await new FarmAreaScope(uow, user).EnsureAsync(farmId, manage: false, ct);
        return Ok(ApiResponse<HarvestSizeConfig>.Ok(await configurations.CurrentAsync(farmId, ct)));
    }

    [HttpGet("versions")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public async Task<IActionResult> History(Guid farmId, CancellationToken ct)
    {
        await new FarmAreaScope(uow, user).EnsureAsync(farmId, manage: true, ct);
        return Ok(ApiResponse<IReadOnlyList<HarvestSizeConfig>>.Ok(await configurations.HistoryAsync(farmId, ct)));
    }

    [HttpPost("versions")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public async Task<IActionResult> Apply(Guid farmId, ApplyHarvestSizeConfigRequest request, CancellationToken ct)
    {
        await new FarmAreaScope(uow, user).EnsureAsync(farmId, manage: true, ct);
        try
        {
            return Ok(ApiResponse<HarvestSizeConfig>.Ok(await configurations.ApplyAsync(
                farmId, user.UserId, request.ExpectedVersion, request.Thresholds, ct)));
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UX_FarmHarvestSizeVersions_Farm_Version" })
        {
            throw AppException.Conflict(HarvestSizeConfiguration.ChangedMessage);
        }
    }
}
