using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Rules;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Submits the exact canonical working stocking summary
    /// on behalf of the currently assigned active Staff.
    ///
    /// Request values are captured before entering the
    /// existing serializable mutation boundary.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        SubmitStockingSummaryAsync(
            Guid crabLotId,
            Guid summaryId,
            SubmitCrabLotStockingSummaryRequest request,
            CancellationToken ct = default)
    {
        var validated =
            CrabLotStockingSummaryWorkflowRequestValidator
                .ValidateSubmission(
                    crabLotId,
                    summaryId,
                    request);

        return ExecuteStockingMutationAsync(
            transactionCt =>
                SubmitStockingSummaryCoreAsync(
                    validated,
                    transactionCt),
            ct);
    }

    private async Task<
        ApiResponse<CrabLotStockingSummaryWorkflowResultDto>>
        SubmitStockingSummaryCoreAsync(
            ValidatedCrabLotStockingSummaryWorkflowRequest request,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // 1. Resolve persisted authorization, canonical
        // revision identity, expected concurrency versions,
        // and complete submission-time summary integrity.
        var context =
            await RequireSubmissionReadySummaryAsync(
                request.CrabLotId,
                request.SummaryId,
                request.ExpectedLotVersion,
                request.ExpectedAssignmentVersion,
                request.ExpectedSummaryVersion,
                ct);

        var lot = context.Lot;
        var assignment = context.Assignment;
        var summary = context.Summary;
        var staff = context.Staff;

        // 2. Establish every version advancement
        // precondition before modifying tracked entities.
        CrabLotStockingEligibilityGuard
            .EnsureLotVersionCanAdvance(lot);

        EnsureAssignmentVersionCanAdvance(assignment);

        EnsureSummaryVersionCanAdvance(summary);

        if (!CrabLotWorkflowRules.CanTransition(
                lot,
                CrabLotStatuses.PendingApproval))
        {
            throw AppException.Conflict(
                "The crab lot cannot transition to " +
                "PendingApproval.");
        }

        var now = DateTime.UtcNow;

        if (now < context.EvaluatedAt ||
            (lot.UpdatedAt.HasValue &&
             (lot.UpdatedAt.Value.Kind != DateTimeKind.Utc ||
              now < lot.UpdatedAt.Value)))
        {
            throw AppException.Conflict(
                "The submission timestamp precedes " +
                "the current workflow state.");
        }

        ct.ThrowIfCancellationRequested();

        // 3. Transition the summary before the assignment.
        // Both domain operations validate their required
        // pre-transition workflow states.
        try
        {
            var lotAssignments = (await _uow.CrabLotStockingAssignments.FindAsync(
                a => a.CrabLotId == lot.Id, ct)).ToArray();
            var lotTarget = checked(lotAssignments.Sum(a => a.TargetQuantity));
            summary.Submit(lot, assignment, staff.Id, now, lotTarget);

            assignment.SubmitSummary(
                lot,
                staff.Id,
                now);
            var otherAssignments = await _uow.CrabLotStockingAssignments.FindAsync(
                a => a.CrabLotId == lot.Id && a.Id != assignment.Id, ct);
            foreach (var other in otherAssignments)
                other.SubmitSummary(lot, other.AssignedStaffUserId, now);
        }
        catch (ArgumentException exception)
        {
            throw AppException.Conflict(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            throw AppException.Conflict(exception.Message);
        }

        // 4. Transition the lot last. The existing helper
        // advances the lot version exactly once and sets
        // the authoritative modification timestamp.
        lot.Status = CrabLotStatuses.PendingApproval;

        MarkStockingLotMutation(lot, now);

        // Summary and assignment were loaded as tracked
        // entities inside the same unit of work.
        //
        // Do not increment their versions again or mark
        // historical summary records for modification.

        // 5. Track the corresponding operation audit.
        await WriteStockingAuditAsync(
            staff.Id,
            "SUBMIT_STOCKING_SUMMARY",
            lot,
            assignment,
            $"SummaryId={summary.Id}; " +
            $"Revision={summary.Revision}; " +
            "PreviousLotStatus=Allocating; " +
            "PreviousAssignmentStatus=InProgress; " +
            "PreviousSummaryStatus=Draft; " +
            $"SummaryStatus={summary.Status}; " +
            $"SummaryVersion={summary.ConcurrencyVersion};",
            ct);

        ct.ThrowIfCancellationRequested();

        // 6. Persist all workflow transitions and audit
        // metadata together. The enclosing mutation boundary
        // must successfully commit before returning success.
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<
            CrabLotStockingSummaryWorkflowResultDto>.Ok(
                MapStockingSummaryWorkflowResult(
                    summary,
                    lot,
                    assignment),
                "Stocking summary submitted successfully.");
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
