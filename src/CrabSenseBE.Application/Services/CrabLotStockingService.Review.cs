using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Rules;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Approves the exact pending submitted summary on behalf
    /// of the active responsible Manager.
    ///
    /// Full canonical summary integrity must be established
    /// inside the same serializable mutation transaction.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        ApproveStockingSummaryAsync(
            Guid crabLotId,
            Guid summaryId,
            ApproveCrabLotStockingSummaryRequest request,
            CancellationToken ct = default)
    {
        var validated =
            CrabLotStockingSummaryWorkflowRequestValidator
                .ValidateApproval(
                    crabLotId,
                    summaryId,
                    request);

        return ExecuteStockingMutationAsync(
            transactionCt =>
                ApproveStockingSummaryCoreAsync(
                    validated,
                    transactionCt),
            ct);
    }

    /// <summary>
    /// Rejects the exact pending submitted summary on behalf
    /// of the active responsible Manager.
    ///
    /// A rejection reason is mandatory. Snapshot or source
    /// integrity failures do not prevent an otherwise
    /// authorized and lifecycle-valid rejection.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        RejectStockingSummaryAsync(
            Guid crabLotId,
            Guid summaryId,
            RejectCrabLotStockingSummaryRequest request,
            CancellationToken ct = default)
    {
        var validated =
            CrabLotStockingSummaryWorkflowRequestValidator
                .ValidateRejection(
                    crabLotId,
                    summaryId,
                    request);

        return ExecuteStockingMutationAsync(
            transactionCt =>
                RejectStockingSummaryCoreAsync(
                    validated,
                    transactionCt),
            ct);
    }

    private async Task<
        ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        ApproveStockingSummaryCoreAsync(
            ValidatedCrabLotStockingSummaryWorkflowRequest request,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Establish persisted Manager authorization,
        // canonical pending revision identity, expected
        // versions and version advancement eligibility.
        var context =
            await RequireStockingSummaryReviewContextAsync(
                request,
                ct);

        var lot = context.Lot;
        var assignment = context.Assignment;
        var summary = context.Summary;

        if (!CrabLotWorkflowRules.CanTransition(
                lot,
                CrabLotStatuses.Completed))
        {
            throw AppException.Conflict(
                "The crab lot cannot transition to Completed.");
        }

        var sourceResolver =
            new CrabLotStockingSummarySourceResolver(_uow);

        // Approval must revalidate the stored submitted
        // payload and the current canonical registration
        // source. Previous successful reads are insufficient.
        var evaluatedAt = DateTime.UtcNow;

        var validity =
            await CrabLotStockingSummaryValidator
                .EvaluateSubmittedAsync(
                    lot,
                    assignment,
                    summary,
                    sourceResolver,
                    evaluatedAt,
                    ct);

        if (validity.Status !=
            CrabLotStockingSummaryValidityStatus.Valid)
        {
            throw AppException.Conflict(
                "The submitted stocking summary is not " +
                "canonically valid and cannot be approved.");
        }

        var now = DateTime.UtcNow;

        if (now < evaluatedAt)
        {
            throw AppException.Conflict(
                "The review timestamp precedes " +
                "summary integrity evaluation.");
        }

        EnsureStockingSummaryReviewTimestamp(
            context,
            now);

        ct.ThrowIfCancellationRequested();

        // Physical occupancy becomes effective only on approval. Recheck all
        // planned boxes inside the same serializable transaction.
        var areaAssignments = (await _uow.CrabLotStockingAssignments.FindAsync(
            a => a.CrabLotId == lot.Id, ct)).ToArray();
        foreach (var areaAssignment in areaAssignments)
            await ActivateApprovedStockingBoxesAsync(lot.Id, areaAssignment.Id,
                areaAssignment.FarmingAreaId, context.Manager.Id, now, ct);

        // Summary and assignment domain methods both
        // require their original pending-review state.
        // The lot is transitioned only after both succeed.
        try
        {
            summary.Approve(lot, assignment, context.Manager.Id, now, request.ReviewNotes,
                checked(areaAssignments.Sum(a => a.TargetQuantity)));

            assignment.ApproveSummary(
                lot,
                context.Manager.Id,
                now);
            foreach (var other in areaAssignments.Where(a => a.Id != assignment.Id))
                other.ApproveSummary(lot, context.Manager.Id, now);
        }
        catch (ArgumentException exception)
        {
            throw AppException.Conflict(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            throw AppException.Conflict(exception.Message);
        }

        return await PersistStockingSummaryReviewAsync(
            context,
            CrabLotStatuses.Completed,
            "APPROVE_STOCKING_SUMMARY",
            now,
            "Stocking summary approved successfully.",
            ct);
    }

    private async Task ActivateApprovedStockingBoxesAsync(Guid lotId, Guid assignmentId, Guid areaId,
        Guid actorId, DateTime now, CancellationToken ct, string activationReason = "STOCKING_SUMMARY_APPROVED")
    {
        var pending = (await _uow.Crabs.FindAsync(c => c.CrabLotId == lotId &&
            c.InitialRegistrationDataVersion == 2 && c.BoxId == null &&
            (c.InitialStockingAssignmentId == assignmentId || c.InitialStockingAssignmentId == null), ct)).ToArray();
        if (pending.Length == 0) return; // Historical registrations were already placed.
        var available = (await _capacityGuard.GetAvailableBoxesAsync(areaId, null, ct, includePlanned: true))
            .ToDictionary(box => box.Id);
        var selected = new HashSet<Guid>();
        foreach (var crab in pending)
        {
            if (crab.PlannedStockingBoxId is not Guid boxId || !selected.Add(boxId) ||
                !available.ContainsKey(boxId) || crab.InitialBoxAllocationId is null || now < crab.StockedAt)
                throw AppException.Conflict("Hộp dự kiến không còn trống hoặc dữ liệu phân hộp không hợp lệ. Chưa thể duyệt tổng kết.");
        }
        foreach (var crab in pending)
        {
            var box = available[crab.PlannedStockingBoxId!.Value];
            var oldStatus = box.Status;
            await _uow.CrabBoxAllocations.AddAsync(new CrabBoxAllocation {
                Id = crab.InitialBoxAllocationId!.Value, CrabId = crab.Id, BoxId = box.Id,
                StartTime = now, CreatedAt = now, Notes = activationReason
            }, ct);
            crab.BoxId = box.Id;
            crab.UpdatedAt = now;
            _uow.Crabs.Update(crab);
            var qr = (await _uow.QrCodes.FindAsync(q => q.CrabId == crab.Id && q.IsActive, ct)).SingleOrDefault()
                ?? throw AppException.Conflict("Không tìm thấy mã QR của cua đăng ký.");
            qr.BoxId = box.Id;
            _uow.QrCodes.Update(qr);
            box.Status = "active";
            box.IsOccupied = true;
            box.UpdatedAt = now;
            _uow.Boxes.Update(box);
            await _uow.BoxStatusHistories.AddAsync(new BoxStatusHistory {
                BoxId = box.Id, OldStatus = oldStatus, NewStatus = box.Status,
                OldIsOccupied = false, NewIsOccupied = true, ChangedAt = now,
                ChangedByUserId = actorId, Reason = activationReason
            }, ct);
        }
    }

    private async Task<
        ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        RejectStockingSummaryCoreAsync(
            ValidatedCrabLotStockingSummaryWorkflowRequest request,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Rejection uses the same persisted authorization
        // and concurrency boundary as approval.
        var context =
            await RequireStockingSummaryReviewContextAsync(
                request,
                ct);

        var lot = context.Lot;
        var assignment = context.Assignment;
        var summary = context.Summary;

        if (!CrabLotWorkflowRules.CanTransition(
                lot,
                CrabLotStatuses.Allocating))
        {
            throw AppException.Conflict(
                "The crab lot cannot return to Allocating.");
        }

        var rejectionReason = request.ReviewNotes;

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            throw AppException.BadRequest(
                "A nonblank rejection reason is required.");
        }

        // Do not resolve canonical registration payload
        // or evaluate submitted snapshot integrity here.
        // A stale or invalid payload must remain rejectable.
        var now = DateTime.UtcNow;

        EnsureStockingSummaryReviewTimestamp(
            context,
            now);

        ct.ThrowIfCancellationRequested();

        try
        {
            summary.Reject(
                lot,
                assignment,
                context.Manager.Id,
                now,
                rejectionReason);

            assignment.RejectSummary(
                lot,
                context.Manager.Id,
                now);
            var others = await _uow.CrabLotStockingAssignments.FindAsync(
                a => a.CrabLotId == lot.Id && a.Id != assignment.Id, ct);
            foreach (var other in others)
                other.RejectSummary(lot, context.Manager.Id, now);
        }
        catch (ArgumentException exception)
        {
            throw AppException.Conflict(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            throw AppException.Conflict(exception.Message);
        }

        // The rejected revision remains historical.
        // A later generation request may allocate a
        // new working revision through the existing resolver.
        return await PersistStockingSummaryReviewAsync(
            context,
            CrabLotStatuses.Allocating,
            "REJECT_STOCKING_SUMMARY",
            now,
            "Stocking summary rejected successfully.",
            ct);
    }

    /// <summary>
    /// Establishes the dedicated persisted review boundary
    /// using the service's existing scoped dependencies.
    /// </summary>
    private async Task<
        AuthorizedCrabLotStockingSummaryReviewContext>
        RequireStockingSummaryReviewContextAsync(
            ValidatedCrabLotStockingSummaryWorkflowRequest request,
            CancellationToken ct)
    {
        var guard =
            new CrabLotStockingSummaryReviewAuthorizationGuard(
                _uow,
                _readAuthorizationGuard);

        return await guard.RequireReviewAccessAsync(
            request.CrabLotId,
            request.SummaryId,
            request.ExpectedLotVersion,
            request.ExpectedAssignmentVersion,
            request.ExpectedSummaryVersion,
            ct);
    }

    /// <summary>
    /// Protects the chronology of an effective review
    /// without validating the submitted payload contents.
    /// </summary>
    private static void EnsureStockingSummaryReviewTimestamp(
        AuthorizedCrabLotStockingSummaryReviewContext context,
        DateTime now)
    {
        if (now == default ||
            now.Kind != DateTimeKind.Utc)
        {
            throw AppException.Conflict(
                "A valid UTC review timestamp is required.");
        }

        var lot = context.Lot;
        var assignment = context.Assignment;
        var summary = context.Summary;

        if (summary.SubmittedAt is not DateTime submittedAt ||
            submittedAt == default ||
            submittedAt.Kind != DateTimeKind.Utc ||
            now < submittedAt)
        {
            throw AppException.Conflict(
                "The review timestamp precedes " +
                "the original summary submission.");
        }

        EnsureReviewTimestampNotBefore(
            now,
            lot.UpdatedAt);

        EnsureReviewTimestampNotBefore(
            now,
            assignment.UpdatedAt);

        EnsureReviewTimestampNotBefore(
            now,
            summary.UpdatedAt);
    }

    private static void EnsureReviewTimestampNotBefore(
        DateTime now,
        DateTime? previousTimestamp)
    {
        if (previousTimestamp.HasValue &&
            (previousTimestamp.Value == default ||
             previousTimestamp.Value.Kind != DateTimeKind.Utc ||
             now < previousTimestamp.Value))
        {
            throw AppException.Conflict(
                "The review timestamp precedes " +
                "the current workflow state.");
        }
    }

    /// <summary>
    /// Completes an already validated domain review mutation.
    ///
    /// This helper runs inside the caller's serializable
    /// transaction. It does not open another transaction.
    /// </summary>
    private async Task<
        ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        PersistStockingSummaryReviewAsync(
            AuthorizedCrabLotStockingSummaryReviewContext context,
            string nextLotStatus,
            string auditAction,
            DateTime now,
            string successMessage,
            CancellationToken ct)
    {
        var lot = context.Lot;
        var assignment = context.Assignment;
        var summary = context.Summary;

        // Verify the exact domain outcomes before advancing
        // the lot. Do not permit a mismatched review state
        // to reach persistence.
        var approved =
            nextLotStatus == CrabLotStatuses.Completed &&
            assignment.Status ==
                CrabLotStockingAssignmentStatus.Completed &&
            summary.Status ==
                CrabLotStockingSummaryStatuses.Approved;

        var rejected =
            nextLotStatus == CrabLotStatuses.Allocating &&
            assignment.Status ==
                CrabLotStockingAssignmentStatus.InProgress &&
            summary.Status ==
                CrabLotStockingSummaryStatuses.Rejected;

        if (!approved && !rejected)
        {
            throw AppException.Conflict(
                "The resulting stocking summary review " +
                "states are inconsistent.");
        }

        if (lot.ClosedAt.HasValue ||
            !CrabLotWorkflowRules.CanTransition(
                lot,
                nextLotStatus))
        {
            throw AppException.Conflict(
                "The resulting crab lot transition " +
                "is not permitted.");
        }

        // The authorization context captures the original
        // versions before domain mutation. Domain methods
        // must advance assignment and summary exactly once.
        if (lot.ConcurrencyVersion !=
                context.LotConcurrencyVersion ||
            assignment.ConcurrencyVersion !=
                checked(context.AssignmentConcurrencyVersion + 1L) ||
            summary.ConcurrencyVersion !=
                checked(context.SummaryConcurrencyVersion + 1L))
        {
            throw AppException.Conflict(
                "The stocking review version advancement " +
                "is inconsistent.");
        }

        ct.ThrowIfCancellationRequested();

        // Completed and ClosedAt remain independent.
        // Do not alter original stocking timestamps or
        // submitted summary contents.
        lot.Status = nextLotStatus;

        MarkStockingLotMutation(lot, now);

        if (lot.ConcurrencyVersion !=
            checked(context.LotConcurrencyVersion + 1u))
        {
            throw AppException.Conflict(
                "The crab lot version did not advance " +
                "exactly once.");
        }

        await WriteStockingAuditAsync(
            context.Manager.Id,
            auditAction,
            lot,
            assignment,
            $"SummaryId={summary.Id}; " +
            $"Revision={summary.Revision}; " +
            "PreviousLotStatus=PendingApproval; " +
            "PreviousAssignmentStatus=SummarySubmitted; " +
            "PreviousSummaryStatus=Submitted; " +
            $"SummaryStatus={summary.Status}; " +
            $"SummaryVersion={summary.ConcurrencyVersion};",
            ct);

        ct.ThrowIfCancellationRequested();

        // Persist the three tracked entities and audit
        // record together. The outer mutation wrapper
        // completes the transaction before returning success.
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<
            CrabLotStockingSummaryWorkflowResultDto>.Ok(
                MapStockingSummaryWorkflowResult(
                    summary,
                    lot,
                    assignment),
                successMessage);
    }

    /// <summary>
    /// Maps workflow mutation metadata without parsing
    /// snapshot JSON or evaluating current source freshness.
    ///
    /// This mapper is also suitable for rejection responses
    /// when the original submitted payload is invalid.
    /// </summary>
    private static CrabLotStockingSummaryWorkflowResultDto
        MapStockingSummaryWorkflowResult(
            CrabLotStockingSummary summary,
            CrabLot lot,
            CrabLotStockingAssignment assignment)
    {
        return new CrabLotStockingSummaryWorkflowResultDto
        {
            CrabLotId = lot.Id,

            StockingAssignmentId = assignment.Id,

            SummaryId = summary.Id,

            Revision = summary.Revision,

            SummaryStatus = summary.Status,

            LotStatus = lot.Status,

            AssignmentStatus = assignment.Status.ToString(),

            SubmittedByUserId = summary.SubmittedByUserId,

            SubmittedAt = summary.SubmittedAt,

            ReviewedByUserId = summary.ReviewedByUserId,

            ReviewedAt = summary.ReviewedAt,

            ReviewNotes = summary.ReviewNotes,

            StockedAt = lot.StockedAt,

            ClosedAt = lot.ClosedAt,

            LotConcurrencyVersion = lot.ConcurrencyVersion,

            AssignmentConcurrencyVersion =
                assignment.ConcurrencyVersion,

            SummaryConcurrencyVersion =
                summary.ConcurrencyVersion,

            UpdatedAt = summary.UpdatedAt
        };
    }
}
