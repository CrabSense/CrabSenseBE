
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Creates the single canonical stocking assignment
    /// for an eligible inbound crab lot.
    ///
    /// Only the responsible inspection Manager may assign
    /// eligible Staff to an execution area with sufficient
    /// available physical box capacity.
    ///
    /// Creating the assignment does not start stocking,
    /// reserve physical boxes, or register individual crabs.
    /// </summary>
    public Task<ApiResponse<CrabLotStockingOperationDto>>
        AssignStockingAsync(
            Guid crabLotId,
            AssignCrabLotStockingRequest request,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        CrabLotStockingRequestValidator.ValidateAssign(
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

        var notes =
            CrabLotStockingRequestValidator.NormalizeNotes(
                request.Notes);

        return ExecuteStockingMutationAsync(
            transactionCt => AssignStockingCoreAsync(
                crabLotId,
                staffUserId,
                farmingAreaId,
                expectedLotVersion,
                notes,
                transactionCt),
            ct);
    }

    /// <summary>
    /// Performs stocking assignment creation within the
    /// caller's existing serializable transaction.
    ///
    /// Authorization, concurrency validation, assignment
    /// uniqueness, capacity validation, domain creation,
    /// audit logging, and persistence must remain inside
    /// the same transaction boundary.
    /// </summary>
    private async Task<ApiResponse<CrabLotStockingOperationDto>>
        AssignStockingCoreAsync(
            Guid crabLotId,
            Guid staffUserId,
            Guid farmingAreaId,
            uint expectedLotVersion,
            string? notes,
            CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // 1. Authorize the current responsible Manager
        // and resolve canonical stocking eligibility.
        var managerContext =
            await _authorizationGuard
                .RequireResponsibleManagerAsync(
                    crabLotId,
                    ct);

        var lot = managerContext.Lot;

        // 2. Reject stale client lot state.
        EnsureExpectedLotVersion(
            lot,
            expectedLotVersion);

        // 3. Enforce one canonical stocking assignment
        // per crab lot.
        var existingAssignment =
            await _authorizationGuard
                .FindExistingAssignmentAsync(
                    managerContext,
                    ct);

        if (existingAssignment is not null)
        {
            throw AppException.Conflict(
                "A stocking assignment already exists " +
                "for this crab lot. Use the stocking " +
                "reassignment operation when permitted.");
        }

        // 4. Validate the selected Staff member and
        // the requested execution area.
        var staffContext =
            await _authorizationGuard
                .RequireEligibleStaffAsync(
                    managerContext,
                    staffUserId,
                    farmingAreaId,
                    ct);

        // 5. Validate physical box capacity for the
        // complete accepted inspection target.
        //
        // This observation does not reserve boxes.
        var capacity =
            await _capacityGuard
                .RequireSufficientCapacityAsync(
                    managerContext,
                    staffContext,
                    ct);

        // 6. Ensure the effective mutation can advance
        // the application-managed lot concurrency version.
        CrabLotStockingEligibilityGuard
            .EnsureLotVersionCanAdvance(lot);

        var acceptedInspection =
            managerContext.Eligibility.AcceptedInspection;

        var now = DateTime.UtcNow;

        ct.ThrowIfCancellationRequested();

        // 7. Create the independent stocking assignment.
        //
        // TargetQuantity is derived from the accepted
        // inspection report by the domain entity.
        CrabLotStockingAssignment assignment;

        try
        {
            assignment =
                CrabLotStockingAssignment.CreateAssigned(
                    lot: lot,
                    inspectionAssignment:
                        acceptedInspection.Assignment,
                    acceptedReport:
                        acceptedInspection.Report,
                    farmingAreaId:
                        staffContext.FarmingAreaId,
                    managerUserId:
                        managerContext.Manager.Id,
                    staffUserId:
                        staffContext.Staff.Id,
                    assignedAt: now,
                    notes: notes);
        }
        catch (ArgumentException ex)
        {
            throw AppException.BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw AppException.Conflict(ex.Message);
        }

        // 8. Verify the newly created domain assignment
        // against the canonical accepted inspection.
        CrabLotStockingAuthorizationGuard
            .ValidateCanonicalAssignment(
                assignment,
                managerContext.Eligibility,
                managerContext.FarmingAreaIds);

        EnsurePreStartAssignmentState(assignment);

        // 9. Track the new assignment.
        await _uow.CrabLotStockingAssignments.AddAsync(
            assignment,
            ct);

        // 10. Record the effective stocking mutation
        // on the crab lot.
        //
        // Lot.Status, StockedAt, ClosedAt, and declared
        // inbound quantities remain unchanged.
        MarkStockingLotMutation(
            lot,
            now);

        // 11. Track the corresponding operation audit.
        await WriteStockingAuditAsync(
            actorUserId:
                managerContext.Manager.Id,
            action:
                "AssignCrabLotStocking",
            lot: lot,
            assignment: assignment,
            details:
                $"AvailableBoxCount={capacity.AvailableBoxCount}; " +
                $"RemainingCapacity={capacity.RemainingCapacity}; " +
                "CapacityReserved=false",
            ct: ct);

        ct.ThrowIfCancellationRequested();

        // 12. Persist the assignment, lot mutation,
        // and audit record together.
        await _uow.SaveChangesAsync(ct);

        // The enclosing UnitOfWork must commit before
        // this response is returned to the caller.
        return CreateOperationResponse(
            lot: lot,
            assignment: assignment,
            capacity: capacity,
            changed: true,
            message:
                "Stocking assignment created successfully.");
    }
}
