
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Represents the available physical box capacity
/// of a single stocking execution area.
///
/// This result is a point-in-time observation.
/// It does not represent a physical box reservation.
/// </summary>
internal sealed record CrabLotStockingCapacityContext(
    Guid CrabLotId,
    Guid FarmingAreaId,
    int TargetQuantity,
    int AvailableBoxCount)
{
    public bool HasSufficientCapacity =>
        AvailableBoxCount >= TargetQuantity;

    public int ShortageQuantity =>
        Math.Max(
            0,
            TargetQuantity - AvailableBoxCount);

    public int RemainingCapacity =>
        Math.Max(
            0,
            AvailableBoxCount - TargetQuantity);
}

/// <summary>
/// Validates available physical box capacity for
/// an authorized crab lot stocking operation.
///
/// Capacity is evaluated within one execution area.
///
/// The guard does not reserve boxes, modify occupancy,
/// create crab registrations, or persist changes.
///
/// Mutation-related capacity validation must execute
/// inside the caller's existing serializable transaction.
/// </summary>
internal sealed class CrabLotStockingCapacityGuard
{
    private readonly IUnitOfWork _uow;

    public CrabLotStockingCapacityGuard(
        IUnitOfWork uow)
    {
        _uow = uow
            ?? throw new ArgumentNullException(nameof(uow));
    }

    /// <summary>
    /// Requires sufficient execution-area capacity
    /// for an authorized Manager assignment or reassignment.
    ///
    /// The selected Staff and execution area must already
    /// have passed stocking authorization.
    /// </summary>
    public async Task<CrabLotStockingCapacityContext>
        RequireSufficientCapacityAsync(
            AuthorizedCrabLotStockingManagerContext managerContext,
            EligibleCrabLotStockingStaffContext staffContext,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(managerContext);
        ArgumentNullException.ThrowIfNull(staffContext);

        ct.ThrowIfCancellationRequested();

        if (managerContext.Manager.Id !=
            managerContext.ResponsibleManagerId)
        {
            throw AppException.Forbidden(
                "Only the responsible inspection Manager " +
                "may validate stocking assignment capacity.");
        }

        if (staffContext.Staff.Id == Guid.Empty ||
            staffContext.Staff.Id ==
                managerContext.Manager.Id ||
            staffContext.Membership.StaffUserId !=
                staffContext.Staff.Id ||
            staffContext.Membership.ManagerUserId !=
                managerContext.ResponsibleManagerId ||
            staffContext.Membership.FarmingAreaId !=
                staffContext.FarmingAreaId)
        {
            throw AppException.Forbidden(
                "The selected Stocking Staff context " +
                "is invalid.");
        }

        if (!managerContext.FarmingAreaIds.Contains(
                staffContext.FarmingAreaId))
        {
            throw AppException.Forbidden(
                "The stocking execution area does not " +
                "belong to the authorized crab lot.");
        }

        return await RequireSufficientCapacityCoreAsync(
            managerContext.Eligibility,
            staffContext.FarmingAreaId,
            ct);
    }

    /// <summary>
    /// Requires sufficient execution-area capacity
    /// immediately before authorized Staff starts stocking.
    ///
    /// Capacity is always revalidated and is never
    /// assumed to remain available after assignment.
    /// </summary>
    public async Task<CrabLotStockingCapacityContext>
        RequireSufficientCapacityAsync(
            AuthorizedCrabLotStockingStaffContext staffContext,
            CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(staffContext);

        ct.ThrowIfCancellationRequested();

        if (staffContext.Staff.Id == Guid.Empty ||
            staffContext.Assignment.AssignedStaffUserId !=
                staffContext.Staff.Id ||
            staffContext.Assignment.AssignedByUserId !=
                staffContext.ResponsibleManager.Id ||
            staffContext.Membership.StaffUserId !=
                staffContext.Staff.Id ||
            staffContext.Membership.ManagerUserId !=
                staffContext.ResponsibleManager.Id ||
            staffContext.Membership.FarmingAreaId !=
                staffContext.Assignment.FarmingAreaId)
        {
            throw AppException.Forbidden(
                "The current Staff authorization does " +
                "not match the stocking assignment.");
        }

        CrabLotStockingAuthorizationGuard
            .ValidateCanonicalAssignment(
                staffContext.Assignment,
                staffContext.Eligibility,
                staffContext.FarmingAreaIds);

        return await RequireSufficientCapacityCoreAsync(
            staffContext.Eligibility,
            staffContext.Assignment.FarmingAreaId,
            ct);
    }

    /// <summary>
    /// Evaluates capacity for a validated pre-start
    /// stocking context and rejects insufficient capacity.
    /// </summary>
    private async Task<CrabLotStockingCapacityContext>
        RequireSufficientCapacityCoreAsync(
            EligibleCrabLotStockingContext eligibility,
            Guid farmingAreaId,
            CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(eligibility);

        ct.ThrowIfCancellationRequested();

        if (eligibility.CrabLotId == Guid.Empty ||
            eligibility.InspectionReportId == Guid.Empty ||
            eligibility.ResponsibleManagerId == Guid.Empty ||
            eligibility.TargetQuantity <= 0)
        {
            throw AppException.Conflict(
                "The accepted inspection does not provide " +
                "a valid stocking capacity target.");
        }

        if (farmingAreaId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "A valid stocking execution area is required.");
        }

