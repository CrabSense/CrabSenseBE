using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents a validated canonical summary revision history.
///
/// The context is valid only inside the consistency boundary
/// in which its persisted source records were loaded.
///
/// It does not establish actor authorization or snapshot
/// payload integrity.
/// </summary>
internal sealed class CrabLotStockingSummaryRevisionContext
{
    internal CrabLotStockingSummaryRevisionContext(
        IReadOnlyList<CrabLotStockingSummary> history,
        CrabLotStockingSummary? workingDraft,
        CrabLotStockingSummary? pendingSubmission,
        CrabLotStockingSummary? approvedSummary)
    {
        History = history;
        WorkingDraft = workingDraft;
        PendingSubmission = pendingSubmission;
        ApprovedSummary = approvedSummary;
    }

    internal IReadOnlyList<CrabLotStockingSummary>
        History { get; }

    internal CrabLotStockingSummary?
        WorkingDraft { get; }

    internal CrabLotStockingSummary?
        PendingSubmission { get; }

    internal CrabLotStockingSummary?
        ApprovedSummary { get; }

    internal CrabLotStockingSummary? LatestSummary =>
        History.Count == 0 ? null : History[^1];

    /// <summary>
    /// Allocates the next revision only when no current
    /// working, submitted, or approved record exists.
    ///
    /// The caller must also establish active stocking
    /// authorization within a serializable transaction.
    /// </summary>
    internal int RequireNextRevision()
    {
        if (WorkingDraft is not null ||
            PendingSubmission is not null ||
            ApprovedSummary is not null)
        {
            throw AppException.Conflict(
                "A current stocking summary already exists.");
        }

        var latestRevision =
            LatestSummary?.Revision ?? 0;

        if (latestRevision == int.MaxValue)
        {
            throw AppException.Conflict(
                "The stocking summary revision cannot be advanced.");
        }

        return checked(latestRevision + 1);
    }
}

/// <summary>
/// Resolves canonical stocking summary history without
/// modifying persisted entities.
///
/// All records related to the lot or assignment must be
/// supplied by the caller. Filtering to Draft records before
/// resolution would hide inconsistent historical records.
///
/// Snapshot and fingerprint validation remain the
/// responsibility of operation-specific integrity validators.
/// </summary>
internal static class CrabLotStockingSummaryRevisionResolver
{
    internal static CrabLotStockingSummaryRevisionContext
        Resolve(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            IReadOnlyCollection<CrabLotStockingSummary> summaries)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(summaries);

        EnsureCanonicalScope(lot, assignment);

        var ordered = summaries
            .OrderBy(summary => summary.Revision)
            .ToArray();

        var identifiers = new HashSet<Guid>();

        CrabLotStockingSummary? workingDraft = null;
        CrabLotStockingSummary? pendingSubmission = null;
        CrabLotStockingSummary? approvedSummary = null;

        CrabLotStockingSummary? previous = null;

        for (var index = 0; index < ordered.Length; index++)
        {
            var summary = ordered[index];

            EnsureSummaryIdentity(
                lot,
                assignment,
                summary);

            if (!identifiers.Add(summary.Id))
            {
                throw IntegrityConflict(
                    "Duplicate stocking summary identity.");
            }

            var expectedRevision = checked(index + 1);

            if (summary.Revision != expectedRevision)
            {
                throw IntegrityConflict(
                    "The summary revision sequence is inconsistent.");
            }

            EnsureLifecycleMetadata(
                assignment,
                summary);

            // Every revision preceding the latest revision
            // must have reached a terminal rejection state.
            if (index < ordered.Length - 1 &&
                summary.Status !=
                    CrabLotStockingSummaryStatuses.Rejected)
            {
                throw IntegrityConflict(
                    "A non-rejected summary cannot precede " +
                    "another summary revision.");
            }

            if (previous is not null)
            {
                if (previous.Status !=
                        CrabLotStockingSummaryStatuses.Rejected ||
                    !previous.ReviewedAt.HasValue ||
                    summary.CreatedAt <
                        previous.ReviewedAt.Value)
                {
                    throw IntegrityConflict(
                        "The summary revision chronology " +
                        "is inconsistent.");
                }
            }

            switch (summary.Status)
            {
                case CrabLotStockingSummaryStatuses.Draft:
                    workingDraft = summary;
                    break;

                case CrabLotStockingSummaryStatuses.Submitted:
                    pendingSubmission = summary;
                    break;

                case CrabLotStockingSummaryStatuses.Approved:
                    approvedSummary = summary;
                    break;

                case CrabLotStockingSummaryStatuses.Rejected:
                    break;

                default:
                    throw IntegrityConflict(
                        "Unsupported stocking summary status.");
            }

            previous = summary;
        }

