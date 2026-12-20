using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents an authorized review of the exact pending
/// stocking summary revision.
///
/// This context must only be consumed within the same
/// serializable transaction that established it.
///
/// It does not establish full snapshot validity.
/// </summary>
internal sealed class
    AuthorizedCrabLotStockingSummaryReviewContext
{
    internal AuthorizedCrabLotStockingSummaryReviewContext(
        AuthorizedCrabLotStockingReadContext authorization,
        CrabLotStockingSummary summary)
    {
        Authorization = authorization;
        Summary = summary;

        LotConcurrencyVersion =
            authorization.Lot.ConcurrencyVersion;

        AssignmentConcurrencyVersion =
            authorization.Assignment.ConcurrencyVersion;

        SummaryConcurrencyVersion =
            summary.ConcurrencyVersion;
    }

    internal AuthorizedCrabLotStockingReadContext
        Authorization { get; }

    internal AppUser Manager => Authorization.Actor;

    internal Guid FarmAdministratorId =>
        Authorization.FarmAdministratorId;

    internal CrabLot Lot =>
        Authorization.Lot;

    internal CrabLotStockingAssignment Assignment =>
        Authorization.Assignment;

    internal AcceptedCrabLotInspectionContext
        AcceptedInspection =>
            Authorization.AcceptedInspection;

    internal CrabLotStockingSummary Summary { get; }

    internal uint LotConcurrencyVersion { get; }

    internal long AssignmentConcurrencyVersion { get; }

    internal long SummaryConcurrencyVersion { get; }
}

/// <summary>
/// Establishes mutation authorization for approval or
/// rejection of the canonical pending stocking summary.
///
/// Existing read authorization provides persisted actor,
/// ownership, whole-lot scope and inspection provenance.
/// Dedicated review checks are mandatory in addition.
///
/// Historical Staff activity is not a review prerequisite.
/// </summary>
internal sealed class
    CrabLotStockingSummaryReviewAuthorizationGuard
{
    private readonly IUnitOfWork _uow;

    private readonly CrabLotStockingReadAuthorizationGuard
        _readAuthorization;

    internal CrabLotStockingSummaryReviewAuthorizationGuard(
        IUnitOfWork uow,
        CrabLotStockingReadAuthorizationGuard readAuthorization)
    {
        _uow = uow ??
            throw new ArgumentNullException(nameof(uow));

        _readAuthorization = readAuthorization ??
            throw new ArgumentNullException(
                nameof(readAuthorization));
    }

    internal async Task<
        AuthorizedCrabLotStockingSummaryReviewContext>
        RequireReviewAccessAsync(
            Guid crabLotId,
            Guid summaryId,
            uint expectedLotVersion,
            long expectedAssignmentVersion,
            long expectedSummaryVersion,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty ||
            summaryId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot and stocking summary " +
                "identifiers are required.");
        }

        if (expectedAssignmentVersion < 0L ||
            expectedSummaryVersion < 0L)
        {
            throw AppException.BadRequest(
                "Expected concurrency versions " +
                "cannot be negative.");
        }

        // Resolve the requested lot summary's anchor before authorizing the
        // review. A lot may have several area assignments.
        var requestedSummary = await _uow.CrabLotStockingSummaries.GetByIdAsync(summaryId, ct);
        if (requestedSummary is null || requestedSummary.CrabLotId != crabLotId)
            throw AppException.NotFound("CrabLotStockingSummary");
        var anchor = await _uow.CrabLotStockingAssignments.GetByIdAsync(
            requestedSummary.StockingAssignmentId, ct)
            ?? throw AppException.Conflict("Không tìm thấy phân công của tổng kết.");
        if (anchor.CrabLotId != crabLotId)
            throw AppException.Conflict("Phân công không thuộc lô.");
        var authorization =
            await _readAuthorization.RequireReadAccessAsync(
                crabLotId, ct, anchor.FarmingAreaId);

        var manager = authorization.Actor;
        var lot = authorization.Lot;
        var assignment = authorization.Assignment;

        // Read access is not sufficient for review.
        // The actor must be the active responsible Manager.

        if (!manager.IsActive ||
            manager.Role != UserRole.FarmManager ||
            manager.Id == Guid.Empty ||
            authorization.FarmAdministratorId == Guid.Empty ||
            assignment.AssignedByUserId != manager.Id)
        {
            throw AppException.Forbidden(
                "Only the active responsible Manager may " +
                "review the stocking summary.");
        }

        if (lot.Id != crabLotId ||
            assignment.CrabLotId != lot.Id)
        {
            throw AppException.Conflict(
                "The canonical review assignment identity " +
                "is inconsistent.");
        }

        if (lot.ConcurrencyVersion != expectedLotVersion ||
            assignment.ConcurrencyVersion !=
                expectedAssignmentVersion)
        {
            throw AppException.Conflict(
                "The stocking workflow has changed. " +
                "Reload the current workflow before review.");
        }

        if (lot.ClosedAt.HasValue ||
            lot.Status != CrabLotStatuses.PendingApproval ||
            assignment.Status !=
                CrabLotStockingAssignmentStatus.SummarySubmitted)
        {
            throw AppException.Conflict(
                "Review requires an open crab lot with " +
                "a submitted stocking assignment.");
        }

        var summaries = (
            await _uow.CrabLotStockingSummaries.FindAsync(
                item =>
                    item.CrabLotId == lot.Id ||
                    item.StockingAssignmentId == assignment.Id,
                ct))
            .ToArray();

        var revisions =
            CrabLotStockingSummaryRevisionResolver.Resolve(
                lot,
                assignment,
                summaries);

        var summary = revisions.PendingSubmission;

        if (summary is null ||
            summary.Id != summaryId)
        {
            throw AppException.Conflict(
                "The requested summary is not the " +
                "canonical pending review revision.");
        }

        if (summary.ResponsibleManagerId != manager.Id)
        {
            throw AppException.Conflict(
                "The submitted summary responsibility " +
                "is inconsistent.");
        }

        if (summary.ConcurrencyVersion !=
            expectedSummaryVersion)
        {
            throw AppException.Conflict(
                "The submitted summary has changed. " +
                "Reload the current revision before review.");
        }

        // Fail before mutation if any of the three
        // concurrency versions cannot be advanced.

        if (lot.ConcurrencyVersion == uint.MaxValue ||
            assignment.ConcurrencyVersion < 0L ||
            assignment.ConcurrencyVersion == long.MaxValue ||
            summary.ConcurrencyVersion < 0L ||
            summary.ConcurrencyVersion == long.MaxValue)
        {
            throw AppException.Conflict(
                "The stocking review concurrency versions " +
                "cannot be advanced.");
        }

        ct.ThrowIfCancellationRequested();

        // Deliberately do not validate current Staff
        // membership, current registration fingerprint,
        // snapshot contents or aggregate payload here.
        //
        // Approval requires additional full integrity
        // evaluation. Rejection must remain possible
        // for a semantically invalid submitted payload.

        return new
            AuthorizedCrabLotStockingSummaryReviewContext(
                authorization,
                summary);
    }
}
