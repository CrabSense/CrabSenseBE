using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
public sealed class CrabLotAreaInspectionsController(CrabLotInspectionService service) : ControllerBase
{
    [HttpGet("api/crab-lots/{lotId:guid}/area-inspections")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Get(Guid lotId, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<CrabLotAreaInspection>>.Ok(await service.GetAreaInspectionsAsync(lotId, ct)));

    [HttpPut("api/crab-lots/{lotId:guid}/area-inspections/{areaId:guid}/assignment")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Assign(Guid lotId, Guid areaId, AreaInspectionAssignmentRequest request, CancellationToken ct) =>
        Ok(ApiResponse<CrabLotAreaInspection>.Ok(await service.AssignAreaInspectionAsync(lotId, areaId, request, ct)));

    [HttpPost("api/crab-lots/{lotId:guid}/area-inspections/{areaId:guid}/review")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Review(Guid lotId, Guid areaId, AreaInspectionReview request, CancellationToken ct) =>
        Ok(ApiResponse<CrabLotAreaInspection>.Ok(await service.ReviewAreaInspectionAsync(lotId, areaId, request, ct)));

    [HttpPost("api/crab-lots/{lotId:guid}/area-inspections/{areaId:guid}/disposition")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Decide(Guid lotId, Guid areaId, AreaInspectionDisposition request, CancellationToken ct) =>
        Ok(ApiResponse<CrabLotAreaInspection>.Ok(await service.DecideAreaInspectionAsync(lotId, areaId, request, ct)));

    [HttpPost("api/crab-lots/{lotId:guid}/area-inspections/{areaId:guid}/confirm")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ConfirmAsManager(Guid lotId, Guid areaId, AreaInspectionSubmission request, CancellationToken ct) =>
        Ok(ApiResponse<CrabLotAreaInspection>.Ok(await service.ConfirmManagerAreaInspectionAsync(lotId, areaId, request, ct)));

    [HttpPost("api/crab-lots/{lotId:guid}/area-inspections/{areaId:guid}/submit")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> SubmitAsManager(Guid lotId, Guid areaId, AreaInspectionSubmission request, CancellationToken ct) =>
        Ok(ApiResponse<CrabLotAreaInspection>.Ok(await service.SubmitManagerAreaInspectionAsync(lotId, areaId, request, ct)));

    [HttpGet("api/area-inspections/tasks")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> MyTasks(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<CrabLotAreaInspection>>.Ok(await service.GetMyAreaInspectionsAsync(ct)));

    [HttpPost("api/area-inspections/tasks/{taskId:guid}/submit")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> Submit(Guid taskId, AreaInspectionSubmission request, CancellationToken ct) =>
        Ok(ApiResponse<CrabLotAreaInspection>.Ok(await service.SubmitAreaInspectionAsync(taskId, request, ct)));
}
