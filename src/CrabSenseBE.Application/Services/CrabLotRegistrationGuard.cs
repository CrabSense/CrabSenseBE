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

        if (status == CrabLotStatuses.PendingApproval)
        {
            throw AppException.Conflict(
                "The stocking summary is awaiting approval.");
        }

        // Legacy registration compatibility.
        // Full inspection and stocking authorization will be
        // enforced when the corresponding workflow is implemented.

        var remaining = await RemainingCapacityAsync(
            uow, lot, ct);

        if (remaining < adding)
        {
            throw AppException.BadRequest(
                $"Lô này chỉ còn {Math.Max(0, remaining)} " +
                "cá thể chưa được tạo.");
        }

        return lot;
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
        var placed = await uow.Crabs.CountAsync(
            crab => crab.CrabLotId == lot.Id, ct);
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
