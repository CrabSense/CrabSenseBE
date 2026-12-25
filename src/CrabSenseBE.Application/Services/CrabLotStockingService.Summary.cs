
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Resolves the current working draft from all canonical
    /// summary revisions.
    ///
    /// This overload is shared by registration correction
    /// and other callers that have not resolved history yet.
    /// </summary>
    private static CrabLotStockingSummary?
        ResolveWorkingSummaryForCorrection(
            IReadOnlyCollection<CrabLotStockingSummary>
                existingSummaries,
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            long? expectedSummaryVersion)
    {
        var revisionContext =
            CrabLotStockingSummaryRevisionResolver.Resolve(
                lot,
                assignment,
                existingSummaries);

        return ResolveWorkingSummaryForCorrection(
            revisionContext,
            lot,
            assignment,
            expectedSummaryVersion);
    }

    /// <summary>
    /// Selects only the current working draft from a validated
    /// revision context and enforces its expected version.
    ///
    /// Historical submitted and reviewed records are never
    /// returned as working mutation targets.
    /// </summary>
    private static CrabLotStockingSummary?
        ResolveWorkingSummaryForCorrection(
            CrabLotStockingSummaryRevisionContext revisionContext,
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            long? expectedSummaryVersion)
    {
        if (assignment.Status !=
                CrabLotStockingAssignmentStatus.InProgress ||
            lot.Status != CrabLotStatuses.Allocating ||
            lot.ClosedAt.HasValue ||
            revisionContext.PendingSubmission is not null ||
            revisionContext.ApprovedSummary is not null)
        {
            throw AppException.Conflict(
                "A working summary mutation requires " +
                "an active stocking workflow.");
        }

        var summary = revisionContext.WorkingDraft;

        if (summary is null)
        {
            if (expectedSummaryVersion.HasValue)
            {
                throw AppException.Conflict(
                    "The expected working stocking summary " +
                    "no longer exists.");
            }

            return null;
        }

        EnsureWorkingSummaryIdentity(
            summary,
            lot,
            assignment);

        if (!expectedSummaryVersion.HasValue)
        {
            throw AppException.Conflict(
                "The working stocking summary already " +
                "exists. Its expected concurrency version " +
                "is required for mutation.");
        }

        EnsureExpectedSummaryVersion(
            summary,
            expectedSummaryVersion.Value);

        return summary;
    }

    /// <summary>
    /// Validates the identity and lifecycle of a working
    /// stocking summary without changing its state.
    /// </summary>
    private static void EnsureWorkingSummaryIdentity(
        CrabLotStockingSummary summary,
        CrabLot lot,
        CrabLotStockingAssignment assignment)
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
            throw AppException.Conflict(
                "The existing stocking summary does not " +
                "match the canonical stocking assignment.");
        }

        if (!string.Equals(
                summary.Status,
                CrabLotStockingSummaryStatuses.Draft,
                StringComparison.Ordinal) ||
            summary.SubmittedByUserId.HasValue ||
            summary.SubmittedAt.HasValue ||
            summary.ReviewedByUserId.HasValue ||
            summary.ReviewedAt.HasValue ||
            summary.ReviewNotes is not null)
        {
            throw AppException.Conflict(
                "Only an unsubmitted working stocking " +
                "summary may be regenerated.");
        }

        if (summary.GeneratedAt == default ||
            summary.GeneratedAt.Kind != DateTimeKind.Utc ||
            summary.CreatedAt == default ||
            summary.CreatedAt.Kind != DateTimeKind.Utc ||
            summary.GeneratedAt < summary.CreatedAt ||
            (summary.InvalidatedAt.HasValue &&
             summary.InvalidatedAt.Value.Kind !=
                DateTimeKind.Utc))
        {
            throw AppException.Conflict(
                "The working stocking summary contains " +
                "invalid generation metadata.");
        }

        // The existing checks preserve Application conflict
        // semantics. The Domain guard additionally protects
        // the working draft mutation boundary.
        summary.EnsureWorkingDraft();
    }

    private static void EnsureExpectedSummaryVersion(
        CrabLotStockingSummary summary,
        long expectedVersion)
    {
        if (expectedVersion < 0L)
        {
            throw AppException.BadRequest(
                "The expected summary concurrency " +
                "version cannot be negative.");
        }

        if (summary.ConcurrencyVersion != expectedVersion)
        {
            throw AppException.Conflict(
                "The stocking summary has changed since " +
                "it was loaded. Reload the current summary " +
                "before submitting again.");
        }
    }

    private static void EnsureSummaryVersionCanAdvance(
        CrabLotStockingSummary summary)
    {
        if (summary.ConcurrencyVersion < 0L ||
            summary.ConcurrencyVersion == long.MaxValue)
        {
            throw AppException.Conflict(
                "The stocking summary concurrency " +
                "version cannot be advanced.");
        }
    }

    /// <summary>
    /// Validates aggregate compatibility with the
    /// persisted numeric(14, 2) summary weight column.
    /// </summary>
    private static void ValidateSummaryAggregatePrecision(
        CrabLotStockingSummarySnapshot snapshot)
    {
        const decimal maxTotalInitialWeight =
            999999999999.99m;

        var total =
            snapshot.Measurements.TotalInitialWeightGram;

        if (total <= 0m ||
            total > maxTotalInitialWeight ||
            decimal.Round(total, 2) != total)
        {
            throw AppException.Conflict(
                "The canonical total initial weight " +
                "exceeds the supported summary precision.");
        }

        if (snapshot.DistinctInitialBoxCount <= 0 ||
            snapshot.DistinctInitialBoxCount >
                snapshot.Source.RegisteredQuantity)
        {
            throw AppException.Conflict(
                "The canonical initial box count is invalid.");
        }
    }


