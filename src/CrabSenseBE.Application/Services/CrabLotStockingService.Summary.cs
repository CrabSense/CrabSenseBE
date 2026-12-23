
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Generates or explicitly regenerates a canonical
    /// stocking summary within the existing serializable
    /// stocking mutation boundary.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingSummaryDto>>
        GenerateStockingSummaryAsync(
            Guid crabLotId,
            GenerateCrabLotStockingSummaryRequest request,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return ExecuteStockingMutationAsync(
            transactionCt =>
                GenerateStockingSummaryCoreAsync(
                    crabLotId,
                    request,
                    transactionCt),
            ct);
    }

    private async Task<ApiResponse<CrabLotStockingSummaryDto>>
        GenerateStockingSummaryCoreAsync(
            Guid crabLotId,
            GenerateCrabLotStockingSummaryRequest request,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var notes = ValidateSummaryGenerationRequest(
            crabLotId,
            request);

        // Resolve current persisted Staff authorization
        // and canonical active stocking eligibility.
        var context =
            await _authorizationGuard
                .RequireActiveAssignedStaffAsync(
                    crabLotId,
                    ct);

        var lot = context.Lot;
        var assignment = context.Assignment;
        var staff = context.Staff;
        if (staff.Id != assignment.AssignedStaffUserId)
            throw AppException.Forbidden("Chỉ nhân viên phụ trách tổng kết của khu được tạo tổng kết.");

        EnsureExpectedLotVersion(
            lot,
            request.ExpectedLotVersion!.Value);

        EnsureExpectedAssignmentVersion(
            assignment,
            request.ExpectedAssignmentVersion!.Value);

        // Resolve every existing summary related to this
        // canonical assignment or crab lot.
        var existingSummaries = (
            await _uow.CrabLotStockingSummaries.FindAsync(
                summary =>
                    summary.StockingAssignmentId ==
                        assignment.Id ||
                    summary.CrabLotId == lot.Id,
                ct))
            .ToArray();

        var revisionContext =
            CrabLotStockingSummaryRevisionResolver.Resolve(
                lot,
                assignment,
                existingSummaries);

        var existingSummary =
            ResolveWorkingSummaryForGeneration(
                revisionContext,
                lot,
                assignment,
                request.ExpectedSummaryVersion);

        // Existing drafts retain their identity and revision.
        // A new working draft receives the next canonical
        // revision after all previously rejected records.
        var revision = existingSummary?.Revision ??
            revisionContext.RequireNextRevision();

        // Resolve all canonical registration information
        // from persisted crab and history records.
        var sourceResolver =
            new CrabLotStockingSummarySourceResolver(_uow);

        var source =
            await sourceResolver.ResolveAsync(
                lot,
                assignment,
                ct);

        var snapshot =
            CrabLotStockingSummaryFingerprint
                .CreateSnapshot(source);

        var snapshotJson =
            CrabLotStockingSummaryFingerprint
                .SerializeSnapshot(snapshot);

        var fingerprint =
            CrabLotStockingSummaryFingerprint
                .ComputeFingerprint(snapshot.Source);

        ValidateSummaryAggregatePrecision(snapshot);

        var now = DateTime.UtcNow;

        // Generation must not precede the current stocking
        // workflow, including the latest rejection or
        // subsequent effective registration correction.
        if (now == default ||
            now.Kind != DateTimeKind.Utc ||
            assignment.StartedAt is not DateTime startedAt ||
            startedAt == default ||
            startedAt.Kind != DateTimeKind.Utc ||
            now < startedAt ||
            assignment.UpdatedAt is not DateTime assignmentUpdatedAt ||
            assignmentUpdatedAt == default ||
            assignmentUpdatedAt.Kind != DateTimeKind.Utc ||
            now < assignmentUpdatedAt ||
            (lot.UpdatedAt.HasValue &&
             (lot.UpdatedAt.Value == default ||
              lot.UpdatedAt.Value.Kind != DateTimeKind.Utc ||
              now < lot.UpdatedAt.Value)))
        {
            throw AppException.Conflict(
                "Summary generation cannot precede " +
                "the latest stocking workflow mutation.");
        }

        // A new working revision may only follow a
        // completed historical rejection. Never create
        // a revision that the canonical resolver would
        // reject because its creation precedes review.
        if (existingSummary is null &&
            revisionContext.LatestSummary is
                CrabLotStockingSummary previousSummary)
        {
            if (previousSummary.Status !=
                    CrabLotStockingSummaryStatuses.Rejected ||
                previousSummary.ReviewedAt is not DateTime reviewedAt ||
                reviewedAt == default ||
                reviewedAt.Kind != DateTimeKind.Utc ||
                now < reviewedAt)
            {
                throw AppException.Conflict(
                    "A new stocking summary revision cannot " +
                    "precede the previous rejection.");
            }
        }

        var isRegeneration =
            existingSummary is not null;

        var summary = existingSummary ??
            new CrabLotStockingSummary
            {
                Id = Guid.NewGuid(),

                CrabLotId = lot.Id,

                StockingAssignmentId = assignment.Id,

                FarmingAreaId =
                    assignment.FarmingAreaId,

                ResponsibleManagerId =
                    assignment.AssignedByUserId,

                Revision = revision,

                Status =
                    CrabLotStockingSummaryStatuses.Draft,

                ConcurrencyVersion = 0L,

                CreatedAt = now
            };

        if (isRegeneration)
        {
            EnsureSummaryVersionCanAdvance(summary);

            if (now < summary.GeneratedAt ||
                (summary.InvalidatedAt.HasValue &&
                 now < summary.InvalidatedAt.Value) ||
                (summary.UpdatedAt.HasValue &&
                 now < summary.UpdatedAt.Value))
            {
                throw AppException.Conflict(
                    "Summary regeneration cannot precede " +
                    "the latest summary mutation.");
            }
        }

        // Replace the working snapshot using exclusively
        // server-resolved canonical source information.
        summary.GeneratedByUserId = staff.Id;
        summary.GeneratedAt = now;

        summary.RegisteredCount =
            source.RegisteredQuantity;

        summary.BoxCount =
            snapshot.DistinctInitialBoxCount;

        summary.TotalInitialWeightGram =
            snapshot.Measurements.TotalInitialWeightGram;

        summary.SnapshotJson = snapshotJson;

        summary.SourceFingerprint = fingerprint;

        summary.Notes = notes;

        // Only a successful explicit generation operation
        // may clear the working summary invalidation.
        summary.InvalidatedAt = null;

        if (isRegeneration)
        {
            summary.ConcurrencyVersion =
                checked(summary.ConcurrencyVersion + 1L);

            summary.UpdatedAt = now;

            _uow.CrabLotStockingSummaries.Update(summary);
        }
        else
        {
            await _uow.CrabLotStockingSummaries.AddAsync(
                summary,
                ct);
        }

        var auditAction = isRegeneration
            ? "REGENERATE_STOCKING_SUMMARY"
            : "GENERATE_STOCKING_SUMMARY";

        await WriteStockingAuditAsync(
            staff.Id,
            auditAction,
            lot,
            assignment,
            $"SummaryId={summary.Id}; " +
            $"Revision={summary.Revision}; " +
            $"RegisteredCount={summary.RegisteredCount}; " +
            $"BoxCount={summary.BoxCount}; " +
            $"SummaryVersion={summary.ConcurrencyVersion};",
            ct);

        // Summary persistence and audit logging must
        // succeed or roll back as one atomic operation.
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<CrabLotStockingSummaryDto>.Ok(
            MapGeneratedStockingSummary(
                summary,
                lot,
                assignment,
                source),
            isRegeneration
                ? "Stocking summary regenerated successfully."
                : "Stocking summary generated successfully.");
    }

    private static string? ValidateSummaryGenerationRequest(
        Guid crabLotId,
        GenerateCrabLotStockingSummaryRequest request)
    {
        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        if (!request.ExpectedLotVersion.HasValue ||
            !request.ExpectedAssignmentVersion.HasValue)
        {
            throw AppException.BadRequest(
                "Both expected workflow concurrency " +
                "versions are required.");
        }

        if (request.ExpectedAssignmentVersion < 0L ||
            request.ExpectedSummaryVersion < 0L)
        {
            throw AppException.BadRequest(
                "Expected concurrency versions " +
                "cannot be negative.");
        }

        if (request.Notes?.Length > 2000)
        {
            throw AppException.BadRequest(
                "Summary notes cannot exceed " +
                "2000 characters.");
        }

        return string.IsNullOrWhiteSpace(request.Notes)
            ? null
            : request.Notes.Trim();
    }

    /// <summary>
    /// Resolves the current working draft from all canonical
    /// summary revisions.
    ///
    /// This overload is shared by registration correction
    /// and other callers that have not resolved history yet.
    /// </summary>
    private static CrabLotStockingSummary?
        ResolveWorkingSummaryForGeneration(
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

        return ResolveWorkingSummaryForGeneration(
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
        ResolveWorkingSummaryForGeneration(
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
private static CrabLotStockingSummaryDto
    MapGeneratedStockingSummary(
        CrabLotStockingSummary summary,
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        CrabLotStockingSummarySource source)
{
    return MapStockingSummary(
        summary,
        lot,
        assignment,
        source.TargetQuantity,
        source.RemainingQuantity,
        isStale: false);
}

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
