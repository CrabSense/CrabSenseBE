using Microsoft.Extensions.Logging;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotInspectionService
{
    /// <summary>
    /// Assigns an eligible Staff member to inspect
    /// an entire inbound crab lot.
    /// </summary>
    public async Task<ApiResponse<CrabLotInspectionDetailDto>>
        AssignStaffInspectionAsync(
            Guid crabLotId,
            AssignCrabLotInspectionRequest request,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var validatedRequest =
            CrabLotInspectionRequestValidator
                .ValidateAssignmentRequest(
                    crabLotId,
                    request);

        try
        {
            var response = await _uow.ExecuteSerializableAsync(
                transactionCt =>
                    AssignStaffInspectionCoreAsync(
                        crabLotId,
                        validatedRequest,
                        transactionCt),
                ct);

            if (response.Success && response.Data is not null)
            {
                await NotifyStaffInspectionAssignmentAsync(
                    response.Data,
                    NotificationTypeCodes.AssignmentAssigned,
                    "Bạn được phân công kiểm tra lô cua. " +
                        "Mở mục thông báo để xem thông tin lô và thực hiện kiểm tra.");
            }

            return response;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "The crab lot inspection assignment conflicted " +
                "with another operation. Reload the current " +
                "crab lot state before trying again.");
        }
    }

    /// <summary>
    /// Executes Staff assignment inside a serializable
    /// mutation transaction.
    /// </summary>
    private async Task<ApiResponse<CrabLotInspectionDetailDto>>
        AssignStaffInspectionCoreAsync(
            Guid crabLotId,
            ValidatedAssignCrabLotInspectionRequest request,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var authorization =
            await _authorizationGuard.RequireWholeLotManagerAsync(
                crabLotId,
                ct);

        var manager = authorization.Manager;
        var lot = authorization.Lot;

        EnsurePendingInspectionLot(lot);

        await EnsureNoExistingInspectionAsync(
            lot.Id,
            ct);

        await EnsureNoExistingCrabsAsync(
            lot.Id,
            ct);

        var eligibleStaff =
            await _authorizationGuard.RequireEligibleStaffAsync(
                authorization,
                request.StaffUserId,
                ct);

        var now = DateTime.UtcNow;

        EnsureInspectionLotVersionCanAdvance(lot);

        var assignment =
            CrabLotInspectionAssignment.CreateStaffInspection(
                crabLotId: lot.Id,
                farmingAreaId: eligibleStaff.FarmingAreaId,
                managerUserId: manager.Id,
                staffUserId: eligibleStaff.Staff.Id,
                assignedAt: now,
                notes: request.Notes);

        ct.ThrowIfCancellationRequested();

        await _uow.CrabLotInspectionAssignments.AddAsync(
            assignment,
            ct);

        lot.Status = CrabLotStatuses.Inspecting;
        MarkInspectionLotMutation(
            lot,
            now);

        await ConfigAudit.WriteAsync(
            _uow,
            manager.Id,
            "AssignCrabLotInspection",
            "CrabLot",
            lot.Id,
            $"AssignmentId={assignment.Id}; " +
            $"ManagerId={manager.Id}; " +
            $"InspectorId={assignment.InspectorUserId}; " +
            $"FarmingAreaId={assignment.FarmingAreaId}; " +
            $"AssignmentVersion={assignment.ConcurrencyVersion}",
            ct);

        ct.ThrowIfCancellationRequested();

        await _uow.SaveChangesAsync(ct);

        ct.ThrowIfCancellationRequested();

        var response = MapInspectionDetail(
            lot,
            assignment,
            Array.Empty<CrabLotInspectionReport>());

        return ApiResponse<CrabLotInspectionDetailDto>.Ok(
            response,
            "The crab lot inspection has been assigned successfully.");
    }

    /// <summary>
