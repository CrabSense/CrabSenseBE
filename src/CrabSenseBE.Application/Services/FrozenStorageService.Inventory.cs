using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.FrozenStorage;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using ZXing;
using ZXing.Common;
using ZXing.SkiaSharp;

namespace CrabSenseBE.Application.Services;


public partial class FrozenStorageService
{
    private static void ConfirmFrozenItem(FrozenCrabItem item, FrozenLot lot, DateTime at)
    {
        if (item.HarvestDate > at || lot.ExpiryDate.Date < FrozenLotExpiry.BusinessDate(new DateTimeOffset(at)))
            throw AppException.Conflict("Thời điểm cấp đông không hợp lệ.");
        item.FrozenDate = at;
        item.ExpiryDate = lot.ExpiryDate;
        item.StockState = "Available";
    }

    private static FrozenLotDto MapToDto(FrozenLot lot)
    {
        var effectiveStatus = FrozenLotExpiry.EffectiveStatus(
            lot,
            FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow));

        return new FrozenLotDto(
            lot.Id,
            lot.LotCode,
            lot.HarvestVoucherId,
            lot.FrozenDate,
            lot.ExpiryDate,
            lot.WeightKg,
            lot.Grade,
            lot.Quantity,
            effectiveStatus.ToString(),
            lot.StorageLocation,
            lot.CreatedAt,
            lot.UpdatedAt,
            lot.FarmingAreaId,
            lot.IsOpenForInbound && effectiveStatus != FrozenLotStatus.Expired,
            lot.CapacityKg);
    }

    private async Task<List<FrozenLot>> ScopedLotsAsync(CancellationToken ct)
    {
        var allowed = await _areas.AreaIdsAsync(ct);
        return (await _uow.FrozenLots.GetAllAsync(ct))
            .Where(lot => allowed is null
                || (lot.FarmingAreaId is Guid areaId && allowed.Contains(areaId)))
            .ToList();
    }

    private async Task EnsureLotAreaAsync(FrozenLot lot, CancellationToken ct)
    {
        if (lot.FarmingAreaId is not Guid areaId || areaId == Guid.Empty)
            throw AppException.Forbidden("Lô đông chưa xác định khu sở hữu.");
        await _areas.EnsureAsync(areaId, manage: false, ct);
    }

    private async Task<FrozenStorageTransaction> GetTransactionAsync(
        Guid id, CancellationToken ct)
    {
        var transaction = await _uow.FrozenStorageTransactions.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Frozen storage transaction");
        await _areas.EnsureAsync(transaction.FarmingAreaId, manage: false, ct);
        return transaction;
    }

    private static string NewTransactionCode(FrozenStorageTransactionType type)
    {
        var prefix = type switch
        {
            FrozenStorageTransactionType.Inbound => "IN",
            FrozenStorageTransactionType.ExpiryDisposal => "EXP",
            _ => "OUT"
        };
        return $"{prefix}-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}"[..30];
    }

    private static FrozenStorageTransactionDto MapTransaction(
        FrozenStorageTransaction transaction) => new(
        transaction.Id,
        transaction.TransactionCode,
        transaction.FrozenLotId,
        transaction.FarmingAreaId,
        transaction.HarvestVoucherId,
        transaction.Type.ToString(),
        transaction.Status.ToString(),
        transaction.RequestedQuantity,
        transaction.RequestedWeightKg,
        transaction.ActualQuantity,
        transaction.ActualWeightKg,
        transaction.CreatedByUserId,
        transaction.ApprovedByUserId,
        transaction.ApprovedAt,
        transaction.RejectionReason,
        transaction.PerformedByUserId,
        transaction.PerformedAt,
        transaction.Notes,
        transaction.CreatedAt,
        transaction.ApprovedQuantity,
        transaction.ApprovedWeightKg,
        transaction.QuantityVariance,
        transaction.WeightVarianceKg,
        transaction.VarianceReason,
        transaction.CancelledByUserId,
        transaction.CancelledAt,
        transaction.CancellationReason,
        transaction.StorageLocation,
        transaction.SoftshellStorageLocation,
        transaction.HardshellStorageLocation,
        transaction.DispatchRequestId);

    private async Task SaveInventoryChangesAsync(CancellationToken ct)
    {
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "Dữ liệu kho vừa được thay đổi bởi giao dịch khác. Vui lòng tải lại trước khi tiếp tục.");
        }
        catch (DbUpdateException exception) when (
            exception.Entries.Any(entry => entry.Entity is FrozenInventoryAdjustment))
        {
            throw AppException.Conflict(
                "Giao dịch kho đã được xử lý hoặc dữ liệu tồn kho vừa thay đổi.");
        }
    }

    private static FrozenInventoryAdjustmentDto MapAdjustment(
        FrozenInventoryAdjustment adjustment) => new(
        adjustment.Id,
        adjustment.FrozenLotId,
        adjustment.FrozenStorageTransactionId,
        adjustment.FarmingAreaId,
        adjustment.QuantityDelta,
        adjustment.WeightDeltaKg,
        adjustment.QuantityBefore,
        adjustment.QuantityAfter,
        adjustment.WeightBeforeKg,
        adjustment.WeightAfterKg,
        adjustment.PerformedByUserId,
        adjustment.Reason is null ? null : NormalizeOptionalText(string.Join("\n",
            adjustment.Reason.Split('\n').Where(line => !IsFrozenSnapshotLine(line)))),
        adjustment.CreatedAt);

    private async Task<FrozenInventoryOpeningBalanceDto> MapOpeningBalanceAsync(
        FrozenInventoryOpeningBalance balance,
        CancellationToken ct)
    {
        var lot = await _uow.FrozenLots.GetByIdAsync(balance.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        var adjustments = await _uow.FrozenInventoryAdjustments.FindAsync(
            item => item.FrozenLotId == balance.FrozenLotId, ct);
        var quantityDelta = adjustments.Sum(item => item.QuantityDelta);
        var weightDelta = decimal.Round(
            adjustments.Sum(item => item.WeightDeltaKg), 3);
        var expectedQuantity = balance.OpeningQuantity + quantityDelta;
        var expectedWeight = decimal.Round(balance.OpeningWeightKg + weightDelta, 3);

        return new FrozenInventoryOpeningBalanceDto(
            balance.Id,
            balance.FrozenLotId,
            balance.FarmingAreaId,
            balance.OpeningQuantity,
            balance.OpeningWeightKg,
            balance.OpeningDate,
            balance.Source,
            balance.VerificationStatus.ToString(),
            balance.VerifiedByUserId,
            balance.VerifiedAt,
            balance.VerificationNote,
            quantityDelta,
            weightDelta,
            expectedQuantity,
            expectedWeight,
            lot.Quantity,
            lot.WeightKg,
            expectedQuantity == lot.Quantity && expectedWeight == lot.WeightKg);
    }

    private async Task EnsureOpeningBalanceManagerAsync(CancellationToken ct)
    {
        var user = await _areas.CurrentUserAsync(ct);
        if (user is not null && user.Role != UserRole.FarmManager)
            throw AppException.Forbidden(
                "Chỉ Farm Manager được rà soát và xác nhận số dư đầu kỳ.");
    }


    private static void EnsureNotExpired(FrozenLot lot)
    {
        var businessDate = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);
        if (FrozenLotExpiry.EffectiveStatus(lot, businessDate) == FrozenLotStatus.Expired)
            throw AppException.Conflict("Lô cấp đông đã quá hạn.");
    }

    private Task<bool> HasActiveOutboundAsync(
        Guid lotId, CancellationToken ct, Guid? excludingTransactionId = null, bool legacyOnly = false) =>
        _uow.FrozenStorageTransactions.AnyAsync(
            row => row.FrozenLotId == lotId
                && row.Type == FrozenStorageTransactionType.Outbound
                && (!legacyOnly || row.DispatchRequestId == null)
                && (excludingTransactionId == null || row.Id != excludingTransactionId)
                && (row.Status == FrozenStorageTransactionStatus.PendingApproval
                    || row.Status == FrozenStorageTransactionStatus.Approved),
            ct);

    private async Task EnsureInboundAllowedAsync(FrozenLot lot, CancellationToken ct)
    {
        EnsureNotExpired(lot);

        // Phiếu xuất chờ duyệt đã đóng nhập dù trạng thái lô vẫn là Available.
        if (lot.Status == FrozenLotStatus.Reserved || await HasActiveOutboundAsync(lot.Id, ct, legacyOnly: true))
            throw AppException.Conflict(
                "Lô đang có phiếu xuất hoặc đang được giữ chỗ. Hãy xử lý phiếu xuất trước khi nhập thêm cua.");
    }

    private static string NormalizeGroupValue(
        string? value,
        string fallback)
    {
        return string.IsNullOrWhiteSpace(value)
            ? fallback
            : value.Trim();
    }

    private sealed record FrozenInventoryItem(
        FrozenLot Lot,
        FrozenLotStatus Status);

    private static string GetAgingStatus(int remainingDays)
    {
        if (remainingDays < 0)
        {
            return "Expired";
        }

        if (remainingDays <= 30)
        {
            return "Warning";
        }

        return "Healthy";
    }

    private static string GetExpiryAlertLevel(
        int remainingDays,
        int warningDays)
    {
        if (remainingDays == 0)
        {
            return "Critical";
        }

        var criticalThreshold = Math.Max(
            1,
            Math.Min(7, warningDays / 3));

        if (remainingDays <= criticalThreshold)
        {
            return "Critical";
        }

        return "Warning";
    }
    //Xử lí duyệt xuất kho
    private async Task<ApiResponse<FrozenStorageTransactionDto>>
    ApproveOutboundTransactionAsync(
        FrozenStorageTransaction transaction,
        FrozenLot lot,
        CancellationToken ct)
    {
        if (lot.Status != FrozenLotStatus.Available)
            throw AppException.Conflict("Lô không còn ở trạng thái Available.");

        var requestedWeight = decimal.Round(
            transaction.RequestedWeightKg, 3, MidpointRounding.AwayFromZero);
        var lotWeight = decimal.Round(
            lot.WeightKg, 3, MidpointRounding.AwayFromZero);

        if (transaction.RequestedQuantity != lot.Quantity
            || requestedWeight != lotWeight)
            throw AppException.Conflict(
                "Số lượng hoặc trọng lượng của lô đã thay đổi; cần lập lại phiếu xuất.");

        lot.Status = FrozenLotStatus.Reserved;
        lot.ConcurrencyVersion++;
        _uow.FrozenLots.Update(lot);

        MarkTransactionApproved(transaction);
        _uow.FrozenStorageTransactions.Update(transaction);

        await SaveInventoryChangesAsync(ct);
        // Gửi thông báo cho Staff đã tạo phiếu xuất kho về kết quả duyệt.
        await _notifications.NotifyAfterSaveAsync(
    NotificationTypeCodes.OutboundApproved,
    $"Phiếu xuất kho {transaction.TransactionCode} đã được phê duyệt. Bạn có thể xuất {FrozenLotNotificationName.Display(lot)}.",
    areaId: transaction.FarmingAreaId,
    tokens: new Dictionary<string, string?> { ["targetType"] = "frozen_outbound", ["targetId"] = transaction.Id.ToString() },
    ct: ct,
    recipientUserIds: [transaction.CreatedByUserId]);

        return ApiResponse<FrozenStorageTransactionDto>.Ok(
            MapTransaction(transaction),
            "Đã duyệt phiếu xuất; lô đã được giữ chỗ.");
    }
    //Xử lí duyệt nhập kho
    private async Task<ApiResponse<FrozenStorageTransactionDto>>
        ApproveInboundTransactionAsync(
            FrozenStorageTransaction transaction,
            FrozenLot lot,
            CancellationToken ct)
    {
        await EnsureInboundAllowedAsync(lot, ct);

        // Nhập thường: duyệt trước, Staff cập nhật tồn bằng /execute.
        if (transaction.HarvestVoucherId is not Guid voucherId)
        {
            MarkTransactionApproved(transaction);
            lot.ConcurrencyVersion++;
            _uow.FrozenLots.Update(lot);
            _uow.FrozenStorageTransactions.Update(transaction);
            await SaveInventoryChangesAsync(ct);

            return ApiResponse<FrozenStorageTransactionDto>.Ok(
                MapTransaction(transaction), "Đã duyệt phiếu nhập kho.");
        }

        // Nhập từ Harvest Voucher: Manager duyệt và cập nhật tồn ngay.
        var voucher = await _uow.HarvestVouchers.GetByIdAsync(voucherId, ct)
            ?? throw AppException.Conflict("Không tìm thấy Harvest Voucher của phiếu nhập.");

        if (voucher.Status != HarvestStatus.Completed
            || voucher.FarmingAreaId != transaction.FarmingAreaId
            || lot.FarmingAreaId != transaction.FarmingAreaId)
            throw AppException.Conflict(
                "Harvest Voucher và Frozen Lot không còn hợp lệ cho khu của phiếu nhập.");

        var lines = (await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == voucherId, ct)).ToList();

        if (lines.Count == 0)
            throw AppException.Conflict("Harvest Voucher không có Harvest Line để nhập kho.");

        var lineIds = lines.Select(line => line.Id).ToHashSet();
        var pendingItems = (await _uow.FrozenCrabItems.FindAsync(
            item => item.FrozenLotId == lot.Id
                && item.StockState == "PendingInbound"
                && lineIds.Contains(item.HarvestLineId),
            ct)).ToList();

        if (pendingItems.Count != lines.Count)
            throw AppException.Conflict(
                "Số cua chờ nhập không khớp với chi tiết phiếu thu hoạch.");

        var quantity = pendingItems.Count;
        var weightKg = decimal.Round(
            pendingItems.Sum(item => item.WeightGram) / 1000m,
            3,
            MidpointRounding.AwayFromZero);

        if (quantity != transaction.RequestedQuantity
            || weightKg != transaction.RequestedWeightKg)
            throw AppException.Conflict(
                "Số lượng hoặc trọng lượng của Voucher đã thay đổi sau khi lập phiếu.");

        if (quantity <= 0 || weightKg <= 0)
            throw AppException.Conflict("Số lượng hoặc trọng lượng nhập kho không hợp lệ.");

        FrozenInboundLocations? locations = null;
        var typeByLine = lines.ToDictionary(x => x.Id, x => x.IsSoftshell);
        if (transaction.SoftshellStorageLocation is not null || transaction.HardshellStorageLocation is not null)
        {
            // Phiếu mới lưu nhóm rõ ràng. Phiếu đang chờ từ bản cũ vẫn xử lý được.
            locations = FrozenInboundLocations.Resolve(typeByLine.Values,
                transaction.SoftshellStorageLocation, transaction.HardshellStorageLocation, null);
            var onHand = await LoadDispatchStockAsync(lot.Id, ct);
            foreach (var row in onHand)
            {
                if (row.Candidate.IsSoftshell is not bool kind ||
                    row.Item.InboundStorageLocation is not string existing) continue;
                if (locations.ForType(!kind) is string incoming &&
                    FrozenInboundLocations.SamePosition(existing, incoming))
                    throw AppException.Conflict("Vị trí đã chứa loại cua khác trong lô này.");
            }
        }

        var quantityBefore = lot.Quantity;
        var weightBefore = lot.WeightKg;
        var quantityAfter = quantityBefore + quantity;
        var weightAfter = decimal.Round(weightBefore + weightKg, 3);
        var now = DateTime.UtcNow;

        var adjustment = new FrozenInventoryAdjustment
        {
            FrozenLotId = lot.Id,
            FrozenStorageTransactionId = transaction.Id,
            FarmingAreaId = transaction.FarmingAreaId,
            QuantityDelta = quantity,
            WeightDeltaKg = weightKg,
            QuantityBefore = quantityBefore,
            QuantityAfter = quantityAfter,
            WeightBeforeKg = weightBefore,
            WeightAfterKg = weightAfter,
            PerformedByUserId = _currentUser.UserId,
            Reason = transaction.Notes
        };

        foreach (var item in pendingItems)
        {
            if (!item.FrozenBinId.HasValue)
                item.InboundStorageLocation = locations?.ForType(typeByLine[item.HarvestLineId]);
            item.StockedAt = transaction.CreatedAt;
            ConfirmFrozenItem(item, lot, DateTime.UtcNow);
            _uow.FrozenCrabItems.Update(item);
        }

        lot.Quantity = quantityAfter;
        lot.WeightKg = weightAfter;
        lot.Status = FrozenLotStatus.Available;
        lot.ConcurrencyVersion++;

        transaction.Status = FrozenStorageTransactionStatus.Completed;
        transaction.ApprovedByUserId = _currentUser.UserId;
        transaction.ApprovedAt = now;
        transaction.ApprovedQuantity = quantity;
        transaction.ApprovedWeightKg = weightKg;
        transaction.ActualQuantity = quantity;
        transaction.ActualWeightKg = weightKg;
        transaction.QuantityVariance = 0;
        transaction.WeightVarianceKg = 0;
        transaction.PerformedByUserId = _currentUser.UserId;
        transaction.PerformedAt = now;
        transaction.RejectionReason = null;
        transaction.ConcurrencyVersion++;

        _uow.FrozenLots.Update(lot);
        _uow.FrozenStorageTransactions.Update(transaction);
        await _uow.FrozenInventoryAdjustments.AddAsync(adjustment, ct);
        await SaveInventoryChangesAsync(ct);
        // Gửi thông báo cho Staff đã tạo phiếu nhập kho về kết quả duyệt.
        await _notifications.NotifyAfterSaveAsync(
    NotificationTypeCodes.HarvestInboundApproved,
    $"Phiếu nhập kho {transaction.TransactionCode} đã được duyệt. Cua đã được nhập vào {FrozenLotNotificationName.Display(lot)}.",
    areaId: transaction.FarmingAreaId,
    tokens: new Dictionary<string, string?> { ["targetType"] = "frozen_inbound", ["targetId"] = transaction.Id.ToString() },
    ct: ct,
    recipientUserIds: [transaction.CreatedByUserId]);
        return ApiResponse<FrozenStorageTransactionDto>.Ok(
            MapTransaction(transaction),
            "Đã duyệt phiếu nhập và cập nhật tồn kho.");
    }
    // Cập nhật trạng thái phiếu nhập/xuất kho sang Approved, ghi nhận người duyệt và thời điểm duyệt.
    private void MarkTransactionApproved(FrozenStorageTransaction transaction)
    {
        transaction.Status = FrozenStorageTransactionStatus.Approved;
        transaction.ApprovedByUserId = _currentUser.UserId;
        transaction.ApprovedAt = DateTime.UtcNow;
        transaction.ApprovedQuantity = transaction.RequestedQuantity;
        transaction.ApprovedWeightKg = transaction.RequestedWeightKg;
        transaction.RejectionReason = null;
        transaction.ConcurrencyVersion++;
    }
}
