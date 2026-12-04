
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents a canonical stocking summary that has
/// passed submission-readiness validation.
///
/// This context is valid only within the transaction
/// and authorization boundary in which it was issued.
///
/// It must never be cached or reused to authorize
/// submission in a subsequent transaction.
/// </summary>
internal sealed class
    CrabLotStockingSummarySubmissionContext
{
    internal CrabLotStockingSummarySubmissionContext(
        AuthorizedCrabLotStockingStaffContext authorization,
        CrabLotStockingSummary summary,
        CrabLotStockingSummaryValidityResult validity)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(validity);

        if (!validity.IsValid)
        {
            throw new InvalidOperationException(
                "A submission context requires a valid " +
                "canonical stocking summary.");
        }

        if (summary.Id == Guid.Empty ||

            summary.CrabLotId !=
                authorization.Lot.Id ||

            summary.StockingAssignmentId !=
                authorization.Assignment.Id ||

            summary.FarmingAreaId !=
                authorization.Assignment.FarmingAreaId ||

            summary.ResponsibleManagerId !=
                authorization.Assignment.AssignedByUserId ||

            summary.GeneratedByUserId !=
                authorization.Staff.Id ||

            authorization.Assignment.AssignedStaffUserId !=
                authorization.Staff.Id ||

            summary.InvalidatedAt.HasValue ||

            summary.SubmittedAt.HasValue ||

            summary.SubmittedByUserId.HasValue)
        {
            throw new InvalidOperationException(
                "The validated submission context " +
                "contains inconsistent canonical information.");
        }

        Authorization = authorization;

        Summary = summary;

        Validity = validity;

        EvaluatedAt = validity.EvaluatedAt;

        LotConcurrencyVersion =
            authorization.Lot.ConcurrencyVersion;

        AssignmentConcurrencyVersion =
            authorization.Assignment.ConcurrencyVersion;

        SummaryConcurrencyVersion =
            summary.ConcurrencyVersion;

        SourceFingerprint =
            summary.SourceFingerprint;
    }

    internal AuthorizedCrabLotStockingStaffContext
        Authorization { get; }

    internal CrabLotStockingSummary Summary { get; }

    internal CrabLotStockingSummaryValidityResult
        Validity { get; }

    internal CrabLot Lot =>
        Authorization.Lot;

    internal CrabLotStockingAssignment Assignment =>
        Authorization.Assignment;

    internal AppUser Staff =>
        Authorization.Staff;

    internal Guid FarmAdministratorId =>
        Authorization.FarmAdministratorId;

    internal DateTime EvaluatedAt { get; }

    internal uint LotConcurrencyVersion { get; }

    internal long AssignmentConcurrencyVersion { get; }

    internal long SummaryConcurrencyVersion { get; }

    internal string SourceFingerprint { get; }
}