/// Reassigns an existing delegated inspection
/// to an eligible Staff member.
/// </summary>
public async Task<ApiResponse<CrabLotInspectionDetailDto>>
    ReassignStaffInspectionAsync(
        Guid crabLotId,
        ReassignCrabLotInspectionRequest request,
        CancellationToken ct = default)
{
    ct.ThrowIfCancellationRequested();

    var validatedRequest =
        CrabLotInspectionRequestValidator
            .ValidateReassignmentRequest(
                crabLotId,
                request);

    try
    {
        var response = await _uow.ExecuteSerializableAsync(
            transactionCt =>
                ReassignStaffInspectionCoreAsync(
                    crabLotId,
                    validatedRequest,
                    transactionCt),
            ct);

        if (response.Success && response.Data is not null)
        {
            await NotifyStaffInspectionAssignmentAsync(
                response.Data,
                NotificationTypeCodes.AssignmentChanged,
                "Bạn được phân công kiểm tra lô cua. " +
                    "Mở mục thông báo để xem thông tin lô và thực hiện kiểm tra.");
        }

        return response;
    }
    catch (DbUpdateConcurrencyException)
    {
        throw AppException.Conflict(
            "The inspection assignment was changed by " +
            "another operation. Reload the current " +
            "inspection state before trying again.");
    }
}

private async Task NotifyStaffInspectionAssignmentAsync(
    CrabLotInspectionDetailDto details,
    string typeCode,
    string message)
{
    var assignment = details.Assignment;
    if (_notifications is null
        || assignment is null
        || assignment.InspectorUserId == Guid.Empty)
    {
        return;
    }

    try
    {
        await _notifications.NotifyAsync(
            typeCode,
            $"{message} Mã lô: {details.LotCode}.",
            areaId: assignment.FarmingAreaId,
            tokens: new Dictionary<string, string?>
            {
                ["lotCode"] = details.LotCode,
                ["assignmentId"] = assignment.Id.ToString()
            },
            ct: CancellationToken.None,
            recipientUserIds: [assignment.InspectorUserId]);
    }
    catch (Exception exception)
    {
        // Assignment is already committed; a notification outage must not
        // make the Manager retry and create a second workflow mutation.
        _logger?.LogError(
            exception,
            "Failed to notify Staff {InspectorUserId} about crab lot " +
                "inspection assignment {AssignmentId}.",
            assignment.InspectorUserId,
            assignment.Id);
    }
}

/// <summary>
/// Executes Staff inspection reassignment inside
/// a serializable mutation transaction.
///
/// The assignment identity, responsible Manager,
/// and historical report content remain unchanged.
/// </summary>
private async Task<ApiResponse<CrabLotInspectionDetailDto>>
    ReassignStaffInspectionCoreAsync(
        Guid crabLotId,
        ValidatedReassignCrabLotInspectionRequest request,
        CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    var authorization =
        await _authorizationGuard.RequireResponsibleManagerAsync(
            crabLotId,
            ct);

    var managerContext = authorization.LotContext;
    var assignment = authorization.Assignment;

    var manager = managerContext.Manager;
    var lot = managerContext.Lot;

    EnsurePendingInspectionLot(lot);

    EnsureActiveStaffInspectionAssignment(
        assignment);

    EnsureExpectedAssignmentVersion(
        assignment,
        request.ExpectedAssignmentVersion);

    await EnsureNoExistingCrabsAsync(
        lot.Id,
        ct);

    var reports =
        await LoadInspectionReportsAsync(
            assignment.Id,
            ct);

    var latestReport = reports.FirstOrDefault();

    EnsureInspectionReassignmentAllowed(
        latestReport);

    var eligibleStaff =
        await _authorizationGuard.RequireEligibleStaffAsync(
            managerContext,
            request.StaffUserId,
            ct);

    // An identical request does not create a new mutation.
    //
    // Eligibility, workflow state, report state and expected
    // version have already been validated.
    if (assignment.InspectorUserId ==
            eligibleStaff.Staff.Id &&
        assignment.FarmingAreaId ==
            eligibleStaff.FarmingAreaId &&
        string.Equals(
            assignment.Notes,
            request.Notes,
            StringComparison.Ordinal))
    {
        var unchangedResponse =
            MapInspectionDetail(
                lot,
                assignment,
                reports);

        return ApiResponse<CrabLotInspectionDetailDto>.Ok(
            unchangedResponse,
            "The inspection already has the requested assignment.");
    }

    var previousInspectorId =
        assignment.InspectorUserId;

    var previousFarmingAreaId =
        assignment.FarmingAreaId;

    var previousAssignmentVersion =
        assignment.ConcurrencyVersion;

    var now = DateTime.UtcNow;

    EnsureInspectionLotVersionCanAdvance(lot);

    if (assignment.ConcurrencyVersion == long.MaxValue)
    {
        throw AppException.Conflict(
            "The inspection assignment version cannot be advanced.");
    }

    ct.ThrowIfCancellationRequested();

    try
    {
        assignment.ReassignStaff(
            responsibleManagerUserId: manager.Id,
            replacementStaffUserId: eligibleStaff.Staff.Id,
            replacementFarmingAreaId:
                eligibleStaff.FarmingAreaId,
            reassignedAt: now,
            latestReport: latestReport,
            notes: request.Notes);
    }
    catch (InvalidOperationException ex)
    {
        throw AppException.Conflict(ex.Message);
    }
    catch (ArgumentException ex)
    {
        throw AppException.Conflict(ex.Message);
    }

    _uow.CrabLotInspectionAssignments.Update(
        assignment);

    MarkInspectionLotMutation(
        lot,
        now);

    await ConfigAudit.WriteAsync(
        _uow,
        manager.Id,
        "ReassignCrabLotInspection",
        "CrabLot",
        lot.Id,
        $"AssignmentId={assignment.Id}; " +
        $"ManagerId={manager.Id}; " +
        $"PreviousInspectorId={previousInspectorId}; " +
        $"NewInspectorId={assignment.InspectorUserId}; " +
        $"PreviousAreaId={previousFarmingAreaId}; " +
        $"NewAreaId={assignment.FarmingAreaId}; " +
        $"AssignmentVersion={previousAssignmentVersion}" +
        $"->{assignment.ConcurrencyVersion}; " +
        $"LatestReportId={latestReport?.Id}",
        ct);

    ct.ThrowIfCancellationRequested();

    await _uow.SaveChangesAsync(ct);

    ct.ThrowIfCancellationRequested();

    var response = MapInspectionDetail(
        lot,
        assignment,
        reports);

    return ApiResponse<CrabLotInspectionDetailDto>.Ok(
        response,
        "The crab lot inspection has been reassigned successfully.");
}

