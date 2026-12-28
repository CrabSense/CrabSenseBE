using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotInspectionService
{
    /// <summary>
    /// Returns the caller-authorized inspection details
    /// of an inbound crab lot.
    /// </summary>
    public async Task<ApiResponse<CrabLotInspectionDetailDto>>
        GetInspectionDetailsAsync(
            Guid crabLotId,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        try
        {
            return await _uow.ExecuteSerializableAsync(
                transactionCt =>
                    GetInspectionDetailsCoreAsync(
                        crabLotId,
                        transactionCt),
                ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "The inspection state changed while it was being read. " +
                "Reload the current inspection details.");
        }
    }

    /// <summary>
/// Resolves inspection details inside a consistent
/// authorization and database snapshot.
///
/// Manager and Staff responses deliberately expose
/// different report history and evidence visibility.
/// </summary>
private async Task<ApiResponse<CrabLotInspectionDetailDto>>
    GetInspectionDetailsCoreAsync(
        Guid crabLotId,
        CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    var actor =
        await _authorizationGuard
            .RequireInspectionActorAsync(ct);

    switch (actor.Role)
    {
        case UserRole.FarmManager:

            return await GetManagerInspectionDetailsAsync(
                crabLotId,
                ct);

        case UserRole.FarmStaff:

            return await GetStaffInspectionDetailsAsync(
                crabLotId,
                ct);

        default:

            throw AppException.Forbidden(
                "The current role cannot access inspection details.");
    }
}

/// <summary>
/// Returns the complete inspection history to the
/// currently authorized responsible Manager.
///
/// Before an assignment exists, the Manager may
/// receive an empty inspection state.
/// </summary>
private async Task<ApiResponse<CrabLotInspectionDetailDto>>
    GetManagerInspectionDetailsAsync(
        Guid crabLotId,
        CancellationToken ct)
{
    var authorization =
        await _authorizationGuard
            .RequireManagerInspectionReadAsync(
                crabLotId,
                ct);

    var lot =
        authorization.LotContext.Lot;

    var assignment =
        authorization.Assignment;

    if (assignment is null)
    {
        var emptyResponse =
            MapInspectionDetail(
                lot,
                null,
                Array.Empty<CrabLotInspectionReport>(),
                includeEvidenceUrls: false);

        return ApiResponse<CrabLotInspectionDetailDto>.Ok(
            emptyResponse,
            "The crab lot has not been assigned for inspection.");
    }

    var reports =
        await LoadInspectionReportsAsync(
            assignment.Id,
            ct);

    EnsureInspectionReadConsistency(
        lot,
        assignment,
        reports);

    // Validate registered evidence before exposing
    // stored references to the authorized Manager.
    foreach (var report in reports)
    {
        ct.ThrowIfCancellationRequested();

        await ResolvePersistedReviewEvidenceAsync(
            lot,
            report,
            ct);
    }

    var response =
        MapInspectionDetail(
            lot,
            assignment,
            reports,
            includeEvidenceUrls: true);

    return ApiResponse<CrabLotInspectionDetailDto>.Ok(
        response);
}

/// <summary>
/// Returns the inspection task currently assigned
/// to the authenticated Farm Staff.
///
/// Staff receive only the latest report revision
/// required to continue the current inspection task.
///
/// Historical evidence URLs are not exposed.
/// </summary>
private async Task<ApiResponse<CrabLotInspectionDetailDto>>
    GetStaffInspectionDetailsAsync(
        Guid crabLotId,
        CancellationToken ct)
{
    var authorization =
        await _authorizationGuard
            .RequireAssignedStaffAsync(
                crabLotId,
                ct);

    var lot =
        authorization.Lot;

    var assignment =
        authorization.Assignment;

    var reports =
        await LoadInspectionReportsAsync(
            assignment.Id,
            ct);

    EnsureInspectionReadConsistency(
        lot,
        assignment,
        reports);

    var latestReport =
        reports.FirstOrDefault();

    IReadOnlyList<CrabLotInspectionReport> visibleReports =
        latestReport is null
            ? Array.Empty<CrabLotInspectionReport>()
            : new[] { latestReport };

    var response =
        MapInspectionDetail(
            lot,
            assignment,
            visibleReports,
            includeEvidenceUrls: false);

    return ApiResponse<CrabLotInspectionDetailDto>.Ok(
        response);
}

/// <summary>
/// Returns inspection tasks visible to the authenticated
/// responsible Manager or currently assigned Staff.
/// </summary>
public async Task<ApiResponse<IReadOnlyList<CrabLotInspectionTaskDto>>>
    GetInspectionTasksAsync(
        CancellationToken ct = default)
{
    ct.ThrowIfCancellationRequested();

    try
    {
        return await _uow.ExecuteSerializableAsync(
            transactionCt =>
                GetInspectionTasksCoreAsync(
                    transactionCt),
            ct);
    }
    catch (DbUpdateConcurrencyException)
    {
        throw AppException.Conflict(
            "The inspection task state changed while it was being read. " +
            "Reload the current inspection tasks.");
    }
}

/// <summary>
/// Loads candidate inspection assignments using the
/// authenticated actor's persisted identity.
///
/// Every candidate must pass task-specific authorization
/// before being included in the response.
/// </summary>
private async Task<ApiResponse<IReadOnlyList<CrabLotInspectionTaskDto>>>
    GetInspectionTasksCoreAsync(
        CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    var actor =
        await _authorizationGuard
            .RequireInspectionActorAsync(ct);

    IReadOnlyList<CrabLotInspectionAssignment>
        candidates;

    if (actor.Role == UserRole.FarmManager)
    {
        candidates =
            (await _uow.CrabLotInspectionAssignments.FindAsync(
                item =>
                    item.AssignedByUserId == actor.Id,
                ct))
            .ToList();
    }
    else if (actor.Role == UserRole.FarmStaff)
    {
        candidates =
            (await _uow.CrabLotInspectionAssignments.FindAsync(
                item =>
                    item.InspectorUserId == actor.Id &&
                    item.InspectionMode ==
                        CrabLotInspectionMode.StaffInspection,
                ct))
            .ToList();
    }
    else
    {
        throw AppException.Forbidden(
            "The current role cannot access inspection tasks.");
    }

    var results =
        new List<CrabLotInspectionTaskDto>();

    foreach (var candidate in candidates
        .OrderByDescending(item => item.AssignedAt)
        .ThenBy(item => item.Id))
    {
        ct.ThrowIfCancellationRequested();

        if (candidate.Id == Guid.Empty ||
            candidate.CrabLotId == Guid.Empty)
        {
            throw AppException.Conflict(
                "The inspection task contains invalid identifiers.");
        }

        CrabLot lot;
        CrabLotInspectionAssignment assignment;

        try
        {
            if (actor.Role == UserRole.FarmManager)
            {
                var authorization =
                    await _authorizationGuard
                        .RequireResponsibleManagerAsync(
                            candidate.CrabLotId,
                            ct);

                lot =
                    authorization.LotContext.Lot;

                assignment =
                    authorization.Assignment;
            }
            else
            {
                var authorization =
                    await _authorizationGuard
                        .RequireAssignedStaffAsync(
                            candidate.CrabLotId,
                            ct);

                lot =
                    authorization.Lot;

                assignment =
                    authorization.Assignment;
            }
        }
        catch (AppException ex)
            when (ex.StatusCode is 403 or 404)
        {
            // Exclude tasks that are no longer accessible
            // under the actor's current authorization.
            continue;
        }

        if (assignment.Id != candidate.Id)
        {
            throw AppException.Conflict(
                "The persisted inspection task identity is inconsistent.");
        }

        var reports =
            await LoadInspectionReportsAsync(
                assignment.Id,
                ct);

        EnsureInspectionReadConsistency(
            lot,
            assignment,
            reports);

        var latestReport =
            reports.FirstOrDefault();

        results.Add(
            MapInspectionTask(
                lot,
                assignment,
                latestReport));
    }

    IReadOnlyList<CrabLotInspectionTaskDto> response =
        results.AsReadOnly();

    return ApiResponse<
        IReadOnlyList<CrabLotInspectionTaskDto>>.Ok(
            response);
}

/// <summary>
/// Validates the persisted relationship between an inspection
/// assignment, its report history, and the crab lot workflow.
///
/// This validation is read-only and must not repair
/// or normalize persisted workflow state.
/// </summary>
private static void EnsureInspectionReadConsistency(
    CrabLot lot,
    CrabLotInspectionAssignment assignment,
    IReadOnlyList<CrabLotInspectionReport> reports)
{
    if (assignment.CrabLotId != lot.Id)
    {
        throw AppException.Conflict(
            "The inspection assignment does not belong to the crab lot.");
    }

    if (lot.ConcurrencyVersion < 0L ||
        assignment.ConcurrencyVersion < 0L)
    {
        throw AppException.Conflict(
            "The inspection contains invalid concurrency information.");
    }

    if (reports.Any(report =>
            report.InspectionAssignmentId != assignment.Id ||
            report.InspectorUserId == Guid.Empty ||
            report.DeclaredQuantity != lot.Quantity ||
            report.DeclaredDeadOnArrival != lot.DeadOnArrival))
    {
        throw AppException.Conflict(
            "The inspection contains inconsistent report information.");
    }

    var latestReport =
        reports.FirstOrDefault();

    if (assignment.Status ==
        CrabLotInspectionAssignmentStatus.Assigned)
    {
        if (assignment.InspectionMode !=
            CrabLotInspectionMode.StaffInspection)
        {
            throw AppException.Conflict(
                "An active inspection must use StaffInspection mode.");
        }

        EnsurePendingInspectionLot(lot);

        if (latestReport?.Status ==
            CrabLotInspectionReportStatus.Accepted)
        {
            throw AppException.Conflict(
                "An active assignment cannot contain an accepted report.");
        }

        if (latestReport?.Status ==
                CrabLotInspectionReportStatus.Submitted &&
            latestReport.InspectorUserId !=
                assignment.InspectorUserId)
        {
            throw AppException.Conflict(
                "The submitted report does not match the currently assigned inspector.");
        }

        return;
    }

    if (assignment.Status !=
        CrabLotInspectionAssignmentStatus.Completed)
    {
        throw AppException.Conflict(
            "The inspection assignment has an unsupported status.");
    }

    // A rejected Staff report closes the assignment while the lot remains
    // pending the responsible Manager's direct inspection.
    if (assignment.InspectionMode == CrabLotInspectionMode.StaffInspection &&
        latestReport?.Status == CrabLotInspectionReportStatus.ChangesRequested)
    {
        EnsurePendingInspectionLot(lot);
        if (latestReport.InspectorUserId != assignment.InspectorUserId ||
            latestReport.ReviewedByUserId != assignment.AssignedByUserId ||
            !latestReport.ReviewedAt.HasValue)
        {
            throw AppException.Conflict(
                "The rejected inspection report contains invalid review information.");
        }
        return;
    }

    if (latestReport is null ||
        latestReport.Status !=
            CrabLotInspectionReportStatus.Accepted)
    {
        throw AppException.Conflict(
            "A completed inspection must contain an accepted latest report.");
    }

    if (latestReport.InspectorUserId !=
            assignment.InspectorUserId ||
        latestReport.ReviewedByUserId !=
            assignment.AssignedByUserId ||
        !latestReport.ReviewedAt.HasValue)
    {
        throw AppException.Conflict(
            "The accepted inspection report contains invalid review information.");
    }

    if (assignment.InspectionMode ==
        CrabLotInspectionMode.SelfInspection)
    {
        if (assignment.InspectorUserId != assignment.AssignedByUserId)
        {
            throw AppException.Conflict(
                "A direct inspection must be performed by the responsible Manager.");
        }

        if (reports.Count == 2)
        {
            var rejectedStaffReport = reports[1];
            if (rejectedStaffReport.Status !=
                    CrabLotInspectionReportStatus.ChangesRequested ||
                rejectedStaffReport.InspectorUserId == assignment.InspectorUserId ||
                rejectedStaffReport.ReviewedByUserId != assignment.AssignedByUserId ||
                !rejectedStaffReport.ReviewedAt.HasValue ||
                rejectedStaffReport.ReviewedAt.Value > latestReport.InspectedAt ||
                rejectedStaffReport.RevisionNumber + 1 != latestReport.RevisionNumber)
            {
                throw AppException.Conflict(
                    "The Manager takeover must preserve one earlier rejected Staff report.");
            }
        }
        else if (reports.Count != 1)
        {
            throw AppException.Conflict(
                "Direct Manager inspection may contain only its report and one rejected Staff report.");
        }
    }

    if (latestReport.AcceptedQuantity is int acceptedQuantity)
    {
        var consistent = acceptedQuantity == 0
            ? lot.Status == CrabLotStatuses.Cancelled
            : lot.Status is CrabLotStatuses.PendingStocking or CrabLotStatuses.Allocating or CrabLotStatuses.Completed;
        if (!consistent)
            throw AppException.Conflict("Trạng thái lô không khớp với số cua tiếp nhận.");
        return;
    }

    switch (latestReport.Result)
    {
        case CrabLotInspectionResult.Good:

            if (lot.Status is not (
                CrabLotStatuses.Allocating or
                CrabLotStatuses.PendingStocking or
                CrabLotStatuses.Completed))
            {
                throw AppException.Conflict(
                    "The crab lot status is inconsistent with its accepted Good inspection.");
            }

            break;

        case CrabLotInspectionResult.Bad:

            if (lot.Status != CrabLotStatuses.Cancelled)
            {
                throw AppException.Conflict(
                    "The crab lot status is inconsistent with its accepted Bad inspection.");
            }

            break;

        default:

            throw AppException.Conflict(
                "The accepted inspection result is unsupported.");
    }
}

/// <summary>
/// Maps an authorized inspection assignment to a lightweight
/// task summary without detailed history or evidence URLs.
/// </summary>
private static CrabLotInspectionTaskDto MapInspectionTask(
    CrabLot lot,
    CrabLotInspectionAssignment assignment,
    CrabLotInspectionReport? latestReport)
{
    return new CrabLotInspectionTaskDto(
        InspectionAssignmentId:
            assignment.Id,

        CrabLotId:
            lot.Id,

        LotCode:
            lot.LotCode,

        CrabLotStatus:
            lot.Status,

        FarmingAreaId:
            assignment.FarmingAreaId,

        ResponsibleManagerId:
            assignment.AssignedByUserId,

        InspectorUserId:
            assignment.InspectorUserId,

        InspectionMode:
            assignment.InspectionMode.ToString(),

        AssignmentStatus:
            assignment.Status.ToString(),

        AssignedAt:
            assignment.AssignedAt,

        DeclaredQuantity:
            lot.Quantity,

        DeclaredDeadOnArrival:
            lot.DeadOnArrival,

        LatestReportId:
            latestReport?.Id,

        LatestRevisionNumber:
            latestReport?.RevisionNumber,

        LatestReportStatus:
            latestReport?.Status.ToString(),

        AssignmentConcurrencyVersion:
            assignment.ConcurrencyVersion,

        LatestReportConcurrencyVersion:
            latestReport?.ConcurrencyVersion,

        CrabLotConcurrencyVersion:
            lot.ConcurrencyVersion);
}
}
