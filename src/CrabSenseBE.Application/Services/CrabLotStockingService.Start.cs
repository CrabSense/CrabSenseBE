
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Starts stocking for the currently assigned
    /// and authorized Farm Staff member.
    ///
    /// The operation revalidates current Staff membership,
    /// responsible Manager authorization, canonical inspection
    /// integrity, optimistic concurrency, and available capacity.
    ///
    /// Assignment.StartedAt and CrabLot.StockedAt must be
    /// persisted atomically using the same UTC timestamp.
    ///
    /// Starting stocking does not reserve physical boxes
    /// or register individual crabs.
    /// </summary>
    public async Task<ApiResponse<CrabLotStockingOperationDto>>
        StartStockingAsync(
            Guid crabLotId,
            StartCrabLotStockingRequest request,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        CrabLotStockingRequestValidator.ValidateStart(
            crabLotId,
            request);

        // Capture validated concurrency values before
        // entering the asynchronous transaction boundary.
        var expectedLotVersion =
            CrabLotStockingRequestValidator
                .RequireExpectedLotVersion(
                    request.ExpectedLotVersion);

        var expectedAssignmentVersion =
            CrabLotStockingRequestValidator
                .RequireExpectedAssignmentVersion(
                    request.ExpectedAssignmentVersion);

        Guid? startedBy = null;
        var response = await ExecuteStockingMutationAsync(
            transactionCt => StartStockingCoreAsync(
                crabLotId,
                expectedLotVersion,
                expectedAssignmentVersion,
                actorId => startedBy = actorId,
                transactionCt),
            ct);

        if (startedBy is Guid actorId && response.Data is { } operation)
        {
            await NotifyStockingTeammatesAsync(
                NotificationTypeCodes.CrabLotStockingStarted,
                $"Lô {operation.LotCode} đã bắt đầu thả cua.",
                operation.Assignment.Id, operation.Assignment.FarmingAreaId,
                operation.Assignment.ActiveStaffUserIds, actorId);
        }

        return response;
    }

    /// <summary>
    /// Performs the Start Stocking mutation inside
    /// the existing serializable transaction boundary.
    ///
    /// All authorization, lifecycle, concurrency, capacity,
    /// domain mutation, audit logging, and persistence must
    /// execute inside the same transaction.
    /// </summary>
    private async Task<ApiResponse<CrabLotStockingOperationDto>>
        StartStockingCoreAsync(
            Guid crabLotId,
            uint expectedLotVersion,
            long expectedAssignmentVersion,
            Action<Guid> recordStartedBy,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // 1. Authorize the authenticated Staff member
        // against the persisted stocking assignment.
        //
        // Current ownership, membership, execution area,
        // responsible Manager scope, and accepted inspection
        // integrity are validated by the authorization guard.
        var staffContext =
            await _authorizationGuard
                .RequireAssignedStaffAsync(
                    crabLotId,
                    ct);

        var lot = staffContext.Lot;

        var assignment =
            staffContext.Assignment;

        // 2. Reject stale client lot state.
        EnsureExpectedLotVersion(
            lot,
            expectedLotVersion);

        // 3. Require an unstarted stocking assignment.
        EnsurePreStartAssignmentState(
            assignment);

        // 4. Reject stale client assignment state.
        EnsureExpectedAssignmentVersion(
            assignment,
            expectedAssignmentVersion);

        // 5. Revalidate available capacity in the
        // persisted stocking execution area.
        //
        // Capacity may have changed since assignment
        // or reassignment was performed.
        var capacity =
            await _capacityGuard
                .RequireAvailableBoxAsync(
                    staffContext,
                    ct);

        // 6. Both entities must be able to advance
        // their application-managed concurrency versions.
        CrabLotStockingEligibilityGuard
            .EnsureLotVersionCanAdvance(lot);

        EnsureAssignmentVersionCanAdvance(
            assignment);

        // 7. Preserve immutable assignment and lot
        // information for mutation integrity validation.
        var previousAssignmentId =
            assignment.Id;

        var previousCrabLotId =
            assignment.CrabLotId;

        var previousInspectionReportId =
            assignment.InspectionReportId;

        var previousManagerId =
            assignment.AssignedByUserId;

        var previousStaffUserId =
            assignment.AssignedStaffUserId;

        var previousFarmingAreaId =
            assignment.FarmingAreaId;

        var previousTargetQuantity =
            assignment.TargetQuantity;

        var previousAssignmentVersion =
            assignment.ConcurrencyVersion;

        var previousLotVersion =
            lot.ConcurrencyVersion;

        var previousCreatedAt =
            assignment.CreatedAt;

        var previousAssignedAt =
            assignment.AssignedAt;

        var previousNotes =
            assignment.Notes;

        var previousLotStatus =
            lot.Status;

        var previousLotQuantity =
            lot.Quantity;

        var previousLotDeadOnArrival =
            lot.DeadOnArrival;

        var previousLotClosedAt =
            lot.ClosedAt;

        // 8. Generate a single UTC timestamp for
        // both assignment start and actual lot stocking.
        var previousStockedAt = lot.StockedAt;
        var now = DateTime.UtcNow;

        ct.ThrowIfCancellationRequested();

        // 9. Apply the domain transition:
        //
        // Assigned -> InProgress
        //
        // The domain entity advances its own version.
        try
        {
            assignment.StartStocking(
                lot: lot,
                staffUserId:
                    staffContext.Staff.Id,
                startedAt: now,
                allowStartedLot: staffContext.Eligibility.AreaTargets is not null);
        }
        catch (ArgumentException ex)
        {
            throw AppException.BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw AppException.Conflict(ex.Message);
        }

        // 10. Verify immutable assignment references
        // were preserved by the domain transition.
        if (assignment.Id !=
                previousAssignmentId ||
            assignment.CrabLotId !=
                previousCrabLotId ||
            assignment.InspectionReportId !=
                previousInspectionReportId ||
            assignment.AssignedByUserId !=
                previousManagerId ||
            assignment.AssignedStaffUserId !=
                previousStaffUserId ||
            assignment.FarmingAreaId !=
                previousFarmingAreaId ||
            assignment.TargetQuantity !=
                previousTargetQuantity ||
            assignment.CreatedAt !=
                previousCreatedAt ||
            assignment.AssignedAt !=
                previousAssignedAt ||
            !string.Equals(
                assignment.Notes,
                previousNotes,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Starting stocking changed immutable " +
                "canonical assignment information.");
        }

        // 11. Verify the expected assignment transition,
        // timestamp, and single version advancement.
        if (assignment.Status !=
                CrabLotStockingAssignmentStatus.InProgress ||
            assignment.StartedAt != now ||
            assignment.UpdatedAt != now ||
            assignment.ConcurrencyVersion !=
                checked(previousAssignmentVersion + 1L))
        {
            throw new InvalidOperationException(
                "The stocking assignment did not enter " +
                "the expected InProgress state.");
        }

        CrabLotStockingAuthorizationGuard
            .ValidateCanonicalAssignment(
                assignment,
                staffContext.Eligibility,
                staffContext.FarmingAreaIds);

        // 12. Confirm the lot has not already been stocked
        // and the domain assignment transition did not
        // unexpectedly modify the lot.
        if (lot.StockedAt != previousStockedAt ||
            lot.ConcurrencyVersion !=
                previousLotVersion ||
            !string.Equals(
                lot.Status,
                previousLotStatus,
                StringComparison.Ordinal) ||
            lot.Quantity != previousLotQuantity ||
            lot.DeadOnArrival != previousLotDeadOnArrival ||
            lot.ClosedAt != previousLotClosedAt)
        {
            throw new InvalidOperationException(
                "The crab lot changed unexpectedly during " +
                "the stocking assignment transition.");
        }

        // 13. Record the actual beginning of stocking.
        //
        // This must use exactly the same UTC timestamp
        // as the assignment's StartedAt.
        lot.StockedAt ??= now;

        // 14. Track the stocking assignment mutation.
        _uow.CrabLotStockingAssignments.Update(
            assignment);

        // 15. Advance the lot concurrency version
        // and update the lot modification timestamp.
        MarkStockingLotMutation(
            lot,
            now);

        // 16. Verify final cross-entity integrity
        // before tracking the audit record.
        if (assignment.StartedAt != now ||
            lot.StockedAt != (previousStockedAt ?? now) ||
            lot.UpdatedAt != now ||
            lot.ConcurrencyVersion !=
                checked(previousLotVersion + 1u) ||
            !string.Equals(
                lot.Status,
                CrabLotStatuses.Allocating,
                StringComparison.Ordinal) ||
            lot.Quantity != previousLotQuantity ||
            lot.DeadOnArrival != previousLotDeadOnArrival ||
            lot.ClosedAt != previousLotClosedAt)
        {
            throw new InvalidOperationException(
                "The crab lot and stocking assignment " +
                "contain inconsistent start information.");
        }

        // 17. Track the corresponding operation audit.
        await WriteStockingAuditAsync(
            actorUserId:
                staffContext.Staff.Id,
            action:
                "StartCrabLotStocking",
            lot: lot,
            assignment: assignment,
            details:
                $"StartedAt={now:O}; " +
                 $"StockedAt={lot.StockedAt:O}; " +
                $"PreviousAssignmentVersion={previousAssignmentVersion}; " +
                $"PreviousLotVersion={previousLotVersion}; " +
                $"AvailableBoxCount={capacity.AvailableBoxCount}; " +
                $"RemainingCapacity={capacity.RemainingCapacity}; " +
                "CapacityReserved=false",
            ct: ct);

        ct.ThrowIfCancellationRequested();

        // 18. Persist both entity transitions and the
        // audit record in a single SaveChanges operation.
        await _uow.SaveChangesAsync(ct);

        // The enclosing UnitOfWork must successfully
        // commit before returning the operation response.
        recordStartedBy(staffContext.Staff.Id);
        return CreateOperationResponse(
            lot: lot,
            assignment: assignment,
            capacity: capacity,
            changed: true,
            message:
                "Stocking started successfully.");
    }
}
