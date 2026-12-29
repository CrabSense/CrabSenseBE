using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Rules;

namespace CrabSenseBE.Application.Services;

public static class CrabLotRegistrationGuard
{
    public static async Task<CrabLot> EnsureCanRegisterAsync(
        IUnitOfWork uow,
        Guid lotId,
        int adding,
        CancellationToken ct)
    {
        if (adding <= 0)
        {
            throw AppException.BadRequest(
                "Registration quantity must be greater than zero.");
        }

        var lot = await uow.CrabLots.GetByIdAsync(lotId, ct)
            ?? throw AppException.NotFound("CrabLot");

        if (lot.ClosedAt is not null)
        {
            throw AppException.Conflict(
                "Lô cua đã kết thúc, không thể đăng ký thêm cua.");
        }

        var status = CrabLotStatuses.Normalize(lot.Status);

        if (status is null)
        {
            throw AppException.Conflict(
                "The crab lot has an unsupported workflow status.");
        }

        if (status == CrabLotStatuses.Cancelled)
        {
            throw AppException.BadRequest(
                "Lô nhập đã hủy.");
        }

        if (CrabLotWorkflowRules.IsCompleted(lot))
        {
            throw AppException.Conflict(
                "The crab lot stocking workflow is completed.");
        }


        if (status is CrabLotStatuses.Inspecting or CrabLotStatuses.PendingStocking)
        {
            throw AppException.Conflict(
                "Canonical crab lot registration must use the dedicated stocking registration endpoint.");
        }

        if (lot.Status == CrabLotStatuses.PendingApproval)
        {
            throw AppException.Conflict("The stocking summary is awaiting approval.");
        }

        // Lots participating in the new inspection workflow must
        // not bypass the dedicated stocking authorization process.
        //
        // STEP 06 will replace this temporary protection with
        // accepted-report and stocking-assignment validation.
        // Canonical workflow lots must use the dedicated
        // stocking registration endpoint.
        var hasCanonicalWorkflow =
            await uow.CrabLotInspectionAssignments.AnyAsync(
                assignment => assignment.CrabLotId == lot.Id,
                ct)
            ||
            await uow.CrabLotStockingAssignments.AnyAsync(
                assignment => assignment.CrabLotId == lot.Id,
                ct);

        if (hasCanonicalWorkflow)
        {
            throw AppException.Conflict(
                "Canonical crab lot registration must use " +
                "the dedicated stocking registration endpoint.");
        }

        // Preserve legacy registration compatibility for lots
        // that do not yet participate in the inspection workflow.
        var remaining = await RemainingCapacityAsync(
            uow,
            lot,
            ct);


        if (remaining < adding)
        {
            throw AppException.BadRequest(
                $"Lô này chỉ còn {Math.Max(0, remaining)} " +
                "cá thể chưa được tạo.");
        }



        return lot;
    }


    /// <summary>
    /// Registers the lot's participation in a registration mutation.
    ///
    /// The lot concurrency update must be persisted in the same
    /// SaveChanges operation as the newly created crabs.
    ///
    /// This method does not call SaveChanges.
    /// </summary>
    public static void MarkRegistrationMutation(
        IUnitOfWork uow,
        CrabLot lot)
    {
        ArgumentNullException.ThrowIfNull(uow);
        ArgumentNullException.ThrowIfNull(lot);

        lot.ConcurrencyVersion =
            checked(lot.ConcurrencyVersion + 1);

        uow.CrabLots.Update(lot);
    }


    public static bool IsOpen(CrabLot lot) =>
        lot.ClosedAt is null
        && CrabLotStatuses.Normalize(lot.Status)
            != CrabLotStatuses.Cancelled;

    /// <summary>
    /// Determines whether the lot may be considered for
    /// registration under the transitional WF-01 rules.
    /// This does not replace capacity or authorization checks.
    /// </summary>
    public static bool IsRegistrationCandidate(CrabLot lot)
    {
        ArgumentNullException.ThrowIfNull(lot);

        return lot.ClosedAt is null
            && CrabLotStatuses.Normalize(lot.Status) is
                CrabLotStatuses.Pending
                or CrabLotStatuses.Allocating;
    }

    public static async Task<int> RemainingCapacityAsync(
        IUnitOfWork uow,
        CrabLot lot,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(uow);
        ArgumentNullException.ThrowIfNull(lot);

        var hasInspectionAssignment =
            await uow.CrabLotInspectionAssignments.AnyAsync(
                assignment => assignment.CrabLotId == lot.Id,
                ct);

        // Inspected lots are not candidates for legacy registration.
        // STEP 06 will introduce the dedicated stocking capacity rules.
        if (hasInspectionAssignment)
        {
            return 0;
        }

        var placed = await uow.Crabs.CountAsync(
            crab => crab.CrabLotId == lot.Id,
            ct);

        return lot.Quantity - placed - lot.DeadOnArrival;
    }

    public static async Task<Guid> EnsureLotAllowsBoxAsync(
        IUnitOfWork uow,
        Guid lotId,
        Guid boxId,
        CancellationToken ct)
    {
        var box = await uow.Boxes.GetByIdAsync(boxId, ct)
            ?? throw AppException.NotFound("Box");
        var row = await uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct)
            ?? throw AppException.NotFound("FarmingRow");
        await EnsureLotAllowsAreaAsync(uow, lotId, row.FarmingAreaId, ct);
        return row.FarmingAreaId;
    }

    public static async Task EnsureLotAllowsAreaAsync(
        IUnitOfWork uow,
        Guid lotId,
        Guid farmingAreaId,
        CancellationToken ct)
    {
        var allowed = await uow.CrabLotAreas.AnyAsync(
            link => link.CrabLotId == lotId
                && link.FarmingAreaId == farmingAreaId,
            ct);
        if (!allowed)
        {
            throw AppException.Forbidden(
                "Crab Lot không được phân bổ vào khu của hộp này.");
        }
    }
}