/// <summary>
/// Requires a pending, open, unstocked lot with valid
/// declared inbound quantity information.
///
/// Both possible inspection acceptance outcomes must
/// remain structurally available.
/// </summary>
private static void EnsurePendingInspectionLot(
    CrabLot lot)
{
    EnsureLotEligibility(
        lot,
        CrabLotStatuses.PendingStocking);

    EnsureLotEligibility(
        lot,
        CrabLotStatuses.Cancelled);
}

/// <summary>
/// Requires an active delegated Staff inspection assignment.
/// </summary>
private static void EnsureActiveStaffInspectionAssignment(
    CrabLotInspectionAssignment assignment)
{
    if (assignment.InspectionMode !=
        CrabLotInspectionMode.StaffInspection)
    {
        throw AppException.Conflict(
            "This operation requires a Staff inspection assignment.");
    }

    if (assignment.Status !=
        CrabLotInspectionAssignmentStatus.Assigned)
    {
        throw AppException.Conflict(
            "The inspection assignment has already been completed.");
    }
}

/// <summary>
/// Rejects requests based on a stale inspection assignment.
/// </summary>
private static void EnsureExpectedAssignmentVersion(
    CrabLotInspectionAssignment assignment,
    long expectedVersion)
{
    if (assignment.ConcurrencyVersion !=
        expectedVersion)
    {
        throw AppException.Conflict(
            "The inspection assignment has changed. " +
            "Reload the current assignment before trying again.");
    }
}

/// <summary>
/// Allows reassignment only before the first report
/// or after the latest report requires corrections.
/// </summary>
private static void EnsureInspectionReassignmentAllowed(
    CrabLotInspectionReport? latestReport)
{
    if (latestReport is null)
    {
        return;
    }

    if (latestReport.Status !=
        CrabLotInspectionReportStatus.ChangesRequested)
    {
        throw AppException.Conflict(
            "Inspection reassignment is not allowed " +
            "while a report awaits review or has been accepted.");
    }
}

