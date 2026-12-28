
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Implements inbound crab lot inspection operations.
///
/// Supports direct Farm Manager inspection and delegated
/// Staff inspection assignment, submission, review,
/// and authorized read operations.
///
/// Inspection mutations preserve the canonical WF-01
/// workflow and atomic persistence contract.
/// </summary>
public sealed partial class CrabLotInspectionService
    : ICrabLotInspectionService,
      ICrabLotStaffInspectionService
{
    private readonly IUnitOfWork _uow;
    private readonly INotificationService? _notifications;
    private readonly ILogger<CrabLotInspectionService>? _logger;

    private readonly CrabLotInspectionAuthorizationGuard
        _authorizationGuard;

    public CrabLotInspectionService(
        IUnitOfWork uow,
        ICurrentUserService currentUser,
        INotificationService? notifications = null,
        ILogger<CrabLotInspectionService>? logger = null)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        ArgumentNullException.ThrowIfNull(currentUser);

        _notifications = notifications;
        _logger = logger;

        _authorizationGuard =
            new CrabLotInspectionAuthorizationGuard(
                uow,
                currentUser);
    }

    /// <inheritdoc />
    public async Task<ApiResponse<CrabLotInspectionDto>>
        CreateDirectInspectionAsync(
            Guid crabLotId,
            CreateDirectCrabLotInspectionRequest request,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        // Validate request structure before opening a transaction.
        if (!CrabLotInspectionRequestValidator.TryValidate(
                crabLotId,
                request,
                out var validatedRequest,
                out var validationError)
            || validatedRequest is null)
        {
            throw AppException.BadRequest(
                validationError ?? "Invalid inspection request.");
        }

        if (string.IsNullOrWhiteSpace(validatedRequest.ConditionNotes) &&
            (validatedRequest.Result == CrabLotInspectionResult.Bad ||
             validatedRequest.InjuredQuantity is > 0))
        {
            throw AppException.BadRequest("Vui lòng ghi rõ thương tích hoặc lý do không đạt.");
        }

        try
        {
            // Authorization, workflow validation, and persistence
            // must participate in the same transaction.
            return await _uow.ExecuteSerializableAsync(
                transactionCt => CreateDirectInspectionCoreAsync(
                    crabLotId,
                    validatedRequest,
                    transactionCt),
                ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // UnitOfWork must complete rollback and cleanup
            // before the conflict is exposed to the caller.
            throw AppException.Conflict(
                "The crab lot inspection conflicted with another operation. " +
                "Reload the current crab lot state before submitting again.");
        }
    }

    /// <summary>
    /// Executes the complete direct inspection operation
    /// inside the caller's serializable transaction.
    /// </summary>
    private async Task<ApiResponse<CrabLotInspectionDto>>
        CreateDirectInspectionCoreAsync(
            Guid crabLotId,
            ValidatedDirectCrabLotInspectionRequest request,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Resolve the persisted Manager and the complete lot scope.
        var authorization =
            await _authorizationGuard.RequireWholeLotManagerAsync(
                crabLotId,
                ct);

        var manager = authorization.Manager;
        var lot = authorization.Lot;
        await EnsureInspectionBoxLimitAsync(request.ActualQuantity, authorization.FarmingAreaIds, ct);

        var acceptedQuantity = request.AcceptedQuantity ??
            (request.Result == CrabLotInspectionResult.Good
                ? request.ActualQuantity - request.ActualDeadOnArrival
                : 0);
        if (acceptedQuantity > 0)
        {
            var capacity = await CrabLotImportCapacity.ReadAsync(
                _uow, authorization.FarmingAreaIds, lot.Id, ct);
            var available = capacity.Sum(area => (long)area.AvailableQuantity);
            if (acceptedQuantity > available)
                throw AppException.Conflict(
                    $"Các khu đã chọn chỉ còn {available} hộp khả dụng để tiếp nhận cua.");
        }

        // Determine the canonical workflow transition.
        var nextStatus = request.AcceptedQuantity switch
        {
            > 0 => CrabLotStatuses.PendingStocking,
            0 => CrabLotStatuses.Cancelled,
            _ => ResolveNextStatus(request.Result)
        };

        EnsureLotEligibility(
            lot,
            nextStatus);

        // A rejected Staff report may be taken over by its responsible
        // Manager. Reuse that assignment so its report history stays intact.
        if (await _uow.CrabLotAreaInspections.AnyAsync(x => x.CrabLotId == lot.Id, ct))
            throw AppException.Conflict("Lô đang được kiểm tra theo khu.");

        var assignments = (await _uow.CrabLotInspectionAssignments.FindAsync(
                item => item.CrabLotId == lot.Id,
                ct))
            .ToList();

        if (assignments.Count > 1)
        {
            throw AppException.Conflict(
                "The crab lot has conflicting inspection assignments.");
        }

        CrabLotInspectionAssignment? assignment = null;
        CrabLotInspectionReport? previousRejectedReport = null;
        if (assignments.Count == 1)
        {
            assignment = assignments[0];
            var history = await LoadInspectionReportsAsync(assignment.Id, ct);
            previousRejectedReport = history.FirstOrDefault();
            var unsubmitted = assignment.Status == CrabLotInspectionAssignmentStatus.Assigned &&
                previousRejectedReport is null;
            var rejected = assignment.Status == CrabLotInspectionAssignmentStatus.Completed &&
                previousRejectedReport?.Status == CrabLotInspectionReportStatus.ChangesRequested &&
                previousRejectedReport.ReviewedByUserId == manager.Id;
            if (assignment.InspectionMode != CrabLotInspectionMode.StaffInspection ||
                assignment.AssignedByUserId != manager.Id || (!unsubmitted && !rejected))
            {
                throw AppException.Conflict(
                    "Direct inspection is available only after the responsible Manager rejects the Staff report.");
            }
        }

        // Reject legacy registration activity.
        await EnsureNoExistingCrabsAsync(
            lot.Id,
            ct);

        // Verify that evidence references belong to this lot.
        var authorizedEvidenceUrls =
            await ResolveAuthorizedEvidenceUrlsAsync(
                lot,
                request.EvidenceUrls,
                ct);

        ct.ThrowIfCancellationRequested();

        // Use one server-generated UTC timestamp for the complete
        // direct inspection operation.
        var now = DateTime.UtcNow;

        // Direct Manager inspection does not require a separate
        // assignment or approval operation.
        if (assignment is null)
        {
            assignment = CrabLotInspectionAssignment.CreateCompletedSelfInspection(
                lot.Id,
                manager.Id,
                now);
        }
        else if (previousRejectedReport is null)
        {
            assignment.TakeOverUnsubmittedStaffInspection(manager.Id, now);
        }
        else
        {
            assignment.TakeOverRejectedStaffInspection(
                manager.Id,
                previousRejectedReport!,
                now);
        }

        var report =
            CrabLotInspectionReport
                .CreateAcceptedSelfInspection(
                    lot,
                    assignment,
                    request.ActualQuantity,
                    request.ActualDeadOnArrival,
                    request.Result,
                    now,
                    request.ConditionNotes,
                    request.RejectionReason,
                    authorizedEvidenceUrls,
                    previousRejectedReport,
                request.HealthyQuantity, request.WeakQuantity,
                request.InjuredQuantity, request.AcceptedQuantity);

        // All validations must finish before mutation begins.
        ct.ThrowIfCancellationRequested();

        if (assignments.Count == 0)
        {
            await _uow.CrabLotInspectionAssignments.AddAsync(assignment, ct);
        }
        else
        {
            _uow.CrabLotInspectionAssignments.Update(assignment);
        }

        await _uow.CrabLotInspectionReports.AddAsync(
            report,
            ct);

        // Do not overwrite declared inbound data.
        //
        // StockedAt and ClosedAt remain independent workflow
        // and lifecycle timestamps.
        if (request.AcceptedQuantity.HasValue)
        {
            var areas = await _uow.CrabLotAreas.FindAsync(area => area.CrabLotId == lot.Id, ct);
            foreach (var area in areas)
                area.PlannedQuantity = 0;
        }

        lot.Status = nextStatus;
        lot.UpdatedAt = now;

        // Prevent optimistic concurrency token wraparound.
        lot.ConcurrencyVersion =
            checked(lot.ConcurrencyVersion + 1);

        _uow.CrabLots.Update(lot);

        // Record the accepted inspection using the existing
        // application audit infrastructure.
        await ConfigAudit.WriteAsync(
            _uow,
            manager.Id,
            "AcceptDirectCrabLotInspection",
            "CrabLot",
            lot.Id,
            $"AssignmentId={assignment.Id}; " +
            $"ReportId={report.Id}; " +
            $"Result={report.Result}; " +
            $"DeclaredQuantity={report.DeclaredQuantity}; " +
            $"DeclaredDOA={report.DeclaredDeadOnArrival}; " +
            $"ActualQuantity={report.ActualQuantity}; " +
            $"ActualDOA={report.ActualDeadOnArrival}; " +
            $"ActualLiveQuantity={report.ActualLiveQuantity}; " +
            $"Status={CrabLotStatuses.Pending}->{nextStatus}",
            ct);

        ct.ThrowIfCancellationRequested();

        // Persist assignment, accepted report, lot transition,
        // and tracked audit changes through one unit of work.
        //
        // Never swallow a persistence exception.
        await _uow.SaveChangesAsync(ct);

        ct.ThrowIfCancellationRequested();

        var response = MapInspection(
            lot,
            assignment,
            report,
            authorizedEvidenceUrls);

        // The caller only receives this response after the
        // enclosing UnitOfWork transaction completes successfully.
        return ApiResponse<CrabLotInspectionDto>.Ok(
            response,
            "The direct crab lot inspection has been accepted.");
    }

    /// <summary>
    /// Resolves the canonical lot status for an accepted
    /// inspection result.
    /// </summary>
    private static string ResolveNextStatus(
        CrabLotInspectionResult result)
    {
        return result switch
        {
            CrabLotInspectionResult.Good =>
                CrabLotStatuses.PendingStocking,

            CrabLotInspectionResult.Bad =>
                CrabLotStatuses.Cancelled,

            _ => throw AppException.BadRequest(
                "Inspection result must be Good or Bad.")
        };
    }

    /// <summary>
    /// Requires a pending, open, and unstocked crab lot.
    /// </summary>
    private static void EnsureLotEligibility(
        CrabLot lot,
        string nextStatus)
    {
        if (lot.ClosedAt.HasValue)
        {
            throw AppException.Conflict(
                "A closed crab lot cannot be inspected.");
        }

        if (lot.StockedAt.HasValue)
        {
            throw AppException.Conflict(
                "A crab lot that has started stocking cannot be inspected.");
        }

        if (!CrabLotStatuses.IsInspectionOpen(lot.Status))
        {
            throw AppException.Conflict(
                "Only a pending crab lot can be inspected.");
        }

        if (!CrabLotWorkflowRules.CanTransition(
                lot,
                nextStatus))
        {
            throw AppException.Conflict(
                "The crab lot does not permit the requested inspection transition.");
        }

        // Invalid historical declared data must not become
        // part of a newly accepted inspection snapshot.
        if (lot.Quantity <= 0 ||
            lot.DeadOnArrival < 0 ||
            lot.DeadOnArrival > lot.Quantity)
        {
            throw AppException.Conflict(
                "The crab lot contains invalid declared quantity data.");
        }
    }

    /// <summary>
    /// Prevents creation of a second inspection assignment
    /// for the same crab lot.
    /// </summary>
    private async Task EnsureNoExistingInspectionAsync(
        Guid crabLotId,
        CancellationToken ct)
    {
        var inspectionExists =
            await _uow.CrabLotInspectionAssignments.AnyAsync(
                assignment =>
                    assignment.CrabLotId == crabLotId,
                ct);

        if (inspectionExists || await _uow.CrabLotAreaInspections.AnyAsync(x => x.CrabLotId == crabLotId, ct))
        {
            throw AppException.Conflict(
                "An inspection assignment already exists for this crab lot. " +
                "A second direct inspection is not permitted.");
        }
    }

    /// <summary>
    /// Protects the direct inspection workflow from legacy
    /// registration activity that predates stocking authorization.
    /// </summary>
    private async Task EnsureNoExistingCrabsAsync(
        Guid crabLotId,
        CancellationToken ct)
    {
        var hasRegisteredCrabs =
            await _uow.Crabs.AnyAsync(
                crab => crab.CrabLotId == crabLotId,
                ct);

        if (hasRegisteredCrabs)
        {
            throw AppException.Conflict(
                "The crab lot already contains registered crabs. " +
                "Legacy registration activity must be resolved before inspection.");
        }
    }

    /// <summary>
    /// Authorizes optional evidence using existing Crab Lot
    /// image registrations.
    ///
    /// External resources are never fetched by this method.
    /// </summary>
    private async Task<IReadOnlyList<string>>
        ResolveAuthorizedEvidenceUrlsAsync(
            CrabLot lot,
            IReadOnlyList<string> requestedUrls,
            CancellationToken ct)
    {
        if (requestedUrls.Count == 0)
        {
            return Array.Empty<string>();
        }

        // The whole-lot authorization guard has already verified
        // that the Manager can access all areas of this lot.
        var registeredLotUrls =
            JsonStringList.Parse(lot.ImageUrlsJson)
                .ToHashSet(StringComparer.Ordinal);

        var assets =
            (await _uow.MediaAssets.FindAsync(
                asset =>
                    asset.RelatedEntityType == "CrabLot" &&
                    asset.RelatedEntityId == lot.Id &&
                    asset.Category == "image",
                ct))
            .ToList();

        var authorizedUrls = new List<string>(
            requestedUrls.Count);

        foreach (var requestedUrl in requestedUrls)
        {
            ct.ThrowIfCancellationRequested();

            // A declared URL alone is not sufficient evidence
            // of registered media ownership.
            if (!registeredLotUrls.Contains(requestedUrl))
            {
                throw AppException.Forbidden(
                    "One or more inspection evidence URLs are not registered for this crab lot.");
            }

            // Require an exact match against the canonical
            // URL stored by the existing lot image workflow.
            var hasRegisteredAsset = assets.Any(asset =>
                string.Equals(
                    asset.Notes,
                    "crab-lot-image",
                    StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(asset.StorageKey) &&
                string.Equals(
                    asset.ShareLink,
                    requestedUrl,
                    StringComparison.Ordinal));

            if (!hasRegisteredAsset)
            {
                throw AppException.Forbidden(
                    "One or more inspection evidence URLs do not reference authorized crab lot images.");
            }

            authorizedUrls.Add(requestedUrl);
        }

        return authorizedUrls.AsReadOnly();
    }

    /// <summary>
    /// Maps the accepted domain entities to the public
    /// inspection response contract.
    /// </summary>
    private static CrabLotInspectionDto MapInspection(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        CrabLotInspectionReport report,
        IReadOnlyList<string> evidenceUrls)
    {
        return new CrabLotInspectionDto(
            Id: report.Id,
            CrabLotId: lot.Id,
            InspectionAssignmentId: assignment.Id,
            InspectionMode: assignment.InspectionMode.ToString(),
            AssignmentStatus: assignment.Status.ToString(),
            ReportStatus: report.Status.ToString(),
            InspectorUserId: report.InspectorUserId,
            ResponsibleManagerId: assignment.AssignedByUserId,
            RevisionNumber: report.RevisionNumber,
            DeclaredQuantity: report.DeclaredQuantity,
            DeclaredDeadOnArrival: report.DeclaredDeadOnArrival,
            ActualQuantity: report.ActualQuantity,
            ActualDeadOnArrival: report.ActualDeadOnArrival,
            ActualLiveQuantity: report.ActualLiveQuantity,
            Result: report.Result.ToString(),
            ConditionNotes: string.IsNullOrWhiteSpace(
                report.ConditionNotes)
                    ? null
                    : report.ConditionNotes,
            RejectionReason: report.RejectionReason,
            EvidenceUrls: evidenceUrls,
            InspectedAt: report.InspectedAt,
            SubmittedAt: report.SubmittedAt,
            ReviewedByUserId: report.ReviewedByUserId,
            ReviewedAt: report.ReviewedAt,
            CrabLotStatus: lot.Status,
            AcceptedQuantity: report.AcceptedQuantity);
    }
}