/// <summary>
/// Maps a successfully generated or regenerated
/// canonical stocking summary.
/// </summary>
    /// <summary>
    /// Maps a persisted stocking summary whose
    /// snapshot contents have been established as
    /// safe to expose by the caller.
    ///
    /// This mapper does not independently establish
    /// authorization or summary validity.
    /// </summary>
    private static CrabLotStockingSummaryDto
        MapStockingSummary(
            CrabLotStockingSummary summary,
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            int targetQuantity,
            int remainingQuantity,
            bool isStale)
    {
        using var document =
            JsonDocument.Parse(summary.SnapshotJson);

        return new CrabLotStockingSummaryDto
        {
            Id = summary.Id,

            CrabLotId = summary.CrabLotId,

            StockingAssignmentId =
                summary.StockingAssignmentId,

            InspectionReportId =
                assignment.InspectionReportId,

            FarmingAreaId =
                summary.FarmingAreaId,

            ResponsibleManagerId =
                summary.ResponsibleManagerId,

            GeneratedByUserId =
                summary.GeneratedByUserId,

            GeneratedAt =
                summary.GeneratedAt,

            Revision =
                summary.Revision,

            Status =
                summary.Status,

            TargetQuantity =
                targetQuantity,

            RegisteredCount =
                summary.RegisteredCount,

            RemainingQuantity =
                remainingQuantity,

            BoxCount =
                summary.BoxCount,

            TotalInitialWeightGram =
                summary.TotalInitialWeightGram,

            Snapshot =
                document.RootElement.Clone(),

            SourceFingerprint =
                summary.SourceFingerprint,

            Notes =
                summary.Notes,

            InvalidatedAt =
                summary.InvalidatedAt,

            IsStale =
                isStale,

            SubmittedByUserId =
                summary.SubmittedByUserId,

            SubmittedAt =
                summary.SubmittedAt,

            LotStatus =
                lot.Status,

            AssignmentStatus =
                assignment.Status.ToString(),

            StockedAt =
                lot.StockedAt,

            ClosedAt =
                lot.ClosedAt,

            LotConcurrencyVersion =
                lot.ConcurrencyVersion,

            AssignmentConcurrencyVersion =
                assignment.ConcurrencyVersion,

            SummaryConcurrencyVersion =
                summary.ConcurrencyVersion,

            CreatedAt =
                summary.CreatedAt,

            UpdatedAt =
                summary.UpdatedAt
        };
    }

}