        EnsureWorkflowCompatibility(
            lot,
            assignment,
            ordered.Length,
            workingDraft,
            pendingSubmission,
            approvedSummary);

        return new CrabLotStockingSummaryRevisionContext(
            Array.AsReadOnly(ordered),
            workingDraft,
            pendingSubmission,
            approvedSummary);
    }

    private static void EnsureCanonicalScope(
        CrabLot lot,
        CrabLotStockingAssignment assignment)
    {
        if (lot.Id == Guid.Empty ||
            assignment.Id == Guid.Empty ||
            assignment.CrabLotId != lot.Id ||
            assignment.InspectionReportId == Guid.Empty ||
            assignment.FarmingAreaId == Guid.Empty ||
            assignment.AssignedByUserId == Guid.Empty ||
            assignment.AssignedStaffUserId == Guid.Empty ||
            assignment.AssignedByUserId ==
                assignment.AssignedStaffUserId ||
            assignment.TargetQuantity <= 0 ||
            assignment.ConcurrencyVersion < 0L)
        {
            throw IntegrityConflict(
                "The canonical stocking assignment identity " +
                "is inconsistent.");
        }
    }

    private static void EnsureSummaryIdentity(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        CrabLotStockingSummary summary)
    {
        if (summary.Id == Guid.Empty ||
            summary.CrabLotId != lot.Id ||
            summary.StockingAssignmentId != assignment.Id ||
            summary.FarmingAreaId != assignment.FarmingAreaId ||
            summary.ResponsibleManagerId !=
                assignment.AssignedByUserId ||
            summary.GeneratedByUserId !=
                assignment.AssignedStaffUserId ||
            summary.Revision <= 0 ||
            summary.ConcurrencyVersion < 0L)
        {
            throw IntegrityConflict(
                "A stocking summary does not match " +
                "the canonical stocking assignment.");
        }

        if (!CrabLotStockingSummaryStatuses.IsValid(
                summary.Status))
        {
            throw IntegrityConflict(
                "A stocking summary contains an invalid status.");
        }

        if (!IsValidUtcTimestamp(summary.CreatedAt) ||
            !assignment.StartedAt.HasValue ||
            summary.CreatedAt < assignment.StartedAt.Value)
        {
            throw IntegrityConflict(
                "A stocking summary contains invalid " +
                "creation metadata.");
        }
    }

    private static void EnsureLifecycleMetadata(
        CrabLotStockingAssignment assignment,
        CrabLotStockingSummary summary)
    {
        // Validate lifecycle metadata independently from
        // snapshot contents and current canonical source.
        //
        // A semantically invalid submitted payload must
        // remain rejectable by the responsible Manager.

        if (summary.Status ==
            CrabLotStockingSummaryStatuses.Draft)
        {
            if (summary.SubmittedByUserId.HasValue ||
                summary.SubmittedAt.HasValue ||
                summary.ReviewedByUserId.HasValue ||
                summary.ReviewedAt.HasValue ||
                summary.ReviewNotes is not null)
            {
                throw IntegrityConflict(
                    "A working draft contains submission " +
                    "or review metadata.");
            }

            if (!IsValidUtcTimestamp(summary.GeneratedAt) ||
                summary.GeneratedAt < summary.CreatedAt)
            {
                throw IntegrityConflict(
                    "A working draft contains invalid " +
                    "generation metadata.");
            }

            if (summary.InvalidatedAt.HasValue &&
                !IsValidUtcTimestamp(
                    summary.InvalidatedAt.Value))
            {
                throw IntegrityConflict(
                    "A working draft contains invalid " +
                    "invalidation metadata.");
            }

            return;
        }

        if (summary.SubmittedByUserId !=
                assignment.AssignedStaffUserId ||
            summary.SubmittedAt is not DateTime submittedAt ||
            !IsValidUtcTimestamp(submittedAt) ||
            submittedAt < summary.CreatedAt)
        {
            throw IntegrityConflict(
                "A historical summary contains invalid " +
                "submission metadata.");
        }

        if (summary.Status ==
            CrabLotStockingSummaryStatuses.Submitted)
        {
            if (summary.ReviewedByUserId.HasValue ||
                summary.ReviewedAt.HasValue ||
                summary.ReviewNotes is not null)
            {
                throw IntegrityConflict(
                    "A pending summary already contains " +
                    "review metadata.");
            }

            return;
        }

        if (summary.ReviewedByUserId !=
                assignment.AssignedByUserId ||
            summary.ReviewedAt is not DateTime reviewedAt ||
            !IsValidUtcTimestamp(reviewedAt) ||
            reviewedAt < submittedAt)
        {
            throw IntegrityConflict(
                "A reviewed summary contains invalid " +
                "review metadata.");
        }

        if (summary.ReviewNotes is
            {
                Length: >
                    CrabLotStockingSummary.MaxReviewNotesLength
            })
        {
            throw IntegrityConflict(
                "A reviewed summary contains excessive " +
                "review notes.");
        }

        if (summary.Status ==
                CrabLotStockingSummaryStatuses.Rejected &&
            string.IsNullOrWhiteSpace(summary.ReviewNotes))
        {
            throw IntegrityConflict(
                "A rejected summary is missing " +
                "its rejection reason.");
        }
    }

    private static void EnsureWorkflowCompatibility(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        int historyCount,
        CrabLotStockingSummary? workingDraft,
        CrabLotStockingSummary? pendingSubmission,
        CrabLotStockingSummary? approvedSummary)
    {
        switch (assignment.Status)
        {
            case CrabLotStockingAssignmentStatus.Assigned:

                if (lot.Status != CrabLotStatuses.Allocating ||
                    lot.ClosedAt.HasValue ||
                    lot.StockedAt.HasValue ||
                    assignment.StartedAt.HasValue ||
                    historyCount != 0)
                {
                    throw IntegrityConflict(
                        "An unstarted stocking assignment " +
                        "has an inconsistent summary lifecycle.");
                }

                return;

            case CrabLotStockingAssignmentStatus.InProgress:

                EnsureStartedWorkflow(lot, assignment);

                if (lot.Status != CrabLotStatuses.Allocating ||
                    lot.ClosedAt.HasValue ||
                    pendingSubmission is not null ||
                    approvedSummary is not null)
                {
                    throw IntegrityConflict(
                        "An active stocking assignment " +
                        "has an inconsistent summary lifecycle.");
                }

                return;

            case CrabLotStockingAssignmentStatus.SummarySubmitted:

                EnsureStartedWorkflow(lot, assignment);

                if (lot.Status !=
                        CrabLotStatuses.PendingApproval ||
                    lot.ClosedAt.HasValue ||
                    pendingSubmission is null ||
                    workingDraft is not null ||
                    approvedSummary is not null)
                {
                    throw IntegrityConflict(
                        "A pending stocking assignment " +
                        "requires one submitted summary.");
                }

                return;

            case CrabLotStockingAssignmentStatus.Completed:

                EnsureStartedWorkflow(lot, assignment);

                if (lot.Status != CrabLotStatuses.Completed ||
                    approvedSummary is null ||
                    workingDraft is not null ||
                    pendingSubmission is not null)
                {
                    throw IntegrityConflict(
                        "A completed canonical stocking " +
                        "assignment requires an approved summary.");
                }

                return;

            default:

                throw IntegrityConflict(
                    "Unsupported stocking assignment status.");
        }
    }

    private static void EnsureStartedWorkflow(
        CrabLot lot,
        CrabLotStockingAssignment assignment)
    {
        if (assignment.StartedAt is not DateTime startedAt ||
            lot.StockedAt is not DateTime stockedAt ||
            !IsValidUtcTimestamp(startedAt) ||
            !IsValidUtcTimestamp(stockedAt) ||
            startedAt != stockedAt)
        {
            throw IntegrityConflict(
                "The canonical stocking start timestamps " +
                "are inconsistent.");
        }
    }

    private static bool IsValidUtcTimestamp(
        DateTime timestamp) =>
        timestamp != default &&
        timestamp.Kind == DateTimeKind.Utc;

    private static AppException IntegrityConflict(
        string message) =>
        AppException.Conflict(message);
}
