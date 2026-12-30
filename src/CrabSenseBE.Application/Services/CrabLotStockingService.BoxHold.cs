using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    public Task<ApiResponse<StockingBoxHoldDto>> HoldBoxesAsync(
        Guid lotId, HoldStockingBoxesRequest request, CancellationToken ct = default) =>
        ExecuteStockingMutationAsync(async token =>
        {
            var context = await _registrationGuard.RequireRegistrationAsync(
                lotId, request.Quantity, request.ExpectedLotVersion, request.ExpectedAssignmentVersion, token);
            var assignment = context.Stocking.Assignment;
            var decision = await GetShortfallDecisionAsync(assignment.Id, token);
            if (decision != null && context.RegisteredQuantityAfterOperation > decision.TargetQuantity)
                throw AppException.Conflict("Số cua đăng ký vượt chỉ tiêu đã điều chỉnh của khu.");

            var requestedIds = request.BoxIds;
            if (requestedIds is not null && (requestedIds.Count == 0 || requestedIds.Count > request.Quantity))
                throw AppException.BadRequest("Số hộp chọn phải nằm trong số cua đăng ký.");

            var previous = new List<Box>();
            if (request.ReplaceHoldId is Guid previousId)
            {
                var query = _uow.Boxes.Query().Where(box =>
                    box.StockingHoldId == previousId &&
                    box.StockingHoldStaffId == context.Stocking.Staff.Id &&
                    box.StockingHoldAssignmentId == assignment.Id);
                previous = query.Provider is IAsyncQueryProvider
                    ? await query.ToListAsync(token)
                    : query.ToList();
            }

            var boxes = requestedIds is null
                ? await _boxAllocator.AllocateAsync(
                    context, CrabLotBoxAllocationMode.Automatic, new Guid?[request.Quantity], ct: token)
                : await _boxAllocator.AllocateAsync(
                    context with { RequestedQuantity = requestedIds.Count },
                    CrabLotBoxAllocationMode.Manual, requestedIds.Select(id => (Guid?)id).ToArray(),
                    ct: token, stockingHoldId: previous.Count > 0 ? request.ReplaceHoldId : null,
                    replacingHold: true);
            var selectedIds = boxes.Select(box => box.Id).ToHashSet();
            foreach (var box in previous.Where(box => !selectedIds.Contains(box.Id)))
            {
                ClearStockingHold(box);
                _uow.Boxes.Update(box);
            }
            var holdId = request.ActiveSession && previous.Count > 0
                ? request.ReplaceHoldId!.Value
                : Guid.NewGuid();
            // Active forms renew the lease. This timeout only releases abandoned sessions.
            var expiresAt = request.ActiveSession
                ? DateTime.UtcNow.AddSeconds(75)
                : DateTime.UtcNow.AddMinutes(2 * request.Quantity);
            foreach (var box in boxes)
            {
                box.StockingHoldId = holdId;
                box.StockingHoldStaffId = context.Stocking.Staff.Id;
                box.StockingHoldAssignmentId = assignment.Id;
                box.StockingHoldExpiresAt = expiresAt;
                _uow.Boxes.Update(box);
            }
            await _uow.SaveChangesAsync(token);
            return ApiResponse<StockingBoxHoldDto>.Ok(new(
                holdId, expiresAt, boxes.Select(box => new StockingHeldBoxDto(
                    box.Id, box.Code, assignment.FarmingAreaId, box.FarmingRowId, "empty")).ToList()));
        }, ct);

    public Task<ApiResponse<bool>> ReleaseBoxHoldAsync(Guid holdId, CancellationToken ct = default) =>
        ExecuteStockingMutationAsync(async token =>
        {
            var staff = await _areas.CurrentUserAsync(token)
                ?? throw AppException.Forbidden("Không xác định được nhân viên.");
            var query = _uow.Boxes.Query().Where(box =>
                box.StockingHoldId == holdId && box.StockingHoldStaffId == staff.Id);
            var boxes = query.Provider is IAsyncQueryProvider
                ? await query.ToListAsync(token)
                : query.ToList();
            foreach (var box in boxes)
            {
                ClearStockingHold(box);
                _uow.Boxes.Update(box);
            }
            if (boxes.Count > 0) await _uow.SaveChangesAsync(token);
            return ApiResponse<bool>.Ok(true);
        }, ct);

    private static void ClearStockingHold(Box box)
    {
        box.StockingHoldId = null;
        box.StockingHoldStaffId = null;
        box.StockingHoldAssignmentId = null;
        box.StockingHoldExpiresAt = null;
    }
}