/// <summary>
/// Ensures the lot concurrency version can be advanced
/// without overflowing its unsigned integer range.
/// </summary>
private static void EnsureInspectionLotVersionCanAdvance(
    CrabLot lot)
{
    ArgumentNullException.ThrowIfNull(lot);

    if (lot.ConcurrencyVersion == uint.MaxValue)
    {
        throw AppException.Conflict(
            "The crab lot concurrency version cannot be advanced.");
    }
}

/// <summary>
/// Registers an inspection-related mutation on the crab lot.
///
/// This method must not modify declared quantities,
/// workflow status, StockedAt, or ClosedAt.
///
/// The caller must persist this mutation in the same
/// transaction as its inspection changes.
/// </summary>
private void MarkInspectionLotMutation(
    CrabLot lot,
    DateTime now)
{
    EnsureInspectionLotVersionCanAdvance(lot);

    var nextVersion =
        checked(lot.ConcurrencyVersion + 1);

    lot.UpdatedAt = now;
    lot.ConcurrencyVersion = nextVersion;

    _uow.CrabLots.Update(lot);
}

/// <summary>
/// Loads the complete persisted inspection report history.
///
/// Reports are ordered by descending revision number,
/// with the latest report appearing first.
///
/// Invalid revision history must fail closed.
/// </summary>
private async Task<IReadOnlyList<CrabLotInspectionReport>>
    LoadInspectionReportsAsync(
        Guid assignmentId,
        CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    if (assignmentId == Guid.Empty)
    {
        throw AppException.Conflict(
            "The inspection assignment identifier is invalid.");
    }

    var reports =
        (await _uow.CrabLotInspectionReports.FindAsync(
            report =>
                report.InspectionAssignmentId ==
                    assignmentId,
            ct))
        .OrderByDescending(report => report.RevisionNumber)
        .ToList();

    if (reports.Any(report =>
            report.Id == Guid.Empty ||
            report.InspectionAssignmentId != assignmentId ||
            report.RevisionNumber < 1 ||
            report.ConcurrencyVersion < 0L))
    {
        throw AppException.Conflict(
            "The inspection contains invalid report history.");
    }

    if (reports.Count == 0)
    {
        return reports.AsReadOnly();
    }

    if (reports.Select(report => report.Id)
            .Distinct()
            .Count() != reports.Count)
    {
        throw AppException.Conflict(
            "The inspection contains duplicate report identities.");
    }

    // Validate the complete revision sequence.
    // A valid history must contain revisions 1 through N
    // without duplicates or gaps.
    for (var index = 0;
         index < reports.Count;
         index++)
    {
        var report = reports[index];

        var expectedRevision =
            reports.Count - index;

        if (report.RevisionNumber !=
            expectedRevision)
        {
            throw AppException.Conflict(
                "The inspection report revision history " +
                "contains duplicate or missing revisions.");
        }

        if (report.Status is not (
            CrabLotInspectionReportStatus.Submitted or
            CrabLotInspectionReportStatus.Accepted or
            CrabLotInspectionReportStatus.ChangesRequested))
        {
            throw AppException.Conflict(
                "The inspection contains an unsupported report status.");
        }

        // All non-latest revisions must represent
        // historical correction requests.
        if (index > 0 &&
            report.Status !=
                CrabLotInspectionReportStatus.ChangesRequested)
        {
            throw AppException.Conflict(
                "The inspection contains conflicting historical report states.");
        }
    }

    return reports.AsReadOnly();
}

/// <summary>
/// Maps the persisted inspection assignment to its
/// public response contract.
/// </summary>
private static CrabLotInspectionAssignmentDto
    MapInspectionAssignment(
        CrabLotInspectionAssignment assignment)
{
    return new CrabLotInspectionAssignmentDto(
        Id: assignment.Id,
        CrabLotId: assignment.CrabLotId,
        FarmingAreaId: assignment.FarmingAreaId,
        ResponsibleManagerId:
            assignment.AssignedByUserId,
        InspectorUserId:
            assignment.InspectorUserId,
        InspectionMode:
            assignment.InspectionMode.ToString(),
        Status:
            assignment.Status.ToString(),
        AssignedAt:
            assignment.AssignedAt,
        Notes:
            assignment.Notes,
        ConcurrencyVersion:
            assignment.ConcurrencyVersion,
        CreatedAt:
            assignment.CreatedAt,
        UpdatedAt:
            assignment.UpdatedAt);
}


