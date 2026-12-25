using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

internal enum CrabLotBoxAllocationMode
{
    Manual = 1,
    Automatic = 2
}

/// <summary>
/// Resolves physical boxes for an authorized registration.
/// All operations must execute inside the caller's
/// serializable transaction.
/// </summary>
internal sealed class CrabLotRegistrationBoxAllocator
{
    private readonly IUnitOfWork _uow;

    private readonly CrabLotStockingCapacityGuard
        _capacityGuard;

    public CrabLotRegistrationBoxAllocator(
        IUnitOfWork uow,
        CrabLotStockingCapacityGuard capacityGuard)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));

        _capacityGuard = capacityGuard
            ?? throw new ArgumentNullException(
                nameof(capacityGuard));
    }

    /// <summary>
    /// Resolves one distinct eligible box per requested crab.
    /// No persistence or physical reservation occurs here.
    /// </summary>
    internal async Task<IReadOnlyList<Box>> AllocateAsync(
        AuthorizedCrabLotRegistrationContext context,
        CrabLotBoxAllocationMode mode,
        IReadOnlyList<Guid?> requestedBoxIds,
        Guid? farmingRowId = null,
        CancellationToken ct = default,
        Guid? stockingHoldId = null, bool replacingHold = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requestedBoxIds);

        ct.ThrowIfCancellationRequested();

        var assignment = context.Stocking.Assignment;
        var lot = context.Stocking.Lot;
        var quantity = context.RequestedQuantity;

        if (quantity < 1 ||
            quantity > CrabLotStockingRegistrationGuard.MaxBatchSize ||
            quantity > context.RemainingQuantity)
        {
            throw AppException.Conflict(
                "The registration quantity is invalid.");
        }

        if (requestedBoxIds.Count != quantity)
        {
            throw AppException.BadRequest(
                "The number of box requests must match " +
                "the registration quantity.");
        }

        if (assignment.CrabLotId != lot.Id ||
            assignment.FarmingAreaId == Guid.Empty ||
            assignment.Status !=
                CrabLotStockingAssignmentStatus.InProgress)
        {
            throw AppException.Conflict(
                "The stocking allocation context is invalid.");
        }

        if (farmingRowId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "The farming row identifier is invalid.");
        }

        switch (mode)
        {
            case CrabLotBoxAllocationMode.Manual:

                if (requestedBoxIds.Any(id =>
                    !id.HasValue || id.Value == Guid.Empty))
                {
                    throw AppException.BadRequest(
                        "Manual allocation requires a valid " +
                        "BoxId for every crab.");
                }

                if (requestedBoxIds.Distinct().Count() != quantity)
                {
                    throw AppException.BadRequest(
                        "Duplicate box identifiers are not allowed.");
                }

                break;

            case CrabLotBoxAllocationMode.Automatic:

                if (requestedBoxIds.Any(id => id.HasValue))
                {
                    throw AppException.BadRequest(
                        "Automatic allocation must not include " +
                        "manually selected box identifiers.");
                }

                break;

            default:

                throw AppException.BadRequest(
                    "The box allocation mode is invalid.");
        }

        await _capacityGuard
            .RequireOperationalExecutionAreaAsync(
                lot.Id,
                assignment.FarmingAreaId,
                ct);

        if (farmingRowId.HasValue)
        {
            var row = await _uow.FarmingRows.GetByIdAsync(
                farmingRowId.Value,
                ct);

            if (row is null ||
                row.FarmingAreaId != assignment.FarmingAreaId)
            {
                throw AppException.Forbidden(
                    "The selected farming row does not belong " +
                    "to the stocking execution area.");
            }

            if (!row.IsActive ||
                row.Status != FarmStatus.Active)
            {
                throw AppException.Conflict(
                    "The selected farming row is not operational.");
            }
        }

        var availableBoxes =
            await _capacityGuard.GetAvailableBoxesAsync(
                assignment.FarmingAreaId,
                farmingRowId,
                ct,
                stockingHoldId: stockingHoldId);

        if (stockingHoldId.HasValue && !replacingHold)
        {
            var now = DateTime.UtcNow;
            var heldBoxes = availableBoxes.Where(box =>
                box.StockingHoldId == stockingHoldId &&
                box.StockingHoldStaffId == context.Stocking.Staff.Id &&
                box.StockingHoldAssignmentId == assignment.Id &&
                box.StockingHoldExpiresAt > now).ToList();
            if (heldBoxes.Count != quantity)
                throw AppException.Conflict("Giữ hộp đã hết hạn hoặc hộp không còn khả dụng. Hãy chọn lại hộp.");
            return mode == CrabLotBoxAllocationMode.Manual
                ? ResolveManualBoxes(requestedBoxIds, heldBoxes)
                : heldBoxes;
        }

        if (mode == CrabLotBoxAllocationMode.Manual)
        {
            return ResolveManualBoxes(
                requestedBoxIds,
                availableBoxes);
        }

        return ResolveAutomaticBoxes(
            quantity,
            availableBoxes);
    }

    private static IReadOnlyList<Box> ResolveManualBoxes(
        IReadOnlyList<Guid?> requestedBoxIds,
        IReadOnlyList<Box> availableBoxes)
    {
        var availableById = availableBoxes.ToDictionary(
            box => box.Id);

        var selectedBoxes = new List<Box>(
            requestedBoxIds.Count);

        // Preserve the original registration request order.
        foreach (var requestedId in requestedBoxIds)
        {
            if (!availableById.TryGetValue(
                    requestedId!.Value,
                    out var box))
            {
                throw AppException.Conflict(
                    "A selected box is unavailable or outside " +
                    "the permitted stocking execution scope.");
            }

            selectedBoxes.Add(box);
        }

        return selectedBoxes;
    }

    private static IReadOnlyList<Box> ResolveAutomaticBoxes(
        int quantity,
        IReadOnlyList<Box> availableBoxes)
    {
        if (availableBoxes.Count < quantity)
        {
            throw AppException.Conflict(
                $"Insufficient available boxes. " +
                $"Required: {quantity}; " +
                $"Available: {availableBoxes.Count}.");
        }

        return availableBoxes
            .Take(quantity)
            .ToList();
    }
}
