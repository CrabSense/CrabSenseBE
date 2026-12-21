using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/harvest-weight-reviews")]
public sealed class HarvestWeightReviewsController(HarvestWeightReviewService reviews) : ControllerBase
{
    [HttpPost("check")]
    [Authorize(Roles = AppRoles.FarmStaff + "," + AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Check(CheckHarvestWeightRequest request, CancellationToken ct) =>
        Ok(ApiResponse<HarvestWeightCheck>.Ok(await reviews.CheckAsync(request, ct)));

    [HttpGet]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> List([FromQuery] Guid? farmingAreaId, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<HarvestWeightReviewDto>>.Ok(await reviews.ListAsync(farmingAreaId, ct)));

    [HttpPost("{id:guid}/decision")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Decide(Guid id, DecideHarvestWeightRequest request, CancellationToken ct)
    {
        await reviews.DecideAsync(id, request, ct);
        return Ok(ApiResponse.Ok("Đã lưu quyết định."));
    }
}
