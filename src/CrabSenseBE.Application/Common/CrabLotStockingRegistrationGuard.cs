using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents an authorized registration operation and its
/// persisted registration progress before mutation.
///
/// The context is valid only within the transaction in
/// which it was established.
/// </summary>
internal sealed record AuthorizedCrabLotRegistrationContext(
    AuthorizedCrabLotStockingStaffContext Stocking,
    int RegisteredQuantity,
    int RequestedQuantity)
{
    public int TargetQuantity =>
        Stocking.TargetQuantity;

    public int RemainingQuantity =>
        TargetQuantity - RegisteredQuantity;

    public int RegisteredQuantityAfterOperation =>
        checked(RegisteredQuantity + RequestedQuantity);

    public int RemainingQuantityAfterOperation =>
        TargetQuantity - RegisteredQuantityAfterOperation;
}

/// <summary>
/// Enforces registration-specific authorization,
/// expected concurrency versions, and canonical
/// registration target limits.
///
/// This guard must execute inside the caller's existing
/// serializable transaction and authorization coordination
/// boundary.
///
/// It does not create crabs, allocate boxes, advance
/// concurrency versions, or persist changes.
/// </summary>
internal sealed class CrabLotStockingRegistrationGuard
{
    public const int MaxBatchSize = 80;

    private readonly IUnitOfWork _uow;

    private readonly CrabLotStockingAuthorizationGuard
        _authorizationGuard;

    public CrabLotStockingRegistrationGuard(
        IUnitOfWork uow,
        CrabLotStockingAuthorizationGuard authorizationGuard)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        _authorizationGuard = authorizationGuard
            ?? throw new ArgumentNullException(
                nameof(authorizationGuard));
    }

    /// <summary>
    /// Requires an authorized active registration operation
    /// with sufficient remaining canonical registration target.
    ///
    /// Expected versions must be explicitly supplied
    /// by the caller.
    /// </summary>
    public async Task<AuthorizedCrabLotRegistrationContext>
        RequireRegistrationAsync(
            Guid crabLotId,
            int requestedQuantity,
            uint expectedLotVersion,
            long expectedAssignmentVersion,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Crab lot identifier is required.");
        }

        if (requestedQuantity < 1 ||
            requestedQuantity > MaxBatchSize)
        {
            throw AppException.BadRequest(
                $"Registration quantity must be between " +
                $"1 and {MaxBatchSize}.");
        }

        if (expectedAssignmentVersion < 0L)
        {
            throw AppException.BadRequest(
                "The expected stocking assignment " +
                "concurrency version cannot be negative.");
        }

        var stocking =
            await _authorizationGuard
                .RequireActiveAssignedStaffAsync(
                    crabLotId,
                    ct);

        var lot = stocking.Lot;
        var assignment = stocking.Assignment;

        if (lot.ConcurrencyVersion != expectedLotVersion)
        {
            throw AppException.Conflict(
                "The crab lot has changed since it was loaded. " +
                "Reload the current crab lot state before " +
                "submitting again.");
        }

        if (assignment.ConcurrencyVersion !=
            expectedAssignmentVersion)
        {
            throw AppException.Conflict(
                "The stocking assignment has changed since " +
                "it was loaded. Reload the current stocking " +
                "assignment state before submitting again.");
        }

        CrabLotStockingEligibilityGuard
            .EnsureLotVersionCanAdvance(lot);

        if (assignment.ConcurrencyVersion < 0L ||
            assignment.ConcurrencyVersion == long.MaxValue)
        {
            throw AppException.Conflict(
                "The stocking assignment concurrency " +
                "version cannot be advanced.");
        }

        if (stocking.TargetQuantity <= 0 ||
            assignment.TargetQuantity != stocking.TargetQuantity)
        {
            throw AppException.Conflict(
                "The canonical registration target is invalid.");
        }

        // Count registered individuals, not active allocations
        // or only currently living crabs.
        var registeredQuantity =
            await _uow.Crabs.CountAsync(
                crab => crab.CrabLotId == lot.Id &&
                    (crab.InitialStockingAssignmentId == assignment.Id ||
                     crab.InitialStockingAssignmentId == null && stocking.Eligibility.AreaTargets == null),
                ct);

        if (registeredQuantity < 0 ||
            registeredQuantity > stocking.TargetQuantity)
        {
            throw AppException.Conflict(
                "The crab lot contains inconsistent " +
                "registration progress.");
        }

        var remainingQuantity =
            stocking.TargetQuantity - registeredQuantity;

        if (requestedQuantity > remainingQuantity)
        {
            throw AppException.Conflict(
                $"Registration exceeds the remaining " +
                $"stocking target. Remaining: " +
                $"{remainingQuantity}.");
        }

        ct.ThrowIfCancellationRequested();

        return new AuthorizedCrabLotRegistrationContext(
            stocking,
            registeredQuantity,
            requestedQuantity);
    }
}
