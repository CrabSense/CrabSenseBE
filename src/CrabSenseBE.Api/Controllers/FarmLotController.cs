using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/crab-lots")]
[Authorize(Roles = AppRoles.FarmPortal)]
[Tags("05. CRUD — Crab Lots")]
[Produces("application/json")]
public class CrabLotsController : ControllerBase
{
    private readonly IFarmLotService _service;
    public CrabLotsController(IFarmLotService service) => _service = service;

    /// <summary>[READ] List all crab lots</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
        => Ok(await _service.GetLotsAsync(ct));

    /// <summary>[READ] Next LOT-yyyyMMdd-001</summary>
    [HttpGet("next-code")]
    public async Task<IActionResult> NextCode([FromQuery] DateTime? importDate, CancellationToken ct)
        => Ok(await _service.GetNextLotCodeAsync(importDate, ct));

    [HttpGet("import-capacity")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ImportCapacity([FromQuery] Guid[] areaIds, [FromQuery] Guid? lotId, CancellationToken ct)
        => Ok(await _service.GetImportCapacityAsync(areaIds, lotId, ct));

    [HttpGet("{id:guid}/stocking/capacity")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> StockingCapacity(Guid id, [FromQuery] Guid areaId, CancellationToken ct)
        => Ok(await _service.GetStockingCapacityAsync(id, areaId, ct));

    [HttpPut("{id:guid}/area-plan")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> AdjustAreaPlan(Guid id, [FromBody] AdjustCrabLotAreaPlanRequest req, CancellationToken ct)
        => Ok(await _service.AdjustAreaPlanAsync(id, req, ct));

    [HttpGet("{id:guid}/activity-history")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ActivityHistory(Guid id, [FromQuery] int offset = 0, CancellationToken ct = default)
        => Ok(ApiResponse<CrabLotActivityHistoryDto>.Ok(await _service.GetActivityHistoryAsync(id, offset, ct)));

    /// <summary>[READ] Get crab lot by id</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        => Ok(await _service.GetLotByIdAsync(id, ct));

    [HttpPost("temporary-images")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> UploadTemporaryImage([FromForm] IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length is <= 0 or > 10485760)
            throw AppException.BadRequest("Ảnh phải có dung lượng từ 1 byte đến 10 MiB.");
        await using var stream = file.OpenReadStream();
        return Ok(await _service.UploadTemporaryImageAsync(
            new CrabSenseBE.Application.Interfaces.CrabImageFile(stream, file.FileName, file.ContentType), ct));
    }

    [HttpDelete("temporary-images/{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> RemoveTemporaryImage(Guid id, CancellationToken ct)
        => Ok(await _service.RemoveTemporaryImageAsync(id, ct));
    /// <summary>[CREATE] Tạo lô cua — Farm Manager, trong khu được phân công.</summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Create([FromBody] CreateCrabLotRequest req, CancellationToken ct)
    {
        var key = Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(key))
            throw AppException.BadRequest("Thiếu Idempotency-Key.");
        return Ok(await _service.CreateLotIdempotentAsync(req, key, ct));
    }


    /// <summary>
    /// [WF-01] Performs a direct Farm Manager inspection
    /// of an inbound crab lot.
    /// </summary>
    /// <remarks>
    /// The authenticated Farm Manager must be active and authorized
    /// to manage every farming area associated with the crab lot.
    ///
    /// The crab lot must be pending, open, and unstocked.
    ///
    /// A successful inspection is accepted immediately.
    /// A Good result transitions the lot to Allocating.
    /// A Bad result transitions the lot to Cancelled.
    ///
    /// Accepted inspection evidence cannot be modified or resubmitted.
    /// </remarks>
    [HttpPost("{id:guid}/inspections/direct")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotInspectionDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> CreateDirectInspection(
        [FromRoute] Guid id,
        [FromBody] CreateDirectCrabLotInspectionRequest request,
        [FromServices] ICrabLotInspectionService inspectionService,
        CancellationToken ct)
    {
        var response =
            await inspectionService.CreateDirectInspectionAsync(
                id,
                request,
                ct);

        return Ok(response);
    }

    /// <summary>
/// [WF-01] Assigns a Farm Staff member to inspect
/// an entire inbound crab lot.
/// </summary>
/// <remarks>
/// The authenticated Farm Manager must be authorized
/// over every farming area associated with the crab lot.
///
/// The selected Staff must belong to the same Farm Administrator,
/// report to the responsible Manager, and belong to a farming
/// area associated with the lot.
///
/// The lot must be pending, open, unstocked, and must not
/// already contain an inspection assignment.
///
/// The assignment is created without changing the lot status.
/// </remarks>
[HttpPost("{id:guid}/inspections/assign")]
[Authorize(Roles = AppRoles.FarmManager)]
[Consumes("application/json")]
[ProducesResponseType(
    typeof(ApiResponse<CrabLotInspectionDetailDto>),
    StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
[ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
public async Task<IActionResult> AssignStaffInspection(
    [FromRoute] Guid id,
    [FromBody] AssignCrabLotInspectionRequest request,
    [FromServices] ICrabLotStaffInspectionService inspectionService,
    CancellationToken ct)
{
    var response =
        await inspectionService.AssignStaffInspectionAsync(
            id,
            request,
            ct);

    return Ok(response);
}

/// <summary>
/// [WF-01] Reassigns an existing Staff inspection task.
/// </summary>
/// <remarks>
/// Only the responsible Manager may reassign the inspection.
///
/// Reassignment is permitted before the first report submission
/// or after the latest report has received ChangesRequested.
///
/// Reassignment preserves the inspection assignment identity,
/// responsible Manager, and historical report revisions.
///
/// The expected assignment version must match the current
/// persisted assignment version.
/// </remarks>
[HttpPatch("{id:guid}/inspections/reassign")]
[Authorize(Roles = AppRoles.FarmManager)]
[Consumes("application/json")]
[ProducesResponseType(
    typeof(ApiResponse<CrabLotInspectionDetailDto>),
    StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
[ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
public async Task<IActionResult> ReassignStaffInspection(
    [FromRoute] Guid id,
    [FromBody] ReassignCrabLotInspectionRequest request,
    [FromServices] ICrabLotStaffInspectionService inspectionService,
    CancellationToken ct)
{
    var response =
        await inspectionService.ReassignStaffInspectionAsync(
            id,
            request,
            ct);

    return Ok(response);
}

/// <summary>
/// [WF-01] Submits a new Staff inspection report revision.
/// </summary>
/// <remarks>
/// Only the currently assigned and authorized Farm Staff
/// may submit an inspection report.
///
/// The first submission must not reference a previous report.
///
/// A corrected submission must reference the latest
/// ChangesRequested report.
///
/// Submitted report content is immutable.
/// Submission does not complete the inspection assignment
/// or transition the crab lot out of Pending.
///
/// Evidence URLs must reference authorized registered
/// images belonging to the crab lot.
/// </remarks>
[HttpPost("{id:guid}/inspections/reports")]
[Authorize(Roles = AppRoles.FarmStaff)]
[Consumes("application/json")]
[ProducesResponseType(
    typeof(ApiResponse<CrabLotInspectionDetailDto>),
    StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
[ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
public async Task<IActionResult> SubmitInspectionReport(
    [FromRoute] Guid id,
    [FromBody] SubmitCrabLotInspectionReportRequest request,
    [FromServices] ICrabLotStaffInspectionService inspectionService,
    CancellationToken ct)
{
    var response =
        await inspectionService.SubmitInspectionReportAsync(
            id,
            request,
            ct);

    return Ok(response);
}

/// <summary>
/// [WF-01] Reviews the latest submitted Staff inspection report.
/// </summary>
/// <remarks>
/// Only the responsible Manager may review the report,
/// subject to current whole-lot authorization.
///
/// Supported actions are Accept and RequestChanges (terminal rejection).
///
/// RequestChanges rejects the report, closes its Staff assignment, and
/// preserves the Pending crab lot for direct Manager inspection.
///
/// Accept atomically accepts the report, completes the
/// assignment, and transitions the crab lot.
///
/// Good transitions the lot to Allocating.
/// Bad transitions the lot to Cancelled.
///
/// Review operations cannot modify submitted inspection content.
/// </remarks>
[HttpPost("{id:guid}/inspections/reports/{reportId:guid}/review")]
[Authorize(Roles = AppRoles.FarmManager)]
[Consumes("application/json")]
[ProducesResponseType(
    typeof(ApiResponse<CrabLotInspectionDetailDto>),
    StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
[ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
public async Task<IActionResult> ReviewInspectionReport(
    [FromRoute] Guid id,
    [FromRoute] Guid reportId,
    [FromBody] ReviewCrabLotInspectionReportRequest request,
    [FromServices] ICrabLotStaffInspectionService inspectionService,
    CancellationToken ct)
{
    var response =
        await inspectionService.ReviewInspectionReportAsync(
            id,
            reportId,
            request,
            ct);

    return Ok(response);
}

/// <summary>
/// [WF-01] Returns authorized crab lot inspection details.
/// </summary>
/// <remarks>
/// A Farm Manager must have full authorization over the lot.
///
/// Once an inspection assignment exists, only its responsible
/// Manager may access the complete inspection history.
///
/// Farm Staff may access only their currently authorized
/// inspection task and its latest report revision.
///
/// Staff responses do not expose historical evidence URLs.
///
/// This operation does not mutate workflow state
/// or concurrency versions.
/// </remarks>
[HttpGet("{id:guid}/inspections")]
[Authorize(
    Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
[ProducesResponseType(
    typeof(ApiResponse<CrabLotInspectionDetailDto>),
    StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
public async Task<IActionResult> GetInspectionDetails(
    [FromRoute] Guid id,
    [FromServices] ICrabLotStaffInspectionService inspectionService,
    CancellationToken ct)
{
    var response =
        await inspectionService.GetInspectionDetailsAsync(
            id,
            ct);

    return Ok(response);
}

/// <summary>
/// [WF-01] Returns inspection tasks visible to the current actor.
/// </summary>
/// <remarks>
/// Farm Managers receive inspection tasks for which they
/// remain the authorized responsible Manager.
///
/// Farm Staff receive only their currently authorized
/// inspection assignments.
///
/// The response contains lightweight task summaries without
/// detailed report history or evidence URLs.
///
/// An empty list is returned when no inspection tasks
/// are visible to the current actor.
/// </remarks>
[HttpGet("inspection-rejections")]
[Authorize(Roles = AppRoles.FarmStaff)]
public async Task<IActionResult> GetOwnRejectedInspection(
    [FromQuery] string? lotCode,
    [FromQuery] Guid? lotId,
    [FromServices] ICrabLotStaffInspectionService inspectionService,
    CancellationToken ct)
    => Ok(await inspectionService.GetOwnRejectedInspectionAsync(lotCode, lotId, ct));

[HttpGet("inspection-tasks")]
[Authorize(
    Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
[ProducesResponseType(
    typeof(ApiResponse<IReadOnlyList<CrabLotInspectionTaskDto>>),
    StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
public async Task<IActionResult> GetInspectionTasks(
    [FromServices] ICrabLotStaffInspectionService inspectionService,
    CancellationToken ct)
{
    var response =
        await inspectionService.GetInspectionTasksAsync(ct);

    return Ok(response);
}


    /// <summary>
    /// [WF-01] Assigns an eligible Farm Staff member
    /// to perform stocking for an inbound crab lot.
    /// </summary>
    /// <remarks>
    /// Only the responsible inspection Farm Manager
    /// may create the stocking assignment.
    ///
    /// The crab lot must have a canonical Accepted Good
    /// inspection and remain open, unstocked, and Allocating.
    ///
    /// The selected Staff must belong to the responsible
    /// Manager and the requested execution area.
    ///
    /// The selected area must have at least one available box.
    /// Staff can stock the accepted target in multiple operations.
    ///
    /// The expected lot concurrency version must match
    /// the current persisted lot version.
    ///
    /// This operation creates one independent stocking
    /// assignment without starting stocking, reserving boxes,
    /// or registering individual crabs.
    /// </remarks>
    [HttpPost("{id:guid}/stocking/assign")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingOperationDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(
        StatusCodes.Status400BadRequest)]
    [ProducesResponseType(
        StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(
        StatusCodes.Status403Forbidden)]
    [ProducesResponseType(
        StatusCodes.Status404NotFound)]
    [ProducesResponseType(
        StatusCodes.Status409Conflict)]
    [ProducesResponseType(
        StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> AssignStocking(
        [FromRoute] Guid id,
        [FromBody] AssignCrabLotStockingRequest request,
        [FromServices]
        ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.AssignStockingAsync(
                id,
                request,
                ct);

        return Ok(response);
    }



    /// <summary>
    /// [WF-01] Reassigns an existing stocking assignment
    /// before stocking starts.
    /// </summary>
    /// <remarks>
    /// Only the responsible inspection Farm Manager
    /// may reassign stocking responsibility.
    ///
    /// Reassignment is permitted only while the stocking
    /// assignment remains Assigned and unstarted.
    ///
    /// The replacement Staff and execution area must
    /// satisfy current ownership, membership, authorization,
    /// and physical box capacity requirements.
    ///
    /// Both expected concurrency versions must match
    /// the current persisted lot and assignment versions.
    ///
    /// Reassignment preserves the assignment identity,
    /// accepted inspection report, responsible Manager,
    /// and registration target.
    ///
    /// An identical valid request may complete without
    /// modifying persisted state or concurrency versions.
    ///
    /// This operation does not reserve physical boxes.
    /// </remarks>
    [HttpPatch("{id:guid}/stocking/team")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> UpdateStockingTeam(
        [FromRoute] Guid id, [FromBody] UpdateStockingTeamRequest request,
        [FromServices] ICrabLotStockingService stockingService, CancellationToken ct)
        => Ok(await stockingService.UpdateStockingTeamAsync(id, request, ct));

    [HttpPatch("{id:guid}/stocking/reassign")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingOperationDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(
        StatusCodes.Status400BadRequest)]
    [ProducesResponseType(
        StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(
        StatusCodes.Status403Forbidden)]
    [ProducesResponseType(
        StatusCodes.Status404NotFound)]
    [ProducesResponseType(
        StatusCodes.Status409Conflict)]
    [ProducesResponseType(
        StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> ReassignStocking(
        [FromRoute] Guid id,
        [FromBody] ReassignCrabLotStockingRequest request,
        [FromServices]
        ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.ReassignStockingAsync(
                id,
                request,
                ct);

        return Ok(response);
    }



    /// <summary>
    /// [WF-01] Starts an existing stocking assignment.
    /// </summary>
    /// <remarks>
    /// Only the currently assigned and authorized Farm Staff
    /// member may start stocking.
    ///
    /// The Staff member's current ownership, membership,
    /// responsible Manager, and farming area must match
    /// the persisted stocking assignment.
    ///
    /// The responsible Manager must retain authorization
    /// over every farming area associated with the crab lot.
    ///
    /// Canonical accepted inspection integrity, expected
    /// concurrency versions, lifecycle state, and available
    /// execution-area capacity must be revalidated.
    ///
    /// A successful operation transitions the stocking
    /// assignment from Assigned to InProgress and atomically
    /// records Assignment.StartedAt and CrabLot.StockedAt
    /// using the same UTC timestamp.
    ///
    /// The crab lot remains Allocating.
    ///
    /// Starting stocking does not reserve boxes or create
    /// individual crab registration records.
    /// </remarks>
    [HttpPost("{id:guid}/stocking/start")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingOperationDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(
        StatusCodes.Status400BadRequest)]
    [ProducesResponseType(
        StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(
        StatusCodes.Status403Forbidden)]
    [ProducesResponseType(
        StatusCodes.Status404NotFound)]
    [ProducesResponseType(
        StatusCodes.Status409Conflict)]
    [ProducesResponseType(
        StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> StartStocking(
        [FromRoute] Guid id,
        [FromBody] StartCrabLotStockingRequest request,
        [FromServices]
        ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.StartStockingAsync(
                id,
                request,
                ct);

        return Ok(response);
    }

    /// <summary>
/// [WF-01] Registers individual crabs within an active
/// stocking assignment.
/// </summary>
/// <remarks>
/// Only the currently assigned and authorized Farm Staff
/// member may perform registration.
///
/// Supports manual and automatic allocation for batches
/// of 1 to 80 crabs.
///
/// Registration is atomic and does not complete
/// the stocking assignment.
/// </remarks>
[HttpPost("{id:guid}/stocking/register")]
[Authorize(Roles = AppRoles.FarmStaff)]
[Consumes("application/json")]
[ProducesResponseType(
    typeof(ApiResponse<CrabLotRegistrationResultDto>),
    StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
[ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
public async Task<IActionResult> RegisterStockingCrabs(
    [FromRoute] Guid id,
    [FromBody] RegisterCrabLotCrabsRequest request,
    [FromServices] ICrabLotStockingService stockingService,
    CancellationToken ct)
{
    var response = await stockingService.RegisterCrabsAsync(
        id,
        request,
        ct);

    return Ok(response);
}


    [HttpPost("{id:guid}/stocking/complete-area")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> CompleteStockingArea(Guid id,
        [FromBody] CompleteStockingAreaRequest request,
        [FromServices] ICrabLotStockingService stockingService, CancellationToken ct)
    {
        if (request.ExpectedLotVersion is not uint lotVersion ||
            request.ExpectedAssignmentVersion is not long assignmentVersion)
            return BadRequest("Thiếu phiên bản lô hoặc phân công.");
        await stockingService.CompleteStockingAreaAsync(id, lotVersion, assignmentVersion, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/stocking/shortfall")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> ReportStockingShortfall(Guid id,
        [FromBody] StockingShortfallRequest request,
        [FromServices] ICrabLotStockingService stockingService, CancellationToken ct)
        => Ok(await stockingService.ReportStockingShortfallAsync(id, request.MissingQuantity, request.Reason, ct));

    [HttpGet("{id:guid}/stocking/shortfalls/{areaId:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> GetStockingShortfalls(Guid id, Guid areaId,
        [FromServices] ICrabLotStockingService service, CancellationToken ct)
        => Ok(await service.GetStockingShortfallsAsync(id, areaId, ct));

    [HttpGet("{id:guid}/stocking/shortfalls/{areaId:guid}/history")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> GetStockingShortfallHistory(Guid id, Guid areaId,
        [FromServices] ICrabLotStockingService service, CancellationToken ct)
        => Ok(await service.GetStockingShortfallHistoryAsync(id, areaId, ct));

    [HttpPost("{id:guid}/stocking/shortfalls/{areaId:guid}/{reportId:guid}/approve")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ApproveStockingShortfall(Guid id, Guid areaId, Guid reportId,
        [FromBody] CompleteStockingAreaRequest request,
        [FromServices] ICrabLotStockingService service, CancellationToken ct)
    {
        if (request.ExpectedLotVersion is not uint lotVersion ||
            request.ExpectedAssignmentVersion is not long assignmentVersion)
            return BadRequest("Thiếu phiên bản lô hoặc phân công.");
        return Ok(await service.ApproveStockingShortfallAsync(
            id, areaId, reportId, lotVersion, assignmentVersion, ct));
    }

    public sealed record StockingShortfallRequest(int MissingQuantity, string? Reason);

    public sealed record CompleteStockingAreaRequest(uint? ExpectedLotVersion, long? ExpectedAssignmentVersion);

    /// <summary>
    /// [WF-01] Generates or explicitly regenerates the
    /// canonical working stocking summary.
    /// </summary>
    /// <remarks>
    /// Only the currently assigned and authorized Farm Staff
    /// member may perform this operation.
    ///
    /// Registration must satisfy the canonical accepted
    /// inspection target before summary generation.
    ///
    /// All summary identities, quantities, measurements,
    /// aggregates, and source fingerprints are calculated
    /// from persisted canonical registration data.
    ///
    /// Initial generation requires no expected summary version.
    /// Explicit regeneration requires the current summary version.
    ///
    /// This operation does not submit the summary or change
    /// the lot and stocking assignment workflow states.
    /// </remarks>
    [HttpPost("{id:guid}/stocking/summary")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingSummaryDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> GenerateStockingSummary(
        [FromRoute] Guid id,
        [FromBody] GenerateCrabLotStockingSummaryRequest request,
        [FromServices] ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.GenerateStockingSummaryAsync(
                id,
                request,
                ct);

        return Ok(response);
    }



    /// <summary>
    /// [WF-01] Corrects the canonical initial registration
    /// information of an individual crab.
    /// </summary>
    /// <remarks>
    /// Only the currently assigned and authorized Farm Staff
    /// member may correct registration information.
    ///
    /// Editable initial registration fields are supplied as
    /// a complete replacement, including explicitly supplied
    /// nullable text values.
    ///
    /// Registration identity, original allocation identity,
    /// historical registration timestamps, and canonical
    /// registration quantities are preserved.
    ///
    /// Effective corrections record before-and-after audit
    /// information and invalidate an existing working summary.
    ///
    /// The correction does not relocate the crab, submit
    /// the summary, or transition workflow states.
    /// </remarks>
    [HttpPatch("{id:guid}/stocking/crabs/{crabId:guid}/registration")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotRegistrationCorrectionResultDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> CorrectStockingRegistration(
        [FromRoute] Guid id,
        [FromRoute] Guid crabId,
        [FromBody] CorrectCrabLotRegistrationRequest request,
        [FromServices] ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.CorrectCrabRegistrationAsync(
                id,
                crabId,
                request,
                ct);

        return Ok(response);
    }



    /// <summary>
    /// [WF-01] Returns the authorized current stocking
    /// summary, revision metadata, registration progress,
    /// and applicable validity.
    /// </summary>
    /// <remarks>
    /// Access is restricted to the currently authorized
    /// assigned Farm Staff, responsible Farm Manager,
    /// or owning Farm Administrator.
    ///
    /// Farm Administrator access requires exclusive
    /// ownership of every farming area associated
    /// with the crab lot.
    ///
    /// Draft and Submitted revisions are evaluated against
    /// the current persisted canonical registration source.
    ///
    /// Approved revisions are represented by historical
    /// metadata without reinterpreting the approval decision.
    ///
    /// Rejected revisions remain historical records and
    /// are not selected as current working summaries.
    ///
    /// Missing, stale, invalid, and ineligible summaries
    /// are represented through the computed validity contract.
    ///
    /// Invalid and ineligible snapshot contents are not
    /// exposed in the response. Canonically resolved
    /// revision metadata remains available independently
    /// from the snapshot payload.
    ///
    /// This operation does not modify persisted state
    /// or concurrency versions.
    /// </remarks>
    [HttpGet("{id:guid}/stocking/summary")]
    [Authorize(Roles = AppRoles.FarmPortal)]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingSummaryReviewDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetStockingSummary(
        [FromRoute] Guid id,
        [FromServices] ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.GetStockingSummaryAsync(
                id,
                ct);

        return Ok(response);
    }



    /// <summary>
    /// [WF-01] Submits the exact current working stocking
    /// summary revision for Manager approval.
    /// </summary>
    /// <remarks>
    /// Only the currently assigned and authorized Farm Staff
    /// member may submit the summary.
    ///
    /// The lot, assignment and summary expected versions
    /// must match their persisted values.
    ///
    /// Submission revalidates canonical registration
    /// integrity and atomically transitions the lot to
    /// PendingApproval, the assignment to SummarySubmitted,
    /// and the summary to Submitted.
    /// </remarks>
    [HttpPost("{id:guid}/stocking/summary/{summaryId:guid}/submit")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingSummaryWorkflowResultDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> SubmitStockingSummary(
        [FromRoute] Guid id,
        [FromRoute] Guid summaryId,
        [FromBody] SubmitCrabLotStockingSummaryRequest request,
        [FromServices] ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.SubmitStockingSummaryAsync(
                id,
                summaryId,
                request,
                ct);

        return Ok(response);
    }

    /// <summary>
    /// [WF-01] Approves the exact pending stocking
    /// summary revision.
    /// </summary>
    /// <remarks>
    /// Only the currently authorized responsible Farm
    /// Manager may approve the submitted revision.
    ///
    /// Approval requires all expected versions and full
    /// canonical submitted summary integrity.
    ///
    /// Successful approval completes the lot and assignment
    /// and records the summary as Approved.
    ///
    /// Approval does not close the lot.
    /// </remarks>
    [HttpPost("{id:guid}/stocking/summary/{summaryId:guid}/approve")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingSummaryWorkflowResultDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> ApproveStockingSummary(
        [FromRoute] Guid id,
        [FromRoute] Guid summaryId,
        [FromBody] ApproveCrabLotStockingSummaryRequest request,
        [FromServices] ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.ApproveStockingSummaryAsync(
                id,
                summaryId,
                request,
                ct);

        return Ok(response);
    }

    /// <summary>
    /// [WF-01] Rejects the exact pending stocking
    /// summary revision.
    /// </summary>
    /// <remarks>
    /// Only the currently authorized responsible Farm
    /// Manager may reject the submitted revision.
    ///
    /// All expected versions and a nonblank rejection
    /// reason are required.
    ///
    /// A stale or semantically invalid payload may be
    /// rejected when authorization, identity, lifecycle,
    /// and concurrency requirements are satisfied.
    ///
    /// Rejection preserves the historical submitted
    /// revision and reopens the stocking workflow.
    /// </remarks>
    [HttpPost("{id:guid}/stocking/summary/{summaryId:guid}/reject")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingSummaryWorkflowResultDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> RejectStockingSummary(
        [FromRoute] Guid id,
        [FromRoute] Guid summaryId,
        [FromBody] RejectCrabLotStockingSummaryRequest request,
        [FromServices] ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.RejectStockingSummaryAsync(
                id,
                summaryId,
                request,
                ct);

        return Ok(response);
    }

    /// <summary>
    /// [WF-01] Returns authorized stocking summary
    /// revision history in ascending revision order.
    /// </summary>
    /// <remarks>
    /// Uses the same persisted authorization boundary
    /// as the current stocking summary read operation.
    ///
    /// Includes canonical revision identities, versions,
    /// submission metadata and historical review decisions.
    ///
    /// Historical snapshot payloads are not exposed.
    /// Inconsistent canonical history is rejected.
    ///
    /// This operation does not modify persisted state.
    /// </remarks>
    [HttpGet("{id:guid}/stocking/summary/history")]
    [Authorize(Roles = AppRoles.FarmPortal)]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingSummaryHistoryDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetStockingSummaryHistory(
        [FromRoute] Guid id,
        [FromServices] ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.GetStockingSummaryHistoryAsync(
                id,
                ct);

        return Ok(response);
    }

    /// <summary>
    /// [WF-01] Returns authorized details of a
    /// canonical crab lot stocking assignment.
    /// </summary>
    /// <remarks>
    /// Only the responsible Farm Manager or currently
    /// assigned Farm Staff may access the assignment.
    ///
    /// Current ownership, membership, Manager scope,
    /// and canonical assignment integrity are validated.
    ///
    /// Both unstarted and started stocking assignments
    /// are supported.
    ///
    /// Available physical box capacity is not a
    /// requirement for authorized read access.
    ///
    /// This operation does not change persisted state
    /// or concurrency versions.
    /// </remarks>
    [HttpGet("{id:guid}/stocking")]
    [Authorize(
        Roles = AppRoles.FarmManager + "," +
                AppRoles.FarmStaff)]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotStockingDetailDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(
        StatusCodes.Status400BadRequest)]
    [ProducesResponseType(
        StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(
        StatusCodes.Status403Forbidden)]
    [ProducesResponseType(
        StatusCodes.Status404NotFound)]
    [ProducesResponseType(
        StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetStockingDetails(
        [FromRoute] Guid id,
        [FromQuery] Guid? areaId,
        [FromServices]
        ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            areaId.HasValue
                ? await stockingService.GetStockingDetailsAsync(id, areaId.Value, ct)
                : await stockingService.GetStockingDetailsAsync(id, ct);

        return Ok(response);
    }



    /// <summary>
    /// [WF-01] Returns stocking tasks visible
    /// to the currently authenticated actor.
    /// </summary>
    /// <remarks>
    /// Farm Managers receive stocking assignments
    /// for which they remain the responsible and
    /// currently authorized Manager.
    ///
    /// Farm Staff receive only their currently
    /// assigned and authorized stocking tasks.
    ///
    /// Assignments that no longer satisfy current
    /// authorization are excluded from the result.
    ///
    /// Task summaries exclude historical inspection
    /// evidence and unrelated farming area details.
    ///
    /// An empty list is returned when no stocking
    /// assignments are visible to the current actor.
    ///
    /// This operation does not mutate persisted state.
    /// </remarks>
    [HttpGet("stocking-tasks")]
    [Authorize(
        Roles = AppRoles.FarmManager + "," +
                AppRoles.FarmStaff)]
    [ProducesResponseType(
        typeof(ApiResponse<
            IReadOnlyList<CrabLotStockingTaskDto>>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(
        StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(
        StatusCodes.Status403Forbidden)]
    [ProducesResponseType(
        StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetStockingTasks(
        [FromServices]
        ICrabLotStockingService stockingService,
        CancellationToken ct)
    {
        var response =
            await stockingService.GetStockingTasksAsync(ct);

        return Ok(response);
    }




    /// <summary>[UPDATE] Sửa thông tin lô — Farm Manager, trong khu được phân công.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateCrabLotRequest req, CancellationToken ct)
        => Ok(await _service.UpdateLotAsync(id, req, ct));

    /// <summary>[CREATE] Upload ảnh lô nhập lên Google Drive — CrabLots/{mã lô}/. URL ghi vào ImageUrlsJson.</summary>
    [HttpPost("{id:guid}/images")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [RequestSizeLimit(30_000_000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadImages(
        Guid id,
        [FromForm] List<IFormFile>? files,
        IFormFile? file,
        CancellationToken ct = default)
        => Ok(await _service.UploadImagesAsync(id, ToImageFiles(files, file), TryGetUserId(), ct));

    /// <summary>[READ] Stream 1 ảnh lô (Drive). Desktop dùng kèm Bearer.</summary>
    [HttpGet("{id:guid}/photos/{index:int}")]
    public async Task<IActionResult> GetPhoto(Guid id, int index, CancellationToken ct)
    {
        var photo = await _service.GetPhotoAsync(id, index, ct);
        if (photo is null) return NotFound();
        return File(photo.Data, photo.ContentType);
    }

    /// <summary>[ACTION] Kết thúc vòng đời lô. Còn cua chưa lột thì phải ghi phương án xử lý.</summary>
    [HttpPost("{id:guid}/close")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Close(Guid id, [FromBody] CloseCrabLotRequest? req, CancellationToken ct)
        => Ok(await _service.CloseLotAsync(id, req ?? new CloseCrabLotRequest(), ct));

    public sealed record SoftDeleteLotRequest(string Reason);

    [HttpPost("{id:guid}/soft-delete")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> SoftDelete(Guid id, [FromBody] SoftDeleteLotRequest request, CancellationToken ct)
        => Ok(await _service.SoftDeleteLotAsync(id, request.Reason, ct));

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => Ok(await _service.DeleteLotAsync(id, ct));

    private static IReadOnlyList<CrabImageFile> ToImageFiles(List<IFormFile>? files, IFormFile? file)
    {
        var list = new List<IFormFile>();
        if (files is { Count: > 0 })
            list.AddRange(files.Where(f => f is { Length: > 0 }));
        if (file is { Length: > 0 } && list.All(f => f != file))
            list.Add(file);
        return list
            .Select(f => new CrabImageFile(
                f.OpenReadStream(), f.FileName, f.ContentType ?? "application/octet-stream"))
            .ToList();
    }

    private Guid? TryGetUserId()
    {
        var raw = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
        return raw is not null && Guid.TryParse(raw, out var id) && id != Guid.Empty ? id : null;
    }
}
