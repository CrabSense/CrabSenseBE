using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.BoxInspections;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabSenseBE.Api.Controllers;

// 2026-12-01 10:03 (+07): giao việc kiểm tra hộp (UC-19).
[ApiController]
[Route("api/box-inspections")]
[Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
public sealed class BoxInspectionsController : ControllerBase
{
    private readonly IBoxInspectionService _service;

    public BoxInspectionsController(IBoxInspectionService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] Guid? farmingAreaId, [FromQuery] Guid? boxId, [FromQuery] string? status, CancellationToken ct)
        => Ok(await _service.ListAsync(farmingAreaId, boxId, status, ct));

    [HttpPost]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Create([FromBody] CreateBoxInspectionRequest request, CancellationToken ct)
        => Ok(await _service.CreateAsync(request, ct));

    [HttpPut("{id:guid}/accept")]
    public async Task<IActionResult> Accept(Guid id, CancellationToken ct)
        => Ok(await _service.AcceptAsync(id, ct));

    [HttpPut("{id:guid}/complete")]
    public async Task<IActionResult> Complete(
        Guid id, [FromBody] CompleteBoxInspectionRequest request, CancellationToken ct)
        => Ok(await _service.CompleteAsync(id, request, ct));

    [HttpPut("{id:guid}/cancel")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Cancel(
        Guid id, [FromBody] CancelBoxInspectionRequest request, CancellationToken ct)
        => Ok(await _service.CancelAsync(id, request, ct));
}
