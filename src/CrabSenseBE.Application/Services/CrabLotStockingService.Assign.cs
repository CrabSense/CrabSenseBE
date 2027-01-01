
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Enums;
using Microsoft.Extensions.Logging;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    /// <summary>
    /// Creates the single canonical stocking assignment
    /// for an eligible inbound crab lot.
    ///
    /// Only the responsible inspection Manager may assign
    /// eligible Staff to an execution area with an available box.
    ///
    /// Creating the assignment does not start stocking,
    /// reserve physical boxes, or register individual crabs.
    /// </summary>
    public async Task<ApiResponse<CrabLotStockingOperationDto>>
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

        var response = await ExecuteStockingMutationAsync(
            transactionCt => AssignStockingCoreAsync(
                crabLotId,
                staffUserId,
                request.StaffUserIds ?? [staffUserId],
                farmingAreaId,
                expectedLotVersion,
                notes,
                transactionCt),
            ct);

        if (response.Success && response.Data is { Changed: true })
        {
            await NotifyStaffStockingAssignmentAsync(response.Data);
        }

        return response;
    }

    /// <summary>
    /// Notifies the assigned Staff only after the assignment,
    /// lot update, and audit record have committed.
    /// </summary>
    private async Task NotifyStaffStockingAssignmentAsync(
        CrabLotStockingOperationDto details)
    {
        var assignment = details.Assignment;
        if (_notifications is null ||
            assignment.AssignedStaffUserId == Guid.Empty)
        {
            return;
        }

        try
        {
            await _notifications.NotifyAsync(
                NotificationTypeCodes.AssignmentAssigned,
                "Bạn được phân công thả cua cho lô " +
                    $"{details.LotCode}. Mở mục Công việc để xem thông tin " +
                    "và bắt đầu thực hiện.",
                areaId: assignment.FarmingAreaId,
                tokens: new Dictionary<string, string?>
                {
                    ["lotCode"] = details.LotCode,
                    ["lotId"] = details.CrabLotId.ToString(),
                    ["assignmentId"] = assignment.Id.ToString(),
                    ["screen"] = "scheduled_tasks",
                    ["resourceType"] = "crab_lot_stocking",
                    ["targetType"] = "crab_lot_stocking",
                    ["targetId"] = details.CrabLotId.ToString(),
                },
                ct: CancellationToken.None,
                recipientUserIds: assignment.ActiveStaffUserIds ?? [assignment.AssignedStaffUserId]);
        }
        catch (Exception exception)
        {
            // The assignment is already committed. A notification failure must
            // not make Manager retry and duplicate the workflow mutation.
            _logger?.LogError(
                exception,
                "Failed to notify Staff {StaffUserId} about crab lot " +
                    "stocking assignment {AssignmentId}.",
                assignment.AssignedStaffUserId,
                assignment.Id);
        }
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
            Guid[] staffIds,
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
                    ct, farmingAreaId);

        if (existingAssignment is not null)
        {
            throw AppException.Conflict(
                "A stocking assignment already exists " +
                "for this crab lot. Use the stocking " +
                "reassignment operation when permitted.");
        }

        // The accepted inspection determines the total. A multi-area plan
        // assigns only the quantity reserved for this execution area.
        var targetQuantity = managerContext.Eligibility.TargetForArea(farmingAreaId);
        if (managerContext.Eligibility.AreaTargets is null)
        {
            var plannedLinks = (await _uow.CrabLotAreas.FindAsync(
                link => link.CrabLotId == crabLotId && link.PlannedQuantity.HasValue, ct)).ToList();
            if (plannedLinks.Count == 1 && plannedLinks[0].FarmingAreaId != farmingAreaId)
                throw AppException.Conflict("Vui lòng phân công tại khu đã được hệ thống giữ sức chứa.");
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

        if (staffIds.Length == 0 || staffIds[0] != staffUserId ||
            staffIds.Distinct().Count() != staffIds.Length)
            throw AppException.BadRequest("Danh sách nhân viên không hợp lệ.");
        if (staffIds.Contains(managerContext.Manager.Id) && staffIds.Length != 1)
            throw AppException.BadRequest("Hãy chọn tự thả cua hoặc phân công nhân viên.");
        foreach (var id in staffIds.Skip(1))
            await _authorizationGuard.RequireEligibleStaffAsync(managerContext, id, farmingAreaId, ct);

        // 5. Verify that stocking can begin in at least one box.
        //
        // This observation does not reserve boxes.
        var capacity =
            await _capacityGuard
                .RequireAvailableBoxAsync(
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
                    notes: notes,
                    targetQuantity: targetQuantity);
        }
        catch (ArgumentException ex)
        {
            throw AppException.BadRequest(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw AppException.Conflict(ex.Message);
        }

        if (staffIds.Length > 1) assignment.InitializeStaffTeam(staffIds);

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
        lot.Status = CrabLotStatuses.Allocating;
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
