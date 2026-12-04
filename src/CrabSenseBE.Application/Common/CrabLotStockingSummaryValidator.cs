using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Evaluates canonical stocking summary validity without
/// modifying persisted entities or workflow states.
///
/// Authorization, canonical source resolution, and the
/// required consistency boundary remain the caller's
/// responsibility.
/// </summary>
internal static partial class CrabLotStockingSummaryValidator
{
    private const int FingerprintLength = 64;

    /// <summary>
    /// Evaluates the structural integrity of a working
    /// stocking summary.
    ///
    /// A null result means that structural validation
    /// passed. It does not establish full summary validity.
    /// </summary>
    internal static CrabLotStockingSummaryValidityResult?
        ValidateStructure(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingSummary? summary,
            DateTime evaluatedAt)
    {
        return ValidateStructureCore(
            lot,
            assignment,
            summary,
            evaluatedAt,
            submitted: false);
    }

    /// <summary>
    /// Validates structural integrity for a pending
    /// submitted summary before Manager approval.
    ///
    /// This does not establish authorization or complete
    /// snapshot integrity, and must not be used as a
    /// mandatory rejection precondition.
    /// </summary>
    internal static CrabLotStockingSummaryValidityResult?
        ValidateSubmittedStructure(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingSummary? summary,
            DateTime evaluatedAt)
    {
        return ValidateStructureCore(
            lot,
            assignment,
            summary,
            evaluatedAt,
            submitted: true);
    }

