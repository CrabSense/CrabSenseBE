
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Common;

internal static partial class CrabLotStockingSummaryValidator
{
    /// <summary>
    /// Evaluates a persisted working stocking summary
    /// against the current canonical registration source.
    ///
    /// The caller must establish authorization, accepted
    /// inspection provenance, and the required transaction
    /// consistency boundary before invoking this method.
    ///
    /// This method never generates, regenerates, submits,
    /// approves, or modifies a stocking summary.
    /// </summary>
    internal static Task<
        CrabLotStockingSummaryValidityResult>
        EvaluateAsync(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingSummary? summary,
            CrabLotStockingSummarySourceResolver sourceResolver,
            DateTime evaluatedAt,
            CancellationToken ct = default)
    {
        return EvaluateCoreAsync(
            lot,
            assignment,
            summary,
            sourceResolver,
            evaluatedAt,
            submitted: false,
            ct: ct);
    }

    /// <summary>
    /// Revalidates a submitted revision against its stored
    /// snapshot and the current canonical registration source.
    ///
    /// Authorization and exact revision resolution must
    /// already have been established by the caller.
    ///
    /// Only a Valid result permits Manager approval.
    /// Rejection must not require this evaluation to succeed.
    /// </summary>
    internal static Task<
        CrabLotStockingSummaryValidityResult>
        EvaluateSubmittedAsync(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingSummary? summary,
            CrabLotStockingSummarySourceResolver sourceResolver,
            DateTime evaluatedAt,
            CancellationToken ct = default)
    {
        return EvaluateCoreAsync(
            lot,
            assignment,
            summary,
            sourceResolver,
            evaluatedAt,
            submitted: true,
            ct: ct);
    }

    private static async Task<
        CrabLotStockingSummaryValidityResult>
        EvaluateCoreAsync(
            CrabLot lot,
            CrabLotStockingAssignment assignment,
            CrabLotStockingSummary? summary,
            CrabLotStockingSummarySourceResolver sourceResolver,
            DateTime evaluatedAt,
            bool submitted,
            CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lot);

        ArgumentNullException.ThrowIfNull(assignment);

        ArgumentNullException.ThrowIfNull(sourceResolver);

        ct.ThrowIfCancellationRequested();

        var structuralFailure = submitted
            ? ValidateSubmittedStructure(
                lot,
                assignment,
                summary,
                evaluatedAt)
            : ValidateStructure(
                lot,
                assignment,
                summary,
                evaluatedAt);

        if (structuralFailure is not null)
        {
            return structuralFailure;
        }

        // ValidateStructure guarantees that a summary
        // exists when structural validation succeeds.
        var workingSummary = summary!;

        var snapshotFailure =
            ValidateStoredSnapshot(
                lot,
                assignment,
                workingSummary,
                evaluatedAt);

        if (snapshotFailure is not null)
        {
            return snapshotFailure;
        }

        CrabLotStockingSummarySource currentSource;

        try
        {
            currentSource =
                await sourceResolver.ResolveAsync(
                    lot,
                    assignment,
                    ct);
        }
        catch (AppException exception)
            when (exception.StatusCode == 409)
        {
            // A canonical source business conflict is
            // an integrity failure, not an authorization
            // failure or transient infrastructure failure.
            return CrabLotStockingSummaryValidityResult
                .Invalid(
                    CrabLotStockingSummaryValidityIssue
                        .CanonicalSourceUnavailable,
                    "The current canonical registration " +
                    "source could not be verified.",
                    evaluatedAt);
        }

        ct.ThrowIfCancellationRequested();

        // Explicit invalidation takes precedence over
        // fingerprint equality. A correction followed
        // by a reversal still requires regeneration.
        if (workingSummary.InvalidatedAt.HasValue)
        {
            return CrabLotStockingSummaryValidityResult
                .Stale(
                    CrabLotStockingSummaryValidityIssue
                        .ExplicitlyInvalidated,
                    "The stocking summary has been " +
                    "invalidated and requires regeneration.",
                    evaluatedAt);
        }

        return EvaluateCurrentFingerprint(
            workingSummary,
            currentSource,
            evaluatedAt);
    }

    /// <summary>
    /// Evaluates freshness using an authoritative
    /// canonical source resolved inside the caller's
    /// consistency boundary.
    /// </summary>
    private static CrabLotStockingSummaryValidityResult
        EvaluateCurrentFingerprint(
            CrabLotStockingSummary summary,
            CrabLotStockingSummarySource currentSource,
            DateTime evaluatedAt)
    {
        var currentFingerprint =
            CrabLotStockingSummaryFingerprint
                .ComputeFingerprint(currentSource);

        if (!string.Equals(
                summary.SourceFingerprint,
                currentFingerprint,
                StringComparison.Ordinal))
        {
            return CrabLotStockingSummaryValidityResult
                .Stale(
                    CrabLotStockingSummaryValidityIssue
                        .SourceFingerprintMismatch,
                    "The canonical registration source " +
                    "has changed since summary generation.",
                    evaluatedAt);
        }

        return CrabLotStockingSummaryValidityResult
            .Valid(evaluatedAt);
    }
}
