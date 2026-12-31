
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Reassigns stocking responsibility before the
    /// currently assigned Staff starts stocking.
    ///
    /// The responsible Manager, canonical accepted
    /// inspection report, assignment identity, and
    /// registration target remain unchanged.
    ///
    /// An identical reassignment may complete without
    /// performing an effective persisted mutation.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingOperationDto>>
        ReassignStockingAsync(
            Guid crabLotId,
            ReassignCrabLotStockingRequest request,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        CrabLotStockingRequestValidator.ValidateReassign(
            crabLotId,
            request);

        // Capture validated request values before entering
        // the asynchronous transaction boundary.
        var staffUserId = request.StaffUserId;

        var farmingAreaId = request.FarmingAreaId;

        var expectedLotVersion =
            CrabLotStockingRequestValidator
                .RequireExpectedLotVersion(
                    request.ExpectedLotVersion);

        var expectedAssignmentVersion =
            CrabLotStockingRequestValidator
                .RequireExpectedAssignmentVersion(
                    request.ExpectedAssignmentVersion);

        var notes =
            CrabLotStockingRequestValidator.NormalizeNotes(
                request.Notes);

        return ExecuteStockingMutationAsync(
            transactionCt => ReassignStockingCoreAsync(
                crabLotId,
                staffUserId,
                farmingAreaId,
                expectedLotVersion,
                expectedAssignmentVersion,
                notes,
                transactionCt),
            ct);
    }

    /// <summary>
    /// Performs stocking reassignment inside the
    /// existing serializable transaction boundary.
    ///
    /// The current assignment must remain canonical
    /// and unstarted. The replacement Staff and execution
    /// area must satisfy current authorization and capacity.
    ///
    /// The previous Staff member does not need to remain
    /// active or eligible for stocking reassignment.
    /// </summary>
    private async Task<ApiResponse<CrabLotStockingOperationDto>>
        ReassignStockingCoreAsync(
            Guid crabLotId,
            Guid staffUserId,
            Guid farmingAreaId,
            uint expectedLotVersion,
            long expectedAssignmentVersion,
            string? notes,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // 1. Authorize the responsible inspection Manager
        // and resolve canonical pre-start lot eligibility.
        var managerContext =
            await _authorizationGuard
                .RequireResponsibleManagerAsync(
                    crabLotId,
                    ct);

        var lot = managerContext.Lot;

        // 2. Validate the client's expected lot version.
        EnsureExpectedLotVersion(
            lot,
            expectedLotVersion);

        // 3. Load the existing canonical stocking assignment.
        var assignment =
            await _authorizationGuard.FindExistingAssignmentAsync(managerContext, ct,
                managerContext.Eligibility.AreaTargets is null ? null : farmingAreaId)
            ?? throw AppException.NotFound("CrabLotStockingAssignment");

        // 4. Reassignment is permitted only before
        // stocking has actually started.
        EnsurePreStartAssignmentState(assignment);

        // 5. Validate the client's expected assignment version.
        EnsureExpectedAssignmentVersion(
            assignment,
            expectedAssignmentVersion);

        // 6. Authorize the selected replacement Staff.
        //
        // The previous Staff member's current employment
        // and membership are intentionally not required.
        if (assignment.ActiveStaffUserIds is not null)
            throw AppException.Conflict("Vui lòng sử dụng chức năng cập nhật nhóm nhân viên.");
        if (staffUserId == managerContext.Manager.Id && !assignment.HasActiveStaff(staffUserId))
            EnsureManagerTakeoverAllowed(assignment, DateTime.UtcNow);
        var replacementStaff =
            await _authorizationGuard
                .RequireEligibleStaffAsync(
                    managerContext,
                    staffUserId,
                    farmingAreaId,
                    ct);

        // 7. Verify the selected execution area still has an available box.
        //
        // Capacity validation is required even when the
        // requested reassignment is identical.
        var capacity =
            await _capacityGuard
                .RequireAvailableBoxAsync(
                    managerContext,
                    replacementStaff,
                    ct);

        // 8. Preserve the previous assignment information
        // for immutable reference checks and audit logging.
        var previousAssignmentId = assignment.Id;

        var previousLotId = assignment.CrabLotId;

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

        var previousUpdatedAt =
            assignment.UpdatedAt;

        var previousNotes =
            assignment.Notes;

        // 9. Determine whether the requested reassignment
        // requires an effective domain mutation.
        var isIdenticalAssignment =
            assignment.AssignedStaffUserId ==
                replacementStaff.Staff.Id &&
            assignment.FarmingAreaId ==
                replacementStaff.FarmingAreaId &&
            string.Equals(
                assignment.Notes,
                notes,
                StringComparison.Ordinal);

        // Only effective mutations require version advancement.
        if (!isIdenticalAssignment)
        {
            CrabLotStockingEligibilityGuard
                .EnsureLotVersionCanAdvance(lot);

            EnsureAssignmentVersionCanAdvance(
                assignment);
        }

        var now = DateTime.UtcNow;

        ct.ThrowIfCancellationRequested();

        // 10. Delegate the mutation or identical-request
        // decision to the domain entity.
        bool changed;

        try
        {
            changed = assignment.ReassignStaff(
                lot: lot,
                responsibleManagerUserId:
                    managerContext.Manager.Id,
                replacementStaffUserId:
                    replacementStaff.Staff.Id,
                replacementFarmingAreaId:
                    replacementStaff.FarmingAreaId,
                reassignedAt: now,
                notes: notes, allowStartedLot: managerContext.Eligibility.AreaTargets is not null);
        }
        catch (ArgumentException ex)
        {
            throw AppException.BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw AppException.Conflict(ex.Message);
        }

        // The service's version advancement decision and
        // the domain mutation result must remain consistent.
        if (changed == isIdenticalAssignment)
        {
            throw new InvalidOperationException(
                "The stocking reassignment mutation result " +
                "does not match the requested assignment.");
        }

        // 11. Verify that reassignment preserved all
        // immutable canonical references.
        if (assignment.Id != previousAssignmentId ||
            assignment.CrabLotId != previousLotId ||
            assignment.InspectionReportId !=
                previousInspectionReportId ||
            assignment.AssignedByUserId !=
                previousManagerId ||
            assignment.TargetQuantity !=
                previousTargetQuantity ||
            assignment.CreatedAt != previousCreatedAt)
        {
            throw new InvalidOperationException(
                "Stocking reassignment changed immutable " +
                "canonical assignment information.");
        }

        CrabLotStockingAuthorizationGuard
            .ValidateCanonicalAssignment(
                assignment,
                managerContext.Eligibility,
                managerContext.FarmingAreaIds);

        EnsurePreStartAssignmentState(assignment);

        if (assignment.AssignedStaffUserId !=
                replacementStaff.Staff.Id ||
            assignment.FarmingAreaId !=
                replacementStaff.FarmingAreaId ||
            !string.Equals(
                assignment.Notes,
                notes,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The resulting stocking assignment does " +
                "not match the authorized replacement.");
        }

        // 12. An identical reassignment must not modify
        // timestamps, concurrency versions, or audit history.
        if (!changed)
        {
            if (assignment.ConcurrencyVersion !=
                    previousAssignmentVersion ||
                lot.ConcurrencyVersion !=
                    previousLotVersion ||
                assignment.AssignedAt !=
                    previousAssignedAt ||
                assignment.UpdatedAt !=
                    previousUpdatedAt ||
                !string.Equals(
                    assignment.Notes,
                    previousNotes,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "An identical stocking reassignment " +
                    "unexpectedly modified persisted state.");
            }

            ct.ThrowIfCancellationRequested();

            return CreateOperationResponse(
                lot: lot,
                assignment: assignment,
                capacity: capacity,
                changed: false,
                message:
                    "The stocking assignment is already up to date.");
        }

        // 13. Verify exactly one assignment version advance
        // for the effective domain mutation.
        if (assignment.ConcurrencyVersion !=
                checked(previousAssignmentVersion + 1L) ||
            assignment.AssignedAt != now ||
            assignment.UpdatedAt != now)
        {
            throw new InvalidOperationException(
                "The stocking reassignment contains " +
                "unexpected mutation metadata.");
        }

        // 14. Track the effective assignment mutation.
        _uow.CrabLotStockingAssignments.Update(
            assignment);

        // 15. Advance the lot concurrency version exactly once.
        MarkStockingLotMutation(
            lot,
            now);

        if (lot.ConcurrencyVersion !=
            checked(previousLotVersion + 1u))
        {
            throw new InvalidOperationException(
                "The crab lot concurrency version was " +
                "not advanced correctly.");
        }

        // 16. Track the effective reassignment audit record.
        await WriteStockingAuditAsync(
            actorUserId:
                managerContext.Manager.Id,
            action:
                "ReassignCrabLotStocking",
            lot: lot,
            assignment: assignment,
            details:
                $"PreviousStaffUserId={previousStaffUserId}; " +
                $"PreviousFarmingAreaId={previousFarmingAreaId}; " +
                $"PreviousAssignmentVersion={previousAssignmentVersion}; " +
                $"PreviousLotVersion={previousLotVersion}; " +
                $"AvailableBoxCount={capacity.AvailableBoxCount}; " +
                $"RemainingCapacity={capacity.RemainingCapacity}; " +
                "CapacityReserved=false",
            ct: ct);

        ct.ThrowIfCancellationRequested();

        // 17. Persist the assignment, lot version,
        // and audit record atomically.
        await _uow.SaveChangesAsync(ct);

        return CreateOperationResponse(
            lot: lot,
            assignment: assignment,
            capacity: capacity,
            changed: true,
            message:
                "Stocking assignment reassigned successfully.");
    }
}
