
using CrabSenseBE.Application.Common;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Requires a canonical working stocking summary
    /// that is currently ready for submission.
    ///
    /// This method must execute inside the caller's
    /// serializable mutation transaction and existing
    /// authorization coordination boundary.
    ///
    /// It does not create a transaction, mutate entities,
    /// persist changes, or submit the summary.
    /// </summary>
    private async Task<
        CrabLotStockingSummarySubmissionContext>
        RequireSubmissionReadySummaryAsync(
            Guid crabLotId,
            Guid summaryId,
            uint expectedLotVersion,
            long expectedAssignmentVersion,
            long expectedSummaryVersion,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        if (summaryId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Stocking summary identifier is required.");
        }

        if (expectedAssignmentVersion < 0L)
        {
            throw AppException.BadRequest(
                "Expected assignment version must " +
                "not be negative.");
        }

        if (expectedSummaryVersion < 0L)
        {
            throw AppException.BadRequest(
                "Expected summary version must " +
                "not be negative.");
        }

        // Revalidate current persisted Staff
        // authorization and active stocking eligibility.
        var authorization =
            await _authorizationGuard
                .RequireActiveAssignedStaffAsync(
                    crabLotId,
                    ct);

        var lot = authorization.Lot;

        var assignment = authorization.Assignment;
        if (authorization.Staff.Id != assignment.AssignedStaffUserId)
            throw AppException.Forbidden("Chỉ nhân viên phụ trách tổng kết của khu được gửi tổng kết.");

        // Reject outdated client-side workflow versions.
        EnsureExpectedLotVersion(
            lot,
            expectedLotVersion);

        EnsureExpectedAssignmentVersion(
            assignment,
            expectedAssignmentVersion);

        // Load all related records to detect conflicting
        // summary identities rather than silently selecting
        // an arbitrary working summary.
        var existingSummaries = (
            await _uow.CrabLotStockingSummaries.FindAsync(
                item =>
                    item.CrabLotId == lot.Id ||
                    item.StockingAssignmentId ==
                        assignment.Id,
                ct))
            .ToArray();

        var revisionContext =
            CrabLotStockingSummaryRevisionResolver.Resolve(
                lot,
                assignment,
                existingSummaries);

        var summary = revisionContext.WorkingDraft;

        if (summary is null)
        {
            throw AppException.Conflict(
                "A working stocking summary must be " +
                "generated before submission.");
        }

        if (summary.Id != summaryId)
        {
            throw AppException.Conflict(
                "The requested stocking summary is not " +
                "the current working revision.");
        }

        // Validate canonical summary ownership and
        // working draft metadata before proceeding.
        EnsureWorkingSummaryIdentity(
            summary,
            lot,
            assignment);

        EnsureExpectedSummaryVersion(
            summary,
            expectedSummaryVersion);

        var sourceResolver =
            new CrabLotStockingSummarySourceResolver(
                _uow);

        // Recompute validity from persisted canonical
        // registration data. Never trust a previous
        // read response or client-provided fingerprint.
        var validity =
            await CrabLotStockingSummaryValidator
                .EvaluateAsync(
                    lot,
                    assignment,
                    summary,
                    sourceResolver,
                    DateTime.UtcNow,
                    ct);

        EnsureSummaryValidityForSubmission(validity);

        ct.ThrowIfCancellationRequested();

        // The caller may consume this context only
        // within the same mutation transaction.
        return new
            CrabLotStockingSummarySubmissionContext(
                authorization,
                summary,
                validity);
    }

    /// <summary>
    /// Rejects every non-valid summary outcome.
    ///
    /// Only a successful full validity evaluation
    /// can satisfy the submission-readiness contract.
    /// </summary>
    private static void EnsureSummaryValidityForSubmission(
        CrabLotStockingSummaryValidityResult validity)
    {
        ArgumentNullException.ThrowIfNull(validity);

        switch (validity.Status)
        {
            case CrabLotStockingSummaryValidityStatus.Valid:

                return;

            case CrabLotStockingSummaryValidityStatus.Missing:

                throw AppException.Conflict(
                    "A stocking summary must be generated " +
                    "before submission.");

            case CrabLotStockingSummaryValidityStatus.Stale:

                throw AppException.Conflict(
                    "The stocking summary is stale and " +
                    "must be regenerated before submission.");

            case CrabLotStockingSummaryValidityStatus.Invalid:

                throw AppException.Conflict(
                    "The stocking summary failed integrity " +
                    "validation and cannot be submitted.");

            case CrabLotStockingSummaryValidityStatus.Ineligible:

                throw AppException.Conflict(
                    "The current stocking workflow is " +
                    "not eligible for summary submission.");

            default:

                throw new InvalidOperationException(
                    "The stocking summary validity status " +
                    "is unsupported.");
        }
    }
}