        await RequireOperationalExecutionAreaAsync(
            eligibility.CrabLotId,
            farmingAreaId,
            ct);

        var availableBoxCount =
            await CountAvailableBoxesAsync(
                farmingAreaId,
                ct);

        var result =
            new CrabLotStockingCapacityContext(
                eligibility.CrabLotId,
                farmingAreaId,
                eligibility.TargetQuantity,
                availableBoxCount);

        if (!result.HasSufficientCapacity)
        {
            throw AppException.Conflict(
                $"Insufficient stocking capacity. " +
                $"Required: {result.TargetQuantity}; " +
                $"Available: {result.AvailableBoxCount}; " +
                $"Shortage: {result.ShortageQuantity}.");
        }

        ct.ThrowIfCancellationRequested();

        return result;
    }

    /// <summary>
    /// Requires the selected execution area to belong
    /// to the lot and remain operational.
    ///
    /// Both the canonical FarmStatus and compatibility
    /// IsActive flag must indicate an active area.
    /// </summary>
    private async Task RequireOperationalExecutionAreaAsync(
        Guid crabLotId,
        Guid farmingAreaId,
        CancellationToken ct)
    {
        var belongsToLot =
            await _uow.CrabLotAreas.AnyAsync(
                item =>
                    item.CrabLotId == crabLotId &&
                    item.FarmingAreaId == farmingAreaId,
                ct);

        if (!belongsToLot)
        {
            throw AppException.Forbidden(
                "The stocking execution area does not " +
                "belong to the crab lot.");
        }

        var area =
            await _uow.FarmingAreas.GetByIdAsync(
                farmingAreaId,
                ct);

        if (area is null)
        {
            throw AppException.NotFound("FarmingArea");
        }

        if (area.Id != farmingAreaId)
        {
            throw AppException.Conflict(
                "The stocking execution area contains " +
                "invalid persisted information.");
        }

        if (!area.IsActive ||
            area.Status != FarmStatus.Active)
        {
            throw AppException.Conflict(
                "The stocking execution area is not operational.");
        }
    }

    /// <summary>
    /// Counts available physical boxes in one execution area.
    ///
    /// Uses set-based filtering to exclude inactive rows,
    /// occupied boxes, open allocations, and live crabs.
    ///
    /// The final empty-status check reuses the canonical
    /// registration rule to preserve its exact trimming
    /// and ordinal case-insensitive comparison semantics.
    ///
    /// No per-box database queries are performed.
    /// </summary>
    private async Task<int> CountAvailableBoxesAsync(
        Guid farmingAreaId,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var rows = _uow.FarmingRows.Query();

        var boxes = _uow.Boxes.Query();

        var allocations = _uow.CrabBoxAllocations.Query();

        var crabs = _uow.Crabs.Query();

        if (rows is null ||
            boxes is null ||
            allocations is null ||
            crabs is null)
        {
            throw AppException.Conflict(
                "Stocking capacity cannot be verified.");
        }

        // Only physical boxes belonging to active rows
        // in the selected execution area are candidates.
        var operationalRowIds =
            rows
                .Where(row =>
                    row.Id != Guid.Empty &&
                    row.FarmingAreaId == farmingAreaId &&
                    row.IsActive &&
                    row.Status == FarmStatus.Active)
                .Select(row => row.Id);

        // An open allocation blocks the box regardless
        // of its current IsOccupied flag.
        var allocatedBoxIds =
            allocations
                .Where(allocation =>
                    allocation.EndTime == null)
                .Select(allocation =>
                    allocation.BoxId);

        // Preserve the canonical registration occupancy
        // semantics used throughout the existing application.
        var liveCrabBoxIds =
            crabs
                .Where(crab =>
                    crab.BoxId.HasValue &&
                    (
                        crab.Status == CrabStatus.Alive ||
                        crab.Status == CrabStatus.Molting ||
                        crab.Status == CrabStatus.Quarantined
                    ))
                .Select(crab =>
                    crab.BoxId!.Value);

        // Compose a single set-based candidate query.
        // No box reservation or entity mutation occurs.
        var candidateQuery =
            boxes
                .Where(box =>
                    box.Id != Guid.Empty &&
                    !box.IsOccupied &&
                    box.Status != null &&
                    operationalRowIds.Contains(
                        box.FarmingRowId) &&
                    !allocatedBoxIds.Contains(box.Id) &&
                    !liveCrabBoxIds.Contains(box.Id))
                .Select(box => new
                {
                    box.Id,
                    box.Status,
                    box.IsOccupied
                });

        // Support both EF Core queries and existing
        // in-memory repository implementations.
        var candidates =
            candidateQuery.Provider is IAsyncQueryProvider
                ? await candidateQuery.ToListAsync(ct)
                : candidateQuery.ToList();

        ct.ThrowIfCancellationRequested();

        var availableBoxCount =
            candidates
                .Where(candidate =>
                    CrabRegistrationRules.IsEmptyBox(
                        new Box
                        {
                            Id = candidate.Id,
                            Status = candidate.Status,
                            IsOccupied = candidate.IsOccupied
                        }))
                .Select(candidate => candidate.Id)
                .Distinct()
                .Count();

        ct.ThrowIfCancellationRequested();

        return availableBoxCount;
    }
}
