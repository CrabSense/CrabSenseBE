
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Domain.Rules;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents a crab lot that has satisfied the common
/// pre-start stocking eligibility requirements.
///
/// Current actor authorization, stocking assignment state,
/// expected assignment version, and available box capacity
/// must be validated separately.
/// </summary>
internal sealed record EligibleCrabLotStockingContext(
    CrabLot Lot,
    AcceptedCrabLotInspectionContext AcceptedInspection)
{
    public Guid CrabLotId =>
        Lot.Id;

    public Guid InspectionReportId =>
        AcceptedInspection.InspectionReportId;

    public Guid ResponsibleManagerId =>
        AcceptedInspection.ResponsibleManagerId;

    public int TargetQuantity =>
        AcceptedInspection.TargetQuantity;
}

/// <summary>
/// Enforces common crab lot eligibility requirements before
/// stocking assignment creation, reassignment, or Start Stocking.
///
/// This guard does not authorize the current actor, reserve
/// boxes, create stocking assignments, or modify persisted state.
///
/// Mutation-related validation must execute inside the
/// caller's existing serializable transaction.
/// </summary>
internal sealed class CrabLotStockingEligibilityGuard
{
    private readonly IUnitOfWork _uow;

    private readonly CrabLotAcceptedInspectionResolver
        _inspectionResolver;

    public CrabLotStockingEligibilityGuard(
        IUnitOfWork uow)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        _inspectionResolver =
            new CrabLotAcceptedInspectionResolver(uow);
    }

    /// <summary>
    /// Resolves the validated pre-start stocking context.
    ///
    /// Requires an open, unstocked Allocating lot with
    /// a valid canonical accepted Good inspection and
    /// no previously registered crabs.
    /// </summary>
    public async Task<EligibleCrabLotStockingContext>
        RequirePreStartEligibilityAsync(
            CrabLot lot,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lot);

        ct.ThrowIfCancellationRequested();

        EnsurePreStartLotState(lot);

        // Version advancement is validated by the mutation service.
        // An identical reassignment may complete without changing
        // the persisted lot concurrency version.

        await EnsureNoExistingCrabsAsync(
            lot.Id,
            ct);

        var acceptedInspection =
            await _inspectionResolver.ResolveAsync(
                lot,
                ct);

        if (acceptedInspection.CrabLotId != lot.Id ||
            acceptedInspection.InspectionAssignmentId ==
                Guid.Empty ||
            acceptedInspection.InspectionReportId ==
                Guid.Empty ||
            acceptedInspection.ResponsibleManagerId ==
                Guid.Empty ||
            acceptedInspection.TargetQuantity <= 0)
        {
            throw AppException.Conflict(
                "The accepted inspection does not provide a valid stocking context.");
        }

        ct.ThrowIfCancellationRequested();

        return new EligibleCrabLotStockingContext(
            lot,
            acceptedInspection);
    }

    /// <summary>
    /// Validates common pre-start lot lifecycle conditions.
    ///
    /// The canonical Allocating status is required.
    /// Legacy status aliases do not establish eligibility
    /// for the new stocking authorization workflow.
    /// </summary>
    private static void EnsurePreStartLotState(
        CrabLot lot)
    {
        if (lot.Id == Guid.Empty)
        {
            throw AppException.Conflict(
                "The crab lot identifier is invalid.");
        }

        if (lot.ClosedAt.HasValue)
        {
            throw AppException.Conflict(
                "A closed crab lot cannot participate in stocking operations.");
        }

        if (lot.StockedAt.HasValue)
        {
            throw AppException.Conflict(
                "Stocking has already started for this crab lot.");
        }

        if (!string.Equals(
                lot.Status,
                CrabLotStatuses.Allocating,
                StringComparison.Ordinal))
        {
            throw AppException.Conflict(
                "Stocking requires a crab lot in the Allocating state.");
        }

        if (!CrabLotWorkflowRules.CanStartStocking(lot))
        {
            throw AppException.Conflict(
                "The crab lot is not eligible for stocking.");
        }

        if (lot.Quantity <= 0 ||
            lot.DeadOnArrival < 0 ||
            lot.DeadOnArrival > lot.Quantity)
        {
            throw AppException.Conflict(
                "The crab lot contains invalid declared inbound quantities.");
        }
    }

    /// <summary>
    /// Prevents legacy crab registration activity from
    /// bypassing the new stocking authorization workflow.
    /// </summary>
    private async Task EnsureNoExistingCrabsAsync(
        Guid crabLotId,
        CancellationToken ct)
    {
        var hasRegisteredCrabs =
            await _uow.Crabs.AnyAsync(
                crab => crab.CrabLotId == crabLotId,
                ct);

        if (hasRegisteredCrabs)
        {
            throw AppException.Conflict(
                "The crab lot already contains registered crabs. " +
                "Existing registration activity must be resolved before stocking.");
        }
    }

    /// <summary>
    /// Validates the application-managed unsigned lot
    /// concurrency version before a stocking mutation.
    ///
    /// This method does not advance the version.
    /// </summary>
    internal static void EnsureLotVersionCanAdvance(
        CrabLot lot)
    {
        ArgumentNullException.ThrowIfNull(lot);

        if (lot.ConcurrencyVersion == uint.MaxValue)
        {
            throw AppException.Conflict(
                "The crab lot concurrency version cannot be advanced.");
        }
    }
}
