using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotInspectionService
{
    /// <summary>
    /// Submits a new report revision for an authorized
    /// delegated Staff inspection.
    ///
    /// The report remains Submitted until reviewed
    /// by the responsible Manager.
    /// </summary>
    public async Task<ApiResponse<CrabLotInspectionDetailDto>>
        SubmitInspectionReportAsync(
            Guid crabLotId,
            SubmitCrabLotInspectionReportRequest request,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var validatedRequest =
            CrabLotInspectionRequestValidator
                .ValidateStaffSubmissionRequest(
                    crabLotId,
                    request);

        try
        {
            var response = await _uow.ExecuteSerializableAsync(
                transactionCt =>
                    SubmitInspectionReportCoreAsync(
                        crabLotId,
                        validatedRequest,
                        transactionCt),
                ct);

            if (response.Success && response.Data is not null)
            {
                await NotifyManagerInspectionReportSubmittedAsync(response.Data);
            }

            return response;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "The inspection report submission conflicted " +
                "with another operation. Reload the current " +
                "inspection state before submitting again.");
        }
    }

    /// <summary>
/// Executes Staff inspection report submission inside
/// a serializable mutation transaction.
///
/// Current authorization, assignment concurrency,
/// persisted revision history, evidence authorization,
/// report creation, and audit persistence are evaluated
/// within the same transaction.
/// </summary>
private async Task<ApiResponse<CrabLotInspectionDetailDto>>
    SubmitInspectionReportCoreAsync(
        Guid crabLotId,
        ValidatedSubmitCrabLotInspectionReportRequest request,
        CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    // Resolve the actual authenticated Staff account,
    // current membership, responsible Manager,
    // and complete persisted lot scope.
    var authorization =
        await _authorizationGuard.RequireAssignedStaffAsync(
            crabLotId,
            ct);

    var staff = authorization.Staff;
    var lot = authorization.Lot;
    await EnsureInspectionBoxLimitAsync(request.ActualQuantity, authorization.FarmingAreaIds, ct);
    var assignment = authorization.Assignment;

    // Submission is only available for a pending,
    // open, and unstocked crab lot.
    EnsurePendingInspectionLot(lot);

    EnsureActiveStaffInspectionAssignment(
        assignment);

    // Compare the expected version inside the transaction.
    EnsureExpectedAssignmentVersion(
        assignment,
        request.ExpectedAssignmentVersion);

    // Preserve protection against conflicting
    // legacy registration activity.
    await EnsureNoExistingCrabsAsync(
        lot.Id,
        ct);

    // Resolve actual persisted report history.
    // Never trust a client-supplied report as the latest revision.
    var reports =
        await LoadInspectionReportsAsync(
            assignment.Id,
            ct);

    var latestReport =
        reports.FirstOrDefault();

    EnsureStaffSubmissionRevisionAllowed(
        latestReport,
        request.PreviousReportId);

    // Resolve only authorized, registered evidence.
    var authorizedEvidenceUrls =
        await ResolveStaffSubmissionEvidenceUrlsAsync(
            authorization,
            request.EvidenceUrls,
            ct);

    EnsureInspectionLotVersionCanAdvance(lot);

    if (assignment.ConcurrencyVersion ==
        long.MaxValue)
    {
        throw AppException.Conflict(
            "The inspection assignment version cannot be advanced.");
    }

    if (latestReport?.RevisionNumber ==
        int.MaxValue)
    {
        throw AppException.Conflict(
            "The inspection report revision cannot be advanced.");
    }

    // Use one UTC timestamp for the report,
    // assignment mutation and lot mutation.
    var now = DateTime.UtcNow;

    CrabLotInspectionReport report;

    try
    {
        report =
            CrabLotInspectionReport
                .CreateSubmittedStaffInspection(
                    lot: lot,

                    assignment: assignment,

                    inspectorUserId: staff.Id,

                    actualQuantity:
                        request.ActualQuantity,

                    actualDeadOnArrival:
                        request.ActualDeadOnArrival,

                    result:
                        request.Result,

                    submittedAt: now,

                    latestReport:
                        latestReport,

                    conditionNotes:
                        request.ConditionNotes,

                    rejectionReason:
                        request.RejectionReason,

                    authorizedEvidenceUrls:
                        authorizedEvidenceUrls);
    }
    catch (InvalidOperationException ex)
    {
        throw AppException.Conflict(ex.Message);
    }
    catch (ArgumentException ex)
    {
        throw AppException.BadRequest(ex.Message);
    }

    ct.ThrowIfCancellationRequested();

    var previousAssignmentVersion =
        assignment.ConcurrencyVersion;

    var previousLotVersion =
        lot.ConcurrencyVersion;

    // Register the report against the current assignment.
    // Assignment status remains Assigned.
    try
    {
        assignment.RegisterReportSubmission(
            report,
            now);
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

    // Insert a new immutable report revision.
    // Never update the content of the previous report.
    await _uow.CrabLotInspectionReports.AddAsync(
        report,
        ct);

    // Participate in lot concurrency without
    // modifying its workflow status or inbound quantities.
    MarkInspectionLotMutation(
        lot,
        now);

    await ConfigAudit.WriteAsync(
        _uow,
        staff.Id,
        "SubmitCrabLotInspectionReport",
        "CrabLot",
        lot.Id,
        $"AssignmentId={assignment.Id}; " +
        $"ReportId={report.Id}; " +
        $"Revision={report.RevisionNumber}; " +
        $"PreviousReportId={latestReport?.Id}; " +
        $"InspectorId={staff.Id}; " +
        $"ManagerId={assignment.AssignedByUserId}; " +
        $"FarmingAreaId={assignment.FarmingAreaId}; " +
        $"Result={report.Result}; " +
        $"ActualQuantity={report.ActualQuantity}; " +
        $"ActualDOA={report.ActualDeadOnArrival}; " +
        $"AssignmentVersion={previousAssignmentVersion}" +
        $"->{assignment.ConcurrencyVersion}; " +
        $"LotVersion={previousLotVersion}" +
        $"->{lot.ConcurrencyVersion}",
        ct);

    ct.ThrowIfCancellationRequested();

    // Persist report creation, assignment version,
    // lot version, and audit record atomically.
    await _uow.SaveChangesAsync(ct);

    ct.ThrowIfCancellationRequested();

    // Return the newly submitted report only.
    // Historical report visibility will be handled by
    // the dedicated scoped read operations.
    var response =
        MapInspectionDetail(
            lot,
            assignment,
            new[] { report },
            includeEvidenceUrls: false);

    return ApiResponse<CrabLotInspectionDetailDto>.Ok(
        response,
        report.RevisionNumber == 1
            ? "The inspection report has been submitted successfully."
            : "The corrected inspection report has been submitted successfully.");
}

/// <summary>
/// Sends an in-app notification to the responsible Manager
/// after the report submission has been committed.
/// </summary>
private async Task NotifyManagerInspectionReportSubmittedAsync(
    CrabLotInspectionDetailDto details)
{
    var assignment = details.Assignment;
    if (_notifications is null
        || assignment is null
        || assignment.ResponsibleManagerId == Guid.Empty)
    {
        return;
    }

    try
    {
        await _notifications.NotifyAsync(
            NotificationTypeCodes.CrabLotInspectionReportSubmitted,
            $"Nhân viên đã gửi báo cáo kiểm tra lô cua. " +
                $"Mã lô: {details.LotCode}; " +
                $"LotId: {details.CrabLotId}; " +
                $"AreaId: {assignment.FarmingAreaId}.",
            areaId: assignment.FarmingAreaId,
            tokens: new Dictionary<string, string?>
            {
                ["lotCode"] = details.LotCode,
                ["lotId"] = details.CrabLotId.ToString(),
                ["areaId"] = assignment.FarmingAreaId?.ToString(),
                ["assignmentId"] = assignment.Id.ToString(),
                ["revisionNumber"] = details.LatestReport?.RevisionNumber.ToString()
            },
            ct: CancellationToken.None,
            recipientUserIds: [assignment.ResponsibleManagerId]);
    }
    catch (Exception exception)
    {
        // The report is already committed. A notification outage must not
        // make Staff retry and create a duplicate report revision.
        _logger?.LogError(
            exception,
            "Failed to notify Manager {ManagerUserId} about submitted " +
                "crab lot inspection report {ReportId}.",
            assignment.ResponsibleManagerId,
            details.LatestReport?.Id);
    }
}

/// <summary>
/// Validates that the requested submission targets
/// the actual current inspection revision state.
///
/// The first submission requires no previous report.
///
/// A corrected submission must explicitly reference
/// the latest persisted ChangesRequested report.
/// </summary>
private static void EnsureStaffSubmissionRevisionAllowed(
    CrabLotInspectionReport? latestReport,
    Guid? previousReportId)
{
    if (latestReport is null)
    {
        if (previousReportId.HasValue)
        {
            throw AppException.BadRequest(
                "The first inspection report must not reference a previous report.");
        }

        return;
    }

    if (latestReport.Status ==
        CrabLotInspectionReportStatus.Submitted)
    {
        throw AppException.Conflict(
            "An inspection report is already awaiting Manager review.");
    }

    if (latestReport.Status ==
        CrabLotInspectionReportStatus.Accepted)
    {
        throw AppException.Conflict(
            "The inspection report has already been accepted.");
    }

    if (latestReport.Status !=
        CrabLotInspectionReportStatus.ChangesRequested)
    {
        throw AppException.Conflict(
            "The latest inspection report does not permit a corrected submission.");
    }

    if (!previousReportId.HasValue)
    {
        throw AppException.Conflict(
            "The corrected submission must reference the latest report requiring changes.");
    }

    if (previousReportId.Value != latestReport.Id)
    {
        throw AppException.Conflict(
            "The referenced inspection report is no longer the latest revision. " +
            "Reload the current inspection state before submitting corrections.");
    }

    if (latestReport.RevisionNumber < 1 ||
        !latestReport.ReviewedAt.HasValue ||
        !latestReport.ReviewedByUserId.HasValue ||
        latestReport.ReviewedByUserId.Value ==
            Guid.Empty)
    {
        throw AppException.Conflict(
            "The previous inspection report contains invalid correction metadata.");
    }
}

/// <summary>
/// Authorizes registered lot-level evidence for a specific
/// delegated Staff inspection task.
///
/// Evidence access is limited to the authorized inspection
/// context and must not expand general farming area
/// or media management permissions.
///
/// This method does not fetch external resources,
/// create media assets, or modify evidence registration.
/// </summary>
private async Task<IReadOnlyList<string>>
    ResolveStaffSubmissionEvidenceUrlsAsync(
        AuthorizedCrabLotInspectionStaffContext authorization,
        IReadOnlyList<string> requestedUrls,
        CancellationToken ct)
{
    ArgumentNullException.ThrowIfNull(authorization);
    ArgumentNullException.ThrowIfNull(requestedUrls);

    ct.ThrowIfCancellationRequested();

    if (requestedUrls.Count == 0)
    {
        return Array.Empty<string>();
    }

    var lot = authorization.Lot;
    var assignment = authorization.Assignment;
    var staff = authorization.Staff;

    if (assignment.CrabLotId != lot.Id ||
        assignment.InspectorUserId != staff.Id ||
        assignment.InspectionMode !=
            CrabLotInspectionMode.StaffInspection ||
        assignment.Status !=
            CrabLotInspectionAssignmentStatus.Assigned ||
        assignment.FarmingAreaId !=
            authorization.Membership.FarmingAreaId ||
        assignment.AssignedByUserId !=
            authorization.ResponsibleManager.Id)
    {
        throw AppException.Forbidden(
            "The current Staff inspection context does not authorize evidence submission.");
    }

    // Reuse the existing canonical lot-evidence validation.
    //
    // Access is authorized only for this inspection task.
    // The resolver must not be exposed as a general
    // Staff media-access operation.
    return await ResolveAuthorizedEvidenceUrlsAsync(
        lot,
        requestedUrls,
        ct);
}

/// <summary>
/// Reviews the latest submitted Staff inspection report.
///
/// Only the responsible Manager may accept the report
/// or request corrections.
///
/// All review mutations must participate in the existing
/// serializable transaction protection.
/// </summary>
public async Task<ApiResponse<CrabLotInspectionDetailDto>>
    ReviewInspectionReportAsync(
        Guid crabLotId,
        Guid reportId,
        ReviewCrabLotInspectionReportRequest request,
        CancellationToken ct = default)
{
    ct.ThrowIfCancellationRequested();

    var validatedRequest =
        CrabLotInspectionRequestValidator
            .ValidateStaffReviewRequest(
                crabLotId,
                reportId,
                request);

    try
    {
        var response = await _uow.ExecuteSerializableAsync(
            transactionCt =>
                ReviewInspectionReportCoreAsync(
                    crabLotId,
                    reportId,
                    validatedRequest,
                    transactionCt),
            ct);

        if (response.Success &&
            validatedRequest.Action == CrabLotInspectionReviewAction.RequestChanges &&
            response.Data is not null)
        {
            await NotifyStaffInspectionReportRejectedAsync(response.Data);
        }

        return response;
    }
    catch (DbUpdateConcurrencyException)
    {
        throw AppException.Conflict(
            "The inspection report review conflicted " +
            "with another operation. Reload the current " +
            "inspection state before reviewing again.");
    }
}

/// <summary>
/// Executes Manager review within a serializable transaction.
///
/// The latest report is resolved from persisted revision history.
///
/// Report review, assignment mutation, crab lot mutation,
/// and audit persistence must succeed or fail together.
/// </summary>
private async Task<ApiResponse<CrabLotInspectionDetailDto>>
    ReviewInspectionReportCoreAsync(
        Guid crabLotId,
        Guid reportId,
        ValidatedReviewCrabLotInspectionReportRequest request,
        CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    // Authorize only the original responsible Manager,
    // subject to current account and whole-lot authorization.
    var authorization =
        await _authorizationGuard.RequireResponsibleManagerAsync(
            crabLotId,
            ct);

    var manager =
        authorization.LotContext.Manager;

    var lot =
        authorization.LotContext.Lot;

    var assignment =
        authorization.Assignment;

    EnsurePendingInspectionLot(lot);

    EnsureActiveStaffInspectionAssignment(
        assignment);

    // Preserve existing protection against legacy registration.
    await EnsureNoExistingCrabsAsync(
        lot.Id,
        ct);

    // Resolve the actual persisted revision history.
    var reports =
        await LoadInspectionReportsAsync(
            assignment.Id,
            ct);

    var report =
        RequireLatestSubmittedReviewReport(
            assignment,
            reports,
            reportId,
            request.ExpectedReportVersion);

    EnsureInspectionLotVersionCanAdvance(lot);

    EnsureInspectionReviewVersionsCanAdvance(
        assignment,
        report);

    // Resolve the intended lot outcome before mutating anything.
    var previousLotStatus = lot.Status;

    var nextLotStatus =
        ResolveReviewLotStatus(
            lot,
            report,
            request.Action);

    var previousReportStatus =
        report.Status;

    var previousReportVersion =
        report.ConcurrencyVersion;

    var previousAssignmentStatus =
        assignment.Status;

    var previousAssignmentVersion =
        assignment.ConcurrencyVersion;

    var previousLotVersion =
        lot.ConcurrencyVersion;

    // Validate the existing evidence references without
    // modifying submitted report content.
    //
    // The responsible Manager has already been authorized
    // over the complete lot scope.
    await ResolvePersistedReviewEvidenceAsync(
        lot,
        report,
        ct);

    ct.ThrowIfCancellationRequested();

    // Use one server-generated UTC timestamp for all
    // mutations belonging to this review operation.
    var now = DateTime.UtcNow;

    ApplyStaffInspectionReview(
        lot,
        assignment,
        report,
        manager.Id,
        request,
        nextLotStatus,
        now);

    _uow.CrabLotInspectionReports.Update(
        report);

    _uow.CrabLotInspectionAssignments.Update(
        assignment);

    // Advance the lot version exactly once for either action.
    MarkInspectionLotMutation(
        lot,
        now);

    var auditAction =
        request.Action ==
            CrabLotInspectionReviewAction.Accept
            ? "AcceptCrabLotInspectionReport"
            : "RejectCrabLotInspectionReport";

    await ConfigAudit.WriteAsync(
        _uow,
        manager.Id,
        auditAction,
        "CrabLot",
        lot.Id,
        $"AssignmentId={assignment.Id}; " +
        $"ReportId={report.Id}; " +
        $"Revision={report.RevisionNumber}; " +
        $"ManagerId={manager.Id}; " +
        $"InspectorId={report.InspectorUserId}; " +
        $"FarmingAreaId={assignment.FarmingAreaId}; " +
        $"Action={request.Action}; " +
        $"Result={report.Result}; " +
        $"DeclaredQuantity={report.DeclaredQuantity}; " +
        $"DeclaredDOA={report.DeclaredDeadOnArrival}; " +
        $"ActualQuantity={report.ActualQuantity}; " +
        $"ActualDOA={report.ActualDeadOnArrival}; " +
        $"ActualLiveQuantity={report.ActualLiveQuantity}; " +
        $"ReportStatus={previousReportStatus}->{report.Status}; " +
        $"AssignmentStatus={previousAssignmentStatus}->{assignment.Status}; " +
        $"LotStatus={previousLotStatus}->{lot.Status}; " +
        $"ReportVersion={previousReportVersion}" +
        $"->{report.ConcurrencyVersion}; " +
        $"AssignmentVersion={previousAssignmentVersion}" +
        $"->{assignment.ConcurrencyVersion}; " +
        $"LotVersion={previousLotVersion}" +
        $"->{lot.ConcurrencyVersion}",
        ct);

    ct.ThrowIfCancellationRequested();

    // Persist all domain mutations and the audit record
    // through the same unit of work.
    await _uow.SaveChangesAsync(ct);

    ct.ThrowIfCancellationRequested();

    // The responsible Manager may see the inspection history.
    // Evidence URLs remain excluded from this response until
    // actor-specific media visibility is finalized.
    var response =
        MapInspectionDetail(
            lot,
            assignment,
            reports,
            includeEvidenceUrls: false);

    var message =
        request.Action ==
            CrabLotInspectionReviewAction.Accept
            ? "The crab lot inspection report has been accepted."
            : "The inspection report has been rejected. The Manager will inspect the lot directly.";

    return ApiResponse<CrabLotInspectionDetailDto>.Ok(
        response,
        message);
}

/// <summary>
/// Notifies the assigned Staff after the Manager's rejection is committed.
/// Notification delivery failure must not undo or repeat the review.
/// </summary>
private async Task NotifyStaffInspectionReportRejectedAsync(
    CrabLotInspectionDetailDto details)
{
    var assignment = details.Assignment;
    var report = details.LatestReport;
    if (_notifications is null || assignment is null || report is null ||
        assignment.InspectorUserId == Guid.Empty)
    {
        return;
    }

    try
    {
        await _notifications.NotifyAsync(
            NotificationTypeCodes.CrabLotInspectionReportRejected,
            $"Báo cáo kiểm tra lô cua {details.LotCode} đã bị quản lý từ chối. " +
                "Quản lý sẽ thực hiện kiểm tra trực tiếp.",
            areaId: assignment.FarmingAreaId,
            tokens: new Dictionary<string, string?>
            {
                ["lotCode"] = details.LotCode,
                ["lotId"] = details.CrabLotId.ToString(),
                ["assignmentId"] = assignment.Id.ToString(),
                ["reportId"] = report.Id.ToString(),
                ["targetType"] = "crab_lot_inspection_rejected",
                ["targetId"] = details.CrabLotId.ToString(),
                ["revisionNumber"] = report.RevisionNumber.ToString()
            },
            ct: CancellationToken.None,
            recipientUserIds: [assignment.InspectorUserId]);
    }
    catch (Exception exception)
    {
        _logger?.LogError(
            exception,
            "Failed to notify Staff {InspectorUserId} about rejected " +
                "crab lot inspection report {ReportId}.",
            assignment.InspectorUserId,
            report.Id);
    }
}

/// <summary>
/// Requires the requested report to be the actual latest
/// submitted revision of the authorized inspection assignment.
///
/// Historical revisions must never be reviewed again.
/// </summary>
private static CrabLotInspectionReport
    RequireLatestSubmittedReviewReport(
        CrabLotInspectionAssignment assignment,
        IReadOnlyList<CrabLotInspectionReport> reports,
        Guid reportId,
        long expectedReportVersion)
{
    if (reportId == Guid.Empty)
    {
        throw AppException.BadRequest(
            "Inspection report identifier is required.");
    }

    var requestedReport =
        reports.SingleOrDefault(
            report => report.Id == reportId);

    if (requestedReport is null)
    {
        // Do not query unrelated assignments or reveal
        // whether the report belongs to another crab lot.
        throw AppException.NotFound(
            "CrabLotInspectionReport");
    }

    var latestReport =
        reports.FirstOrDefault();

    if (latestReport is null ||
        latestReport.Id != requestedReport.Id)
    {
        throw AppException.Conflict(
            "Only the latest inspection report revision may be reviewed.");
    }

    if (requestedReport.InspectionAssignmentId !=
        assignment.Id)
    {
        throw AppException.Conflict(
            "The inspection report does not belong to the current assignment.");
    }

    if (requestedReport.Status !=
        CrabLotInspectionReportStatus.Submitted)
    {
        throw AppException.Conflict(
            "Only submitted inspection reports may be reviewed.");
    }

    if (requestedReport.InspectorUserId == Guid.Empty ||
        requestedReport.InspectorUserId !=
            assignment.InspectorUserId)
    {
        throw AppException.Conflict(
            "The submitted report does not match the current inspection assignment.");
    }

    if (requestedReport.ConcurrencyVersion !=
        expectedReportVersion)
    {
        throw AppException.Conflict(
            "The inspection report has changed. " +
            "Reload the latest report before reviewing again.");
    }

    return requestedReport;
}

/// <summary>
/// Ensures both inspection concurrency versions
/// can be advanced by the review operation.
/// </summary>
private static void EnsureInspectionReviewVersionsCanAdvance(
    CrabLotInspectionAssignment assignment,
    CrabLotInspectionReport report)
{
    if (assignment.ConcurrencyVersion < 0L ||
        assignment.ConcurrencyVersion == long.MaxValue)
    {
        throw AppException.Conflict(
            "The inspection assignment version is invalid " +
            "or cannot be advanced.");
    }

    if (report.ConcurrencyVersion < 0L ||
        report.ConcurrencyVersion == long.MaxValue)
    {
        throw AppException.Conflict(
            "The inspection report version is invalid " +
            "or cannot be advanced.");
    }
}

/// <summary>
/// Resolves the lot status associated with the requested
/// inspection review action.
///
/// RequestChanges preserves Pending.
/// Accept applies the canonical inspection result transition.
/// </summary>
private static string ResolveReviewLotStatus(
    CrabLot lot,
    CrabLotInspectionReport report,
    CrabLotInspectionReviewAction action)
{
    if (report.Result is not (
        CrabLotInspectionResult.Good or
        CrabLotInspectionResult.Bad))
    {
        throw AppException.Conflict(
            "The submitted inspection report contains an invalid result.");
    }

    switch (action)
    {
        case CrabLotInspectionReviewAction.RequestChanges:

            EnsurePendingInspectionLot(lot);

            return CrabLotStatuses.Pending;

        case CrabLotInspectionReviewAction.Accept:

            var nextStatus =
                ResolveNextStatus(report.Result);

            EnsureLotEligibility(
                lot,
                nextStatus);

            return nextStatus;

        default:

            throw AppException.BadRequest(
                "Unsupported inspection review action.");
    }
}

/// <summary>
/// Validates the persisted inspection evidence references
/// against the existing registered lot evidence.
///
/// This method never modifies report content, fetches
/// external resources, or grants new media permissions.
/// </summary>
private async Task ResolvePersistedReviewEvidenceAsync(
    CrabLot lot,
    CrabLotInspectionReport report,
    CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    if (string.IsNullOrWhiteSpace(
            report.EvidenceUrlsJson))
    {
        throw AppException.Conflict(
            "The inspection report contains invalid persisted evidence.");
    }

    string[]? evidenceUrls;

    try
    {
        evidenceUrls =
            System.Text.Json.JsonSerializer
                .Deserialize<string[]>(
                    report.EvidenceUrlsJson);
    }
    catch (System.Text.Json.JsonException)
    {
        throw AppException.Conflict(
            "The inspection report contains invalid persisted evidence.");
    }

    if (evidenceUrls is null ||
        evidenceUrls.Length >
            CrabLotInspectionRequestValidator.MaxEvidenceCount)
    {
        throw AppException.Conflict(
            "The inspection report contains invalid persisted evidence.");
    }

    if (evidenceUrls.Any(url =>
            string.IsNullOrWhiteSpace(url) ||
            url.Length >
                CrabLotInspectionRequestValidator.MaxEvidenceUrlLength))
    {
        throw AppException.Conflict(
            "The inspection report contains invalid evidence references.");
    }

    if (evidenceUrls
            .Distinct(StringComparer.Ordinal)
            .Count() != evidenceUrls.Length)
    {
        throw AppException.Conflict(
            "The inspection report contains duplicate evidence references.");
    }

    if (evidenceUrls.Length == 0)
    {
        return;
    }

    await ResolveAuthorizedEvidenceUrlsAsync(
        lot,
        evidenceUrls,
        ct);
}

/// <summary>
/// Applies the authorized Manager review to the domain entities.
///
/// Accept completes the inspection assignment and transitions
/// the crab lot according to the immutable report result.
///
/// RequestChanges rejects the Staff submission, completes its assignment,
/// and preserves the Pending lot for a direct Manager inspection.
///
/// The caller must persist all mutations atomically.
/// </summary>
private static void ApplyStaffInspectionReview(
    CrabLot lot,
    CrabLotInspectionAssignment assignment,
    CrabLotInspectionReport report,
    Guid responsibleManagerUserId,
    ValidatedReviewCrabLotInspectionReportRequest request,
    string nextLotStatus,
    DateTime now)
{
    try
    {
        switch (request.Action)
        {
            case CrabLotInspectionReviewAction.Accept:

                // Accept the immutable Staff inspection content.
                report.Accept(
                    lot: lot,
                    assignment: assignment,
                    responsibleManagerUserId:
                        responsibleManagerUserId,
                    reviewedAt: now,
                    reviewNotes: request.ReviewNotes);

                // Complete the assignment only after
                // the report becomes Accepted.
                assignment.CompleteStaffInspection(
                    responsibleManagerUserId:
                        responsibleManagerUserId,
                    acceptedReport: report,
                    completedAt: now);

                // Apply the canonical lot transition.
                lot.Status = nextLotStatus;

                break;

            case CrabLotInspectionReviewAction.RequestChanges:

                // Preserve the original report content.
                // Only review metadata and report status change.
                report.RequestChanges(
                    lot: lot,
                    assignment: assignment,
                    responsibleManagerUserId:
                        responsibleManagerUserId,
                    reviewedAt: now,
                    reviewNotes: request.ReviewNotes);

                // Close the Staff task. A manager direct inspection can
                // later take over this same assignment and retain history.
                assignment.RejectStaffInspectionReport(
                    responsibleManagerUserId:
                        responsibleManagerUserId,
                    rejectedReport: report,
                    rejectedAt: now);

                // The lot remains Pending.
                break;

            default:

                throw AppException.BadRequest(
                    "Unsupported inspection review action.");
        }
    }
    catch (InvalidOperationException ex)
    {
        // The exception must escape the transaction callback.
        // Never return a successful response after a partial mutation.
        throw AppException.Conflict(ex.Message);
    }
    catch (ArgumentException ex)
    {
        throw AppException.Conflict(ex.Message);
    }
}
}
