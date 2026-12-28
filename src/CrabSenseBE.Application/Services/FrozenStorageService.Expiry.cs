using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.FrozenStorage;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public partial class FrozenStorageService
{
    public Task<ApiResponse> DisposeExpiredLotAsync(
        Guid id, DisposeExpiredFrozenLotRequest request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            var lot = await _uow.FrozenLots.GetByIdAsync(id, token)
                ?? throw AppException.NotFound("Lô cấp đông");
            await EnsureLotAreaAsync(lot, token);
            var now = DateTimeOffset.UtcNow;
            if (FrozenLotExpiry.EffectiveStatus(lot, FrozenLotExpiry.BusinessDate(now)) != FrozenLotStatus.Expired)
                throw AppException.Conflict("Chỉ xử lý tồn của lô đã hết hạn.");

            var reason = request.Reason?.Trim();
            if (string.IsNullOrEmpty(reason) || reason.Length > 500)
                throw AppException.BadRequest("Nhập lý do xử lý từ 1 đến 500 ký tự.");
            if (lot.Quantity <= 0 || request.Quantity != lot.Quantity || request.WeightKg != lot.WeightKg)
                throw AppException.Conflict("Số lượng hoặc khối lượng tồn đã thay đổi. Hãy kiểm tra lại toàn bộ tồn.");
            if (await HasActiveOutboundAsync(id, token))
                throw AppException.Conflict("Hãy hủy các yêu cầu xuất còn mở trước khi xử lý tồn hết hạn.");

            var items = await _uow.FrozenCrabItems.FindAsync(
                item => item.FrozenLotId == id && item.StockState == "Available", token);
            var actor = _currentUser.UserId;
            var areaId = lot.FarmingAreaId!.Value;
            var transaction = new FrozenStorageTransaction
            {
                TransactionCode = NewTransactionCode(FrozenStorageTransactionType.ExpiryDisposal),
                Type = FrozenStorageTransactionType.ExpiryDisposal,
                Status = FrozenStorageTransactionStatus.Completed,
                FarmingAreaId = areaId,
                FrozenLotId = id,
                RequestedQuantity = lot.Quantity,
                RequestedWeightKg = lot.WeightKg,
                ActualQuantity = lot.Quantity,
                ActualWeightKg = lot.WeightKg,
                CreatedByUserId = actor,
                PerformedByUserId = actor,
                PerformedAt = now.UtcDateTime
            };
            await _uow.FrozenStorageTransactions.AddAsync(transaction, token);
            await _uow.FrozenInventoryAdjustments.AddAsync(new FrozenInventoryAdjustment
            {
                FrozenLotId = id,
                FrozenStorageTransactionId = transaction.Id,
                FarmingAreaId = areaId,
                QuantityBefore = lot.Quantity,
                QuantityAfter = 0,
                QuantityDelta = -lot.Quantity,
                WeightBeforeKg = lot.WeightKg,
                WeightAfterKg = 0,
                WeightDeltaKg = -lot.WeightKg,
                PerformedByUserId = actor,
                Reason = reason
            }, token);
            foreach (var item in items)
            {
                item.StockState = "Disposed";
                item.OutboundTransactionId = transaction.Id;
                _uow.FrozenCrabItems.Update(item);
            }
            lot.Quantity = 0;
            lot.WeightKg = 0;
            lot.Status = FrozenLotStatus.Expired;
            lot.IsOpenForInbound = false;
            lot.ConcurrencyVersion++;
            _uow.FrozenLots.Update(lot);
            await SaveInventoryChangesAsync(token);
            return ApiResponse.Ok("Đã ghi nhận xử lý tồn hết hạn.");
        }, ct);
}