    private static CrabLotStockingSummaryValidityResult?
        ValidateStructureCore(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingSummary? summary,
            DateTime evaluatedAt,
            bool submitted)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);

        EnsureEvaluationTimestamp(evaluatedAt);

        if (!IsWorkflowEligible(
                lot,
                assignment,
                submitted))
        {
            return CrabLotStockingSummaryValidityResult
                .Ineligible(evaluatedAt);
        }

        if (summary is null)
        {
            return CrabLotStockingSummaryValidityResult
                .Missing(evaluatedAt);
        }

        if (!HasValidSummaryIdentity(
                lot,
                assignment,
                summary))
        {
            return CrabLotStockingSummaryValidityResult.Invalid(
                CrabLotStockingSummaryValidityIssue
                    .SummaryIdentityMismatch,
                "The stocking summary identity is inconsistent.",
                evaluatedAt);
        }

        if (!HasValidGenerationMetadata(
                lot,
                assignment,
                summary,
                evaluatedAt,
                submitted))
        {
            return CrabLotStockingSummaryValidityResult.Invalid(
                CrabLotStockingSummaryValidityIssue
                    .InvalidGenerationMetadata,
                "The stocking summary generation metadata is invalid.",
                evaluatedAt);
        }

        if (!HasValidFingerprintFormat(
                summary.SourceFingerprint))
        {
            return CrabLotStockingSummaryValidityResult.Invalid(
                CrabLotStockingSummaryValidityIssue
                    .InvalidSourceFingerprint,
                "The stored stocking summary fingerprint is invalid.",
                evaluatedAt);
        }

        if (string.IsNullOrWhiteSpace(summary.SnapshotJson))
        {
            return CrabLotStockingSummaryValidityResult.Invalid(
                CrabLotStockingSummaryValidityIssue
                    .InvalidSnapshot,
                "The stored stocking summary snapshot is missing.",
                evaluatedAt);
        }

        if (!HasValidAggregateBounds(
                assignment,
                summary))
        {
            return CrabLotStockingSummaryValidityResult.Invalid(
                CrabLotStockingSummaryValidityIssue
                    .AggregateMismatch,
                "The stored stocking summary aggregates are invalid.",
                evaluatedAt);
        }

        // Full validity requires additional snapshot
        // and current canonical source verification.
        return null;
    }

    /// <summary>
    /// Determines whether the current workflow is
    /// structurally eligible for draft summary validation.
    ///
    /// This method does not establish authorization or
    /// accepted inspection provenance.
    /// </summary>
    private static bool IsWorkflowEligible(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        bool submitted)
    {
        return
            lot.Id != Guid.Empty &&

            assignment.Id != Guid.Empty &&

            assignment.CrabLotId == lot.Id &&

            (submitted
                ? lot.Status == CrabLotStatuses.PendingApproval &&
                  assignment.Status ==
                      CrabLotStockingAssignmentStatus.SummarySubmitted
                : lot.Status == CrabLotStatuses.Allocating &&
                  assignment.Status ==
                      CrabLotStockingAssignmentStatus.InProgress) &&

            lot.ClosedAt is null &&

            lot.StockedAt is DateTime stockedAt &&

            IsValidUtcTimestamp(stockedAt) &&

            assignment.StartedAt is DateTime startedAt &&

            IsValidUtcTimestamp(startedAt) &&

            startedAt == stockedAt &&

            assignment.TargetQuantity > 0;
    }

    /// <summary>
    /// Validates persisted summary relationships against
    /// the authoritative stocking assignment.
    /// </summary>
    private static bool HasValidSummaryIdentity(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        CrabLotStockingSummary summary)
    {
        return
            summary.Id != Guid.Empty &&

            summary.CrabLotId == lot.Id &&

            summary.StockingAssignmentId ==
                assignment.Id &&

            assignment.FarmingAreaId != Guid.Empty &&

            summary.FarmingAreaId ==
                assignment.FarmingAreaId &&

            assignment.AssignedByUserId != Guid.Empty &&

            summary.ResponsibleManagerId ==
                assignment.AssignedByUserId &&

            assignment.AssignedStaffUserId != Guid.Empty &&

            assignment.AssignedStaffUserId !=
                assignment.AssignedByUserId;
    }

    /// <summary>
    /// Validates working draft metadata without requiring
    /// the historical generator to remain active today.
    /// Current actor authorization is checked separately.
    /// </summary>
    private static bool HasValidGenerationMetadata(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        CrabLotStockingSummary summary,
        DateTime evaluatedAt,
        bool submitted)
    {
        if (summary.GeneratedByUserId == Guid.Empty ||
            summary.GeneratedByUserId !=
                assignment.AssignedStaffUserId ||
            summary.Revision <= 0 ||
            summary.ConcurrencyVersion < 0L ||
            !string.Equals(
                summary.Status,
                submitted
                    ? CrabLotStockingSummaryStatuses.Submitted
                    : CrabLotStockingSummaryStatuses.Draft,
                StringComparison.Ordinal))
        {
            return false;
        }

        // Neither a working draft nor a pending submitted
        // revision may contain completed review metadata.
        if (summary.ReviewedByUserId.HasValue ||
            summary.ReviewedAt.HasValue ||
            summary.ReviewNotes is not null)
        {
            return false;
        }

        if (submitted)
        {
            if (summary.SubmittedByUserId !=
                    assignment.AssignedStaffUserId ||
                summary.SubmittedByUserId !=
                    summary.GeneratedByUserId ||
                summary.SubmittedAt is not DateTime submittedAt ||
                !IsValidUtcTimestamp(submittedAt) ||
                submittedAt < summary.CreatedAt ||
                submittedAt < summary.GeneratedAt ||
                submittedAt > evaluatedAt ||
                summary.UpdatedAt is not DateTime submissionUpdate ||
                !IsValidUtcTimestamp(submissionUpdate) ||
                submissionUpdate < submittedAt ||
                submissionUpdate > evaluatedAt ||
                assignment.UpdatedAt is not DateTime assignmentUpdate ||
                !IsValidUtcTimestamp(assignmentUpdate) ||
                assignmentUpdate < submittedAt ||
                assignmentUpdate > evaluatedAt)
            {
                return false;
            }
        }
        else if (summary.SubmittedByUserId.HasValue ||
                 summary.SubmittedAt.HasValue)
        {
            return false;
        }

        if (!IsValidUtcTimestamp(summary.CreatedAt) ||
            !IsValidUtcTimestamp(summary.GeneratedAt))
        {
            return false;
        }

        if (summary.CreatedAt < lot.StockedAt!.Value ||
            summary.GeneratedAt < summary.CreatedAt ||
            summary.GeneratedAt > evaluatedAt)
        {
            return false;
        }

        if (summary.UpdatedAt is DateTime updatedAt &&
            (!IsValidUtcTimestamp(updatedAt) ||
             updatedAt < summary.GeneratedAt ||
             updatedAt > evaluatedAt))
        {
            return false;
        }

        if (summary.InvalidatedAt is DateTime invalidatedAt)
        {
            if (!IsValidUtcTimestamp(invalidatedAt) ||
                invalidatedAt < summary.GeneratedAt ||
                invalidatedAt > evaluatedAt ||
                summary.UpdatedAt is not DateTime lastUpdatedAt ||
                invalidatedAt > lastUpdatedAt)
            {
                return false;
            }
        }

        if (summary.Notes?.Length > 2000)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Requires the canonical lowercase SHA-256
    /// hexadecimal representation.
    /// </summary>
    private static bool HasValidFingerprintFormat(
        string? fingerprint)
    {
        if (string.IsNullOrEmpty(fingerprint) ||
            fingerprint.Length != FingerprintLength)
        {
            return false;
        }

        foreach (var character in fingerprint)
        {
            var isDigit =
                character is >= '0' and <= '9';

            var isLowercaseHexLetter =
                character is >= 'a' and <= 'f';

            if (!isDigit && !isLowercaseHexLetter)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Validates aggregate bounds independently of the
    /// stored snapshot contents.
    /// </summary>
    private static bool HasValidAggregateBounds(
        CrabLotStockingAssignment assignment,
        CrabLotStockingSummary summary)
    {
        const decimal MaxTotalInitialWeight =
            999999999999.99m;

        return
            summary.RegisteredCount > 0 &&

            summary.RegisteredCount ==
                assignment.TargetQuantity &&

            summary.BoxCount > 0 &&

            summary.BoxCount <= summary.RegisteredCount &&

            summary.TotalInitialWeightGram > 0m &&

            summary.TotalInitialWeightGram <=
                MaxTotalInitialWeight &&

            decimal.Round(
                summary.TotalInitialWeightGram,
                2) == summary.TotalInitialWeightGram;
    }

    private static bool IsValidUtcTimestamp(DateTime value)
    {
        return value != default &&
            value.Kind == DateTimeKind.Utc;
    }

    private static void EnsureEvaluationTimestamp(
        DateTime evaluatedAt)
    {
        if (!IsValidUtcTimestamp(evaluatedAt))
        {
            throw new ArgumentException(
                "Summary evaluation time must be a valid UTC timestamp.",
                nameof(evaluatedAt));
        }
    }
}