/// <summary>
/// Maps one immutable report revision.
///
/// The caller must establish permission to expose
/// the report content and its evidence URLs.
/// </summary>
private static CrabLotInspectionReportDto
    MapInspectionReport(
        CrabLotInspectionReport report,
        bool includeEvidenceUrls)
{
    IReadOnlyList<string> evidenceUrls =
        includeEvidenceUrls
            ? JsonStringList.Parse(
                    report.EvidenceUrlsJson)
                .ToArray()
            : Array.Empty<string>();

    return new CrabLotInspectionReportDto(
        Id: report.Id,
        InspectionAssignmentId:
            report.InspectionAssignmentId,
        InspectorUserId:
            report.InspectorUserId,
        RevisionNumber:
            report.RevisionNumber,
        DeclaredQuantity:
            report.DeclaredQuantity,
        DeclaredDeadOnArrival:
            report.DeclaredDeadOnArrival,
        ActualQuantity:
            report.ActualQuantity,
        ActualDeadOnArrival:
            report.ActualDeadOnArrival,
        ActualLiveQuantity:
            report.ActualLiveQuantity,
        Result:
            report.Result.ToString(),
        ConditionNotes:
            string.IsNullOrWhiteSpace(
                report.ConditionNotes)
                ? null
                : report.ConditionNotes,
        RejectionReason:
            report.RejectionReason,
        EvidenceUrls:
            evidenceUrls,
        Status:
            report.Status.ToString(),
        InspectedAt:
            report.InspectedAt,
        SubmittedAt:
            report.SubmittedAt,
        ReviewedByUserId:
            report.ReviewedByUserId,
        ReviewedAt:
            report.ReviewedAt,
        ReviewNotes:
            report.ReviewNotes,
        ConcurrencyVersion:
            report.ConcurrencyVersion,
        CreatedAt:
            report.CreatedAt,
        UpdatedAt:
            report.UpdatedAt,
        HealthyQuantity: report.HealthyQuantity,
        WeakQuantity: report.WeakQuantity,
        InjuredQuantity: report.InjuredQuantity,
        AcceptedQuantity: report.AcceptedQuantity);
}


/// <summary>
/// Maps inspection workflow details for an authorized caller.
///
/// The default response excludes evidence URLs.
///
/// Before supplying report history, the caller must ensure
/// that every included report is visible to the current actor.
/// </summary>
private static CrabLotInspectionDetailDto
    MapInspectionDetail(
        CrabLot lot,
        CrabLotInspectionAssignment? assignment,
        IReadOnlyList<CrabLotInspectionReport> reports,
        bool includeEvidenceUrls = false)
{
    ArgumentNullException.ThrowIfNull(lot);
    ArgumentNullException.ThrowIfNull(reports);

    if (assignment is null &&
        reports.Count > 0)
    {
        throw AppException.Conflict(
            "Inspection reports cannot exist without an assignment.");
    }

    if (assignment is not null &&
        assignment.CrabLotId != lot.Id)
    {
        throw AppException.Conflict(
            "The inspection assignment does not belong to the crab lot.");
    }

    if (assignment is not null &&
        reports.Any(report =>
            report.InspectionAssignmentId != assignment.Id))
    {
        throw AppException.Conflict(
            "The inspection response contains unrelated reports.");
    }

    var reportDtos = reports
        .OrderByDescending(report =>
            report.RevisionNumber)
        .Select(report =>
            MapInspectionReport(
                report,
                includeEvidenceUrls))
        .ToArray();

    return new CrabLotInspectionDetailDto(
        CrabLotId: lot.Id,
        LotCode: lot.LotCode,
        CrabLotStatus: lot.Status,
        DeclaredQuantity: lot.Quantity,
        DeclaredDeadOnArrival: lot.DeadOnArrival,
        Assignment:
            assignment is null
                ? null
                : MapInspectionAssignment(assignment),
        LatestReport:
            reportDtos.FirstOrDefault(),
        Reports:
            reportDtos,
        CrabLotConcurrencyVersion:
            lot.ConcurrencyVersion);
}
}
