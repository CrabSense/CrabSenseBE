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
    public async Task<ApiResponse<FrozenStorageTransactionDto>> GetTransactionDetailAsync(
        Guid id, CancellationToken ct = default)
    {
        // Dùng cùng kiểm tra quyền theo khu như khi xử lý giao dịch.
        var transaction = await GetTransactionAsync(id, ct);
        var rows = await MapTransactionsWithInboundDeadlineAsync([transaction], ct);
        return ApiResponse<FrozenStorageTransactionDto>.Ok(rows[0]);
    }

    public async Task<ApiResponse<IEnumerable<FrozenStorageTransactionDto>>> GetTransactionsAsync(
        CancellationToken ct = default, FrozenTransactionListFilter? filter = null)
    {
        var allowed = await _areas.AreaIdsAsync(ct);
        if (filter is not null)
        {
            if (filter.AreaId is Guid area) await _areas.EnsureAsync(area, manage: false, ct);
            var offset = FrozenListOffset(filter.Page, filter.PageSize);
            var query = _uow.FrozenStorageTransactions.Query().AsNoTracking();
            query = query.Where(x => x.DispatchRequestId == null ||
                x.Status == FrozenStorageTransactionStatus.Completed);
            if (allowed is not null) query = query.Where(x => allowed.Contains(x.FarmingAreaId));
            if (filter.AreaId is Guid scope) query = query.Where(x => x.FarmingAreaId == scope);
            if (filter.LotId is Guid lotId) query = query.Where(x => x.FrozenLotId == lotId);
            if (filter.Type is FrozenStorageTransactionType type)
            {
                if (!Enum.IsDefined(type)) throw AppException.BadRequest("Loại phiếu kho đông không hợp lệ.");
                query = query.Where(x => x.Type == type);
            }
            if (filter.OpenOnly is bool open)
                query = query.Where(x => (x.Status == FrozenStorageTransactionStatus.PendingApproval ||
                    x.Status == FrozenStorageTransactionStatus.Approved) == open);
            var rows = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Skip(offset).Take(filter.PageSize).ToListAsync(ct);
            return ApiResponse<IEnumerable<FrozenStorageTransactionDto>>.Ok(
                await MapTransactionsWithInboundDeadlineAsync(rows, ct));
        }
        var transactions = (await _uow.FrozenStorageTransactions.GetAllAsync(ct))
            .Where(item => item.DispatchRequestId == null ||
                item.Status == FrozenStorageTransactionStatus.Completed)
            .Where(item => allowed is null || allowed.Contains(item.FarmingAreaId))
            .OrderByDescending(item => item.CreatedAt)
            .ToList();
        return ApiResponse<IEnumerable<FrozenStorageTransactionDto>>.Ok(
            await MapTransactionsWithInboundDeadlineAsync(transactions, ct));
    }

    private async Task<List<FrozenStorageTransactionDto>> MapTransactionsWithInboundDeadlineAsync(
        IReadOnlyList<FrozenStorageTransaction> transactions, CancellationToken ct)
    {
        var ids = transactions.Where(row => row.Type == FrozenStorageTransactionType.Inbound)
            .Select(row => row.HarvestVoucherId).OfType<Guid>().Distinct().ToArray();
        if (ids.Length == 0) return transactions.Select(MapTransaction).ToList();

        var vouchers = (await _uow.HarvestVouchers.FindAsync(voucher => ids.Contains(voucher.Id), ct))
            .ToDictionary(voucher => voucher.Id);
        var lines = (await _uow.HarvestLines.FindAsync(line => ids.Contains(line.HarvestVoucherId), ct))
            .ToLookup(line => line.HarvestVoucherId);
        var assignmentDeadlines = await FrozenInboundDeadline.AssignmentDeadlinesAsync(
            _uow, lines.SelectMany(group => group), ct);
        return transactions.Select(row =>
        {
            var dto = MapTransaction(row);
            if (row.Type != FrozenStorageTransactionType.Inbound || row.HarvestVoucherId is not Guid id
                || !vouchers.TryGetValue(id, out var voucher) || voucher.FarmingAreaId != row.FarmingAreaId)
                return dto;
            var deadline = FrozenInboundDeadline.Calculate(voucher, lines[id], assignmentDeadlines);
            return dto with
            {
                InboundDeadlineUtc = deadline,
                InboundSubmittedLate = FrozenInboundDeadline.IsLate(row.CreatedAt, deadline),
            };
        }).ToList();
    }

    public async Task<ApiResponse<FrozenStorageTransactionDto>> CreateTransactionAsync(
        CreateFrozenStorageTransactionRequest request,
        CancellationToken ct = default)
    {
        if (!string.Equals(request.Type, nameof(FrozenStorageTransactionType.Inbound), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(request.Type, nameof(FrozenStorageTransactionType.Outbound), StringComparison.OrdinalIgnoreCase))
            throw AppException.BadRequest("Type phải là Inbound hoặc Outbound.");
        var type = Enum.Parse<FrozenStorageTransactionType>(request.Type, ignoreCase: true);
        if (request.RequestedQuantity <= 0 || decimal.Round(request.RequestedWeightKg, 3) <= 0)
            throw AppException.BadRequest("Số lượng và trọng lượng dự kiến phải lớn hơn 0.");

        var lot = await _uow.FrozenLots.GetByIdAsync(request.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        await EnsureLotAreaAsync(lot, ct);
        if (lot.FarmingAreaId is not Guid areaId)
            throw AppException.Conflict("Lô đông chưa xác định khu sở hữu.");
        if (await _uow.FrozenCrabItems.AnyAsync(item => item.FrozenLotId == lot.Id &&
            item.FrozenBinId.HasValue && (item.StockState == "Available" || item.StockState == "PendingInbound"), ct))
            throw AppException.Conflict("Lô đang quản lý theo ngăn. Hãy sử dụng luồng nhập/xuất theo ngăn.");
        if (type == FrozenStorageTransactionType.Outbound)
        {
            EnsureNotExpired(lot);
            if (lot.Status != FrozenLotStatus.Available)
                throw AppException.Conflict("Chỉ lô Available mới được lập phiếu xuất.");

            var hasPendingCrabs = await _uow.FrozenCrabItems.AnyAsync(
                item => item.FrozenLotId == lot.Id
                    && item.StockState == "PendingInbound",
                ct);

            if (hasPendingCrabs)
                throw AppException.Conflict(
                    "Lô còn cua chờ nhập kho. Hãy hoàn tất nhập trước khi lập phiếu xuất.");

            var hasOpenTransaction = await _uow.FrozenStorageTransactions.AnyAsync(
                row => row.FrozenLotId == lot.Id
                    && (row.Status == FrozenStorageTransactionStatus.PendingApproval
                        || row.Status == FrozenStorageTransactionStatus.Approved),
                ct);

            if (hasOpenTransaction)
                throw AppException.Conflict(
                    "Lô còn phiếu nhập hoặc xuất đang xử lý.");

            var requestedWeight = decimal.Round(
                request.RequestedWeightKg, 3, MidpointRounding.AwayFromZero);
            var lotWeight = decimal.Round(
                lot.WeightKg, 3, MidpointRounding.AwayFromZero);

            if (request.RequestedQuantity != lot.Quantity || requestedWeight != lotWeight)
                throw AppException.Conflict(
                    "Phiếu xuất phải bao gồm toàn bộ số lượng và trọng lượng hiện có của lô.");

            if (!FrozenMonthPolicy.IsMonthly(lot)) lot.IsOpenForInbound = false;
        }
        else
        {
            if (FrozenMonthPolicy.IsMonthly(lot))
                throw AppException.Conflict("Lô tháng chỉ nhận cua qua phiếu thu hoạch đã phân ngăn.");
            FrozenMonthPolicy.EnsureNewInbound(lot, DateTimeOffset.UtcNow);
            await EnsureInboundAllowedAsync(lot, ct);
        }

        // Lập phiếu và tăng phiên bản lô trong cùng lần lưu để phát hiện nhập/xuất đồng thời.
        lot.ConcurrencyVersion++;
        _uow.FrozenLots.Update(lot);

        var notes = NormalizeOptionalText(request.Notes);
        if (ContainsFrozenSnapshotMarker(notes))
            throw AppException.BadRequest("Ghi chú chứa ký hiệu dành riêng của hệ thống.");
        if (type == FrozenStorageTransactionType.Outbound)
        {
            var items = await _uow.FrozenCrabItems.FindAsync(x => x.FrozenLotId == lot.Id && x.StockState == "Available", ct);
            var ids = items.Select(x => x.Id).Order().ToArray();
            if (ids.Length > 0)
                notes = $"{notes}\n{FrozenItemSnapshotPrefix}{string.Join(",", ids)}".Trim();
        }
        var transaction = new FrozenStorageTransaction
        {
            TransactionCode = NewTransactionCode(type),
            FrozenLotId = lot.Id,
            FarmingAreaId = areaId,
            Type = type,
            Status = FrozenStorageTransactionStatus.PendingApproval,
            RequestedQuantity = request.RequestedQuantity,
            RequestedWeightKg = decimal.Round(request.RequestedWeightKg, 3),
            CreatedByUserId = _currentUser.UserId,
            Notes = notes,
            StorageLocation = type == FrozenStorageTransactionType.Inbound
                ? ValidateInboundLocation(request.StorageLocation) : null
        };
        await _uow.FrozenStorageTransactions.AddAsync(transaction, ct);
        await SaveInventoryChangesAsync(ct);
        // Gửi thông báo cho Farm Manager duyệt phiếu xuất kho.
        if (type == FrozenStorageTransactionType.Outbound)
        {
            await _notifications.NotifyAfterSaveAsync(
                NotificationTypeCodes.OutboundPendingApproval,
                $"Phiếu xuất kho {transaction.TransactionCode} của {FrozenLotNotificationName.Display(lot)} đang chờ phê duyệt.",
                areaId: transaction.FarmingAreaId,
                tokens: new Dictionary<string, string?> { ["targetType"] = "frozen_outbound", ["targetId"] = transaction.Id.ToString() },
                ct: ct);
        }
        return ApiResponse<FrozenStorageTransactionDto>.Ok(
            MapTransaction(transaction), "Đã lập phiếu nhập/xuất kho, chờ Farm Manager duyệt.");
    }

    public async Task<ApiResponse<FrozenStorageTransactionDto>>
        ApproveTransactionAsync(Guid id, CancellationToken ct = default)
    {
        var transaction = await GetTransactionAsync(id, ct);
        EnsureLegacyTransaction(transaction);

        if (transaction.Status != FrozenStorageTransactionStatus.PendingApproval)
            throw AppException.Conflict("Chỉ phiếu đang chờ duyệt mới được duyệt.");

        if (transaction.CreatedByUserId == _currentUser.UserId)
            throw AppException.Forbidden("Người lập phiếu không được tự duyệt.");

        var lot = await _uow.FrozenLots.GetByIdAsync(transaction.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");

        await EnsureLotAreaAsync(lot, ct);

        if (transaction.Type == FrozenStorageTransactionType.Outbound)
        {
            EnsureNotExpired(lot);
            return await ApproveOutboundTransactionAsync(transaction, lot, ct);
        }

        if (transaction.Type == FrozenStorageTransactionType.Inbound)
            return await ApproveInboundTransactionAsync(transaction, lot, ct);

        throw AppException.Conflict("Loại giao dịch kho không hợp lệ.");
    }

    public async Task<ApiResponse<FrozenStorageTransactionDto>> RejectTransactionAsync(
        Guid id,
        RejectFrozenStorageTransactionRequest request,
        CancellationToken ct = default)
    {
        var reason = NormalizeOptionalText(request.Reason);
        if (reason is null)
            throw AppException.BadRequest("Cần ghi lý do từ chối.");
        var transaction = await GetTransactionAsync(id, ct);
        EnsureLegacyTransaction(transaction);
        if (transaction.Status != FrozenStorageTransactionStatus.PendingApproval)
            throw AppException.Conflict("Chỉ phiếu đang chờ duyệt mới được từ chối.");
        if (transaction.CreatedByUserId == _currentUser.UserId)
            throw AppException.Forbidden("Người lập phiếu không được tự từ chối giao dịch kho.");
        // Chỉ mở lại lô còn hạn khi khu chưa có lô mở khác và lô không còn phiếu xuất đang xử lý.
        if (transaction.Type == FrozenStorageTransactionType.Outbound)
        {
            var lot = await _uow.FrozenLots.GetByIdAsync(
                transaction.FrozenLotId, ct)
                ?? throw AppException.NotFound("Frozen lot");

            var businessDate = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);
            if (!FrozenMonthPolicy.IsMonthly(lot) &&
                FrozenLotExpiry.EffectiveStatus(lot, businessDate) == FrozenLotStatus.Available
                && lot.FarmingAreaId is Guid areaId
                && !await HasActiveOutboundAsync(lot.Id, ct, transaction.Id)
                && !await _uow.FrozenLots.AnyAsync(
                    other => other.Id != lot.Id
                        && other.FarmingAreaId == areaId
                        && other.IsOpenForInbound,
                    ct))
            {
                lot.IsOpenForInbound = true;
                lot.ConcurrencyVersion++;
                _uow.FrozenLots.Update(lot);
            }
        }
        transaction.Status = FrozenStorageTransactionStatus.Rejected;
        transaction.ApprovedByUserId = _currentUser.UserId;
        transaction.ApprovedAt = DateTime.UtcNow;
        transaction.RejectionReason = reason;
        transaction.ConcurrencyVersion++;
        _uow.FrozenStorageTransactions.Update(transaction);
        await SaveInventoryChangesAsync(ct);
        // Gửi thông báo cho người lập phiếu về việc từ chối.
        if (transaction.Type == FrozenStorageTransactionType.Outbound)
        {
            await _notifications.NotifyAfterSaveAsync(
        NotificationTypeCodes.OutboundRejected,
        $"Phiếu {transaction.TransactionCode} đã bị từ chối. Lý do: {reason}",
        areaId: transaction.FarmingAreaId,
        tokens: new Dictionary<string, string?> { ["targetType"] = "frozen_outbound", ["targetId"] = transaction.Id.ToString() },
        ct: ct,
        recipientUserIds: [transaction.CreatedByUserId]);
        }
        if (transaction.Type == FrozenStorageTransactionType.Inbound)
        {
            var voucher = transaction.HarvestVoucherId is Guid voucherId
                ? await _uow.HarvestVouchers.GetByIdAsync(voucherId, ct)
                : null;
            var reference = voucher is null ? transaction.TransactionCode
                : $"{voucher.VoucherCode} ({transaction.TransactionCode})";
            await _notifications.NotifyAfterSaveAsync(
                NotificationTypeCodes.HarvestInboundRejected,
                $"Phiếu nhập kho {reference} đã bị từ chối. Lý do: {reason}",
                areaId: transaction.FarmingAreaId,
                tokens: new Dictionary<string, string?>
                {
                    ["targetType"] = "frozen_inbound",
                    ["targetId"] = transaction.Id.ToString(),
                },
                ct: ct,
                recipientUserIds: [transaction.CreatedByUserId]);
        }
        return ApiResponse<FrozenStorageTransactionDto>.Ok(
            MapTransaction(transaction), "Đã từ chối phiếu nhập/xuất kho.");

    }

    public async Task<ApiResponse<FrozenStorageTransactionDto>> ExecuteTransactionAsync(
        Guid id,
        ExecuteFrozenStorageTransactionRequest request,
        CancellationToken ct = default)
    {
        if (request.ActualQuantity <= 0 || request.ActualWeightKg <= 0)
            throw AppException.BadRequest("Số lượng và trọng lượng thực tế phải lớn hơn 0.");
        var actualWeight = decimal.Round(request.ActualWeightKg, 3);
        if (actualWeight <= 0)
            throw AppException.BadRequest("Trọng lượng thực tế phải đạt độ chính xác 0.001 kg.");
        var transaction = await GetTransactionAsync(id, ct);
        EnsureLegacyTransaction(transaction);
        if (!Enum.IsDefined(transaction.Type))
            throw AppException.Conflict("Loại giao dịch kho không hợp lệ; cần đối soát dữ liệu.");
        if (transaction.Status != FrozenStorageTransactionStatus.Approved)
            throw AppException.Conflict("Chỉ phiếu đã được duyệt mới được thực hiện.");
        if (transaction.PerformedAt is not null
            || await _uow.FrozenInventoryAdjustments.AnyAsync(
                adjustment => adjustment.FrozenStorageTransactionId == id, ct))
            throw AppException.Conflict("Phiếu này đã cập nhật tồn kho.");

        var lot = await _uow.FrozenLots.GetByIdAsync(transaction.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        await EnsureLotAreaAsync(lot, ct);
        if (lot.FarmingAreaId != transaction.FarmingAreaId)
            throw AppException.Forbidden(
                "Phiếu nhập/xuất không thuộc khu sở hữu của lô đông.");
        if (transaction.Type == FrozenStorageTransactionType.Inbound)
            await EnsureInboundAllowedAsync(lot, ct);
        else
        {
            EnsureNotExpired(lot);
            if (lot.Status != FrozenLotStatus.Reserved)
                throw AppException.Conflict(
                    "Chỉ thực hiện xuất kho khi lô cấp đông đang được giữ cho phiếu xuất.");
        }

        var approvedQuantity = transaction.ApprovedQuantity
            ?? transaction.RequestedQuantity;
        var approvedWeight = transaction.ApprovedWeightKg
            ?? transaction.RequestedWeightKg;
        if (request.ActualQuantity > approvedQuantity
            || actualWeight > approvedWeight)
            throw AppException.Conflict(
                "Số lượng hoặc trọng lượng thực tế vượt mức đã duyệt. Cần lập và duyệt phiếu bổ sung.");

        if (transaction.Type == FrozenStorageTransactionType.Outbound &&
            (request.ActualQuantity != lot.Quantity || actualWeight != decimal.Round(lot.WeightKg, 3)
                || request.ActualQuantity != approvedQuantity || actualWeight != approvedWeight))
            throw AppException.Conflict("Phải xuất toàn bộ lô theo đúng phiếu đã duyệt.");
        var quantityVariance = request.ActualQuantity - approvedQuantity;
        var weightVariance = decimal.Round(actualWeight - approvedWeight, 3);
        var varianceReason = NormalizeOptionalText(request.VarianceReason);
        if ((quantityVariance < 0 || weightVariance < 0)
            && varianceReason is null)
            throw AppException.BadRequest(
                "Cần ghi lý do khi số lượng hoặc trọng lượng thực tế thấp hơn mức đã duyệt.");

        if (transaction.Type == FrozenStorageTransactionType.Inbound && lot.HarvestVoucherId is Guid sourceId)
            await ReserveHarvestCapacityAsync(lot, sourceId, request.ActualQuantity, actualWeight, ct);

        var quantityDelta = transaction.Type == FrozenStorageTransactionType.Inbound
            ? request.ActualQuantity
            : -request.ActualQuantity;
        var weightDelta = transaction.Type == FrozenStorageTransactionType.Inbound
            ? actualWeight
            : -actualWeight;
        var quantityAfter = lot.Quantity + quantityDelta;
        var weightAfter = lot.WeightKg + weightDelta;
        if (quantityAfter < 0 || weightAfter < 0)
            throw AppException.Conflict("Số tồn không đủ để thực hiện phiếu xuất kho.");
        if ((quantityAfter == 0) != (weightAfter == 0))
            throw AppException.Conflict(
                "Số lượng và trọng lượng tồn phải cùng về 0 khi xuất hết lô.");

        var trackedItems = (await _uow.FrozenCrabItems.FindAsync(x => x.FrozenLotId == lot.Id, ct)).ToList();
        if (trackedItems.Any(item => item.FrozenBinId.HasValue && item.StockState is "Available" or "PendingInbound"))
            throw AppException.Conflict("Lô có cua quản lý theo ngăn. Hãy sử dụng phiếu nhập thu hoạch hoặc yêu cầu xuất theo ngăn.");
        var selectedIds = request.FrozenCrabItemIds ?? [];
        if (transaction.Type == FrozenStorageTransactionType.Inbound)
        {
            var pendingItems = trackedItems
                .Where(x => x.StockState == "PendingInbound")
                .ToList();

            if (pendingItems.Count > 0)
            {
                // Mỗi con cua chỉ được nhận một lần trong cùng phiếu nhập.
                if (selectedIds.Count != selectedIds.Distinct().Count())
                    throw AppException.BadRequest(
                        "Danh sách cua nhập kho bị trùng.");

                if (selectedIds.Count != request.ActualQuantity)
                    throw AppException.Conflict(
                        "Số cua trong danh sách phải khớp số lượng thực nhập.");

                var selectedItems = pendingItems
                    .Where(item => selectedIds.Contains(item.Id))
                    .ToList();

                if (selectedItems.Count != selectedIds.Count)
                    throw AppException.Conflict(
                        "Có cua không thuộc lô này hoặc không còn chờ nhập.");

                var selectedWeightKg = decimal.Round(
                    selectedItems.Sum(item => item.WeightGram) / 1000m,
                    3,
                    MidpointRounding.AwayFromZero);

                if (selectedWeightKg != actualWeight)
                    throw AppException.Conflict(
                        "Tổng trọng lượng cua không khớp trọng lượng thực nhập.");

                // Chỉ tính cua vào tồn kho khi thực thi phiếu nhập đã duyệt.
                foreach (var item in selectedItems)
                    ConfirmFrozenItem(item, lot, DateTime.UtcNow);
            }
            else
            {
                if (selectedIds.Count != 0)
                    throw AppException.Conflict(
                        "Lô không còn cua chờ nhập.");

                // Giữ luồng nhập tồn tổng hợp cho lô chưa theo dõi từng con.
                if (trackedItems.Count != 0)
                    throw AppException.Conflict(
                        "Lô đã theo dõi từng con; không thể nhập tồn tổng hợp.");
            }
        }
        else if (trackedItems.Count != 0 || lot.HarvestVoucherId.HasValue)
        {
            if (trackedItems.Count == 0)
                throw AppException.Conflict("Cần có danh sách cua của lô có nguồn thu hoạch trước khi xuất.");
            if (trackedItems.Any(
        x => x.StockState is not ("Available" or "Dispatched" or "PendingInbound")))
                throw AppException.Conflict(
                    "Cần đối soát danh sách cua của lô cũ trước khi xuất kho.");
            var available = trackedItems.Where(x => x.StockState == "Available").ToList();
            var snapshot = transaction.Notes?.Split('\n').LastOrDefault();
            var snapshotChanged =
                snapshot?.StartsWith(FrozenItemSnapshotPrefix, StringComparison.Ordinal) == true
                    ? snapshot[FrozenItemSnapshotPrefix.Length..] != string.Join(",", available.Select(x => x.Id).Order())
                    // Phiếu đã lập ở phiên bản cũ vẫn kiểm tra được snapshot cũ.
                    : snapshot?.StartsWith(LegacyFrozenSnapshotPrefix, StringComparison.Ordinal) == true &&
                        snapshot[LegacyFrozenSnapshotPrefix.Length..] != string.Join(",", available.Select(x => x.BarcodeValue).OrderBy(x => x));
            if (snapshotChanged)
                throw AppException.Conflict("Danh sách cua đã thay đổi, cần đối soát lại phiếu.");
            if (available.Count != lot.Quantity || decimal.Round(available.Sum(x => x.WeightGram) / 1000m, 3, MidpointRounding.AwayFromZero) != lot.WeightKg)
                throw AppException.Conflict("Danh sách cua không khớp tồn lô; cần đối soát.");
            if (selectedIds.Count != request.ActualQuantity || selectedIds.Distinct().Count() != selectedIds.Count)
                throw AppException.BadRequest("Danh sách cua xuất kho phải đủ số lượng và không trùng.");
            var selected = available.Where(x => selectedIds.Contains(x.Id)).ToList();
            if (selected.Count != selectedIds.Count || decimal.Round(selected.Sum(x => x.WeightGram) / 1000m, 3, MidpointRounding.AwayFromZero) != actualWeight)
                throw AppException.Conflict("Có cua không khả dụng, sai lô hoặc không khớp trọng lượng xuất.");
            var remaining = available.Where(x => !selectedIds.Contains(x.Id)).ToList();
            if (decimal.Round(remaining.Sum(x => x.WeightGram) / 1000m, 3, MidpointRounding.AwayFromZero) != weightAfter)
                throw AppException.Conflict("Trọng lượng còn lại không khớp danh sách cua.");
            foreach (var item in selected)
            {
                item.StockState = "Dispatched";
                item.DispatchedAt = DateTime.UtcNow;
                item.OutboundTransactionId = transaction.Id;
                _uow.FrozenCrabItems.Update(item);
            }
        }
        else if (selectedIds.Count != 0)
            throw AppException.BadRequest("Lô tồn tổng hợp chưa có danh sách theo từng con.");

        var adjustment = new FrozenInventoryAdjustment
        {
            FrozenLotId = lot.Id,
            FrozenStorageTransactionId = transaction.Id,
            FarmingAreaId = transaction.FarmingAreaId,
            QuantityDelta = quantityDelta,
            WeightDeltaKg = decimal.Round(weightDelta, 3),
            QuantityBefore = lot.Quantity,
            QuantityAfter = quantityAfter,
            WeightBeforeKg = lot.WeightKg,
            WeightAfterKg = decimal.Round(weightAfter, 3),
            PerformedByUserId = _currentUser.UserId,
            Reason = varianceReason
                ?? NormalizeOptionalText(request.Notes)
                ?? transaction.Notes
        };
        lot.Quantity = adjustment.QuantityAfter;
        lot.WeightKg = adjustment.WeightAfterKg;
        lot.Status = lot.Quantity == 0
            ? (FrozenMonthPolicy.IsMonthly(lot) && lot.IsOpenForInbound
                ? FrozenLotStatus.Available : FrozenLotStatus.Shipped)
            : lot.Status == FrozenLotStatus.Shipped
                ? FrozenLotStatus.Available
                : lot.Status;
        transaction.ActualQuantity = request.ActualQuantity;
        transaction.ActualWeightKg = actualWeight;
        transaction.QuantityVariance = quantityVariance;
        transaction.WeightVarianceKg = weightVariance;
        transaction.VarianceReason = varianceReason;
        transaction.PerformedByUserId = _currentUser.UserId;
        transaction.PerformedAt = DateTime.UtcNow;
        transaction.Status = FrozenStorageTransactionStatus.Completed;
        if (NormalizeOptionalText(request.Notes) is { } executionNotes)
        {
            if (ContainsFrozenSnapshotMarker(executionNotes))
                throw AppException.BadRequest("Ghi chú chứa ký hiệu dành riêng của hệ thống.");
            var original = transaction.Notes?.Split('\n').LastOrDefault();
            transaction.Notes = original is not null && IsFrozenSnapshotLine(original)
                ? $"{executionNotes}\n{original}" : executionNotes;
        }
        lot.ConcurrencyVersion++;
        transaction.ConcurrencyVersion++;

        _uow.FrozenLots.Update(lot);
        _uow.FrozenStorageTransactions.Update(transaction);
        await _uow.FrozenInventoryAdjustments.AddAsync(adjustment, ct);
        await SaveInventoryChangesAsync(ct);
        // Gửi thông báo cho Farm Manager và người lập phiếu về việc hoàn tất.
        if (transaction.Type == FrozenStorageTransactionType.Outbound)
        {
            await _notifications.NotifyAfterSaveAsync(
                NotificationTypeCodes.OutboundCompletedManager,
                $"Phiếu xuất kho {transaction.TransactionCode} đã hoàn tất. {FrozenLotNotificationName.Display(lot)} còn tồn {lot.WeightKg:0.###} kg.",
                areaId: transaction.FarmingAreaId,
                tokens: new Dictionary<string, string?> { ["targetType"] = "frozen_outbound", ["targetId"] = transaction.Id.ToString() },
                ct: ct);

            if (transaction.PerformedByUserId is Guid performerId)
            {
                await _notifications.NotifyAfterSaveAsync(
                    NotificationTypeCodes.OutboundCompletedStaff,
                    $"Phiếu xuất kho {transaction.TransactionCode} đã hoàn tất thành công.",
                    areaId: transaction.FarmingAreaId,
                    tokens: new Dictionary<string, string?> { ["targetType"] = "frozen_outbound", ["targetId"] = transaction.Id.ToString() },
                    ct: ct,
                    recipientUserIds: [performerId]);
            }
        }
        return ApiResponse<FrozenStorageTransactionDto>.Ok(
            MapTransaction(transaction), "Đã thực hiện giao dịch và cập nhật tồn kho.");
    }

    // Hủy phiếu xuất kho đã duyệt nhưng chưa thực hiện, đồng thời mở lại lô cấp đông.
    public async Task<ApiResponse<FrozenStorageTransactionDto>>
    CancelOutboundTransactionAsync(
        Guid id,
        CancelFrozenOutboundRequest request,
        CancellationToken ct = default)
    {
        var reason = NormalizeOptionalText(request.Reason);
        if (reason is null || reason.Length > 500)
            throw AppException.BadRequest("Cần nhập lý do hủy từ 1 đến 500 ký tự.");

        if (!request.ConfirmedNotDispatched)
            throw AppException.BadRequest("Cần xác nhận hàng chưa rời kho.");

        var manager = await _areas.CurrentUserAsync(ct);
        if (manager is null || manager.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ Farm Manager được hủy phiếu xuất.");

        var transaction = await GetTransactionAsync(id, ct);
        EnsureLegacyTransaction(transaction);

        if (transaction.Type != FrozenStorageTransactionType.Outbound
            || transaction.Status != FrozenStorageTransactionStatus.Approved)
            throw AppException.Conflict("Chỉ được hủy phiếu xuất đã duyệt.");

        var hasAdjustment = await _uow.FrozenInventoryAdjustments.AnyAsync(
            row => row.FrozenStorageTransactionId == id, ct);
        var hasDispatchedItems = await _uow.FrozenCrabItems.AnyAsync(
            item => item.OutboundTransactionId == id, ct);

        if (transaction.PerformedAt is not null || hasAdjustment || hasDispatchedItems)
            throw AppException.Conflict("Phiếu đã ghi nhận xuất kho. Cần đối soát.");

        var lot = await _uow.FrozenLots.GetByIdAsync(transaction.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");

        if (lot.FarmingAreaId != transaction.FarmingAreaId)
            throw AppException.Forbidden("Phiếu xuất không thuộc khu sở hữu của lô.");

        var businessDate = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);
        var lotStatus = FrozenLotExpiry.EffectiveStatus(lot, businessDate);
        if (lotStatus is not (FrozenLotStatus.Reserved or FrozenLotStatus.Available or FrozenLotStatus.Expired))
            throw AppException.Conflict("Trạng thái lô cần được đối soát trước khi hủy.");

        var hasOtherApprovedOutbound = await _uow.FrozenStorageTransactions.AnyAsync(
            row => row.Id != id
                && row.FrozenLotId == lot.Id
                && row.Type == FrozenStorageTransactionType.Outbound
                && row.Status == FrozenStorageTransactionStatus.Approved,
            ct);

        if (hasOtherApprovedOutbound)
            throw AppException.Conflict("Lô có nhiều phiếu xuất đã duyệt. Cần đối soát.");

        // Hủy phiếu chỉ giải phóng giữ chỗ, lô quá hạn vẫn đóng nhận cua.
        lot.Status = lotStatus == FrozenLotStatus.Expired
            ? FrozenLotStatus.Expired
            : FrozenLotStatus.Available;
        if (lot.Status == FrozenLotStatus.Expired && !FrozenMonthPolicy.IsMonthly(lot))
            lot.IsOpenForInbound = false;
        lot.ConcurrencyVersion++;

        transaction.Status = FrozenStorageTransactionStatus.Cancelled;
        transaction.CancelledByUserId = manager.Id;
        transaction.CancelledAt = DateTime.UtcNow;
        transaction.CancellationReason = reason;
        transaction.ConcurrencyVersion++;

        _uow.FrozenLots.Update(lot);
        _uow.FrozenStorageTransactions.Update(transaction);
        await SaveInventoryChangesAsync(ct);

        return ApiResponse<FrozenStorageTransactionDto>.Ok(
            MapTransaction(transaction), "Đã hủy phiếu xuất và giải phóng lô.");
    }

    // Serialize inbound against the shared completed harvest voucher, not only
    // each individual frozen lot. Current stock + all recorded outbound is the
    // cumulative received amount (including legacy opening stock).
    private async Task ReserveHarvestCapacityAsync(FrozenLot lot, Guid voucherId,
        int quantity, decimal weightKg, CancellationToken ct)
    {
        var voucher = await _uow.HarvestVouchers.GetByIdAsync(voucherId, ct)
            ?? throw AppException.Conflict("Không tìm thấy nguồn thu hoạch.");
        if (voucher.Status != HarvestStatus.Completed || voucher.FarmingAreaId != lot.FarmingAreaId
            || voucher.FarmingAreaId is null)
            throw AppException.Conflict("Nguồn thu hoạch chưa hoàn tất hoặc sai khu.");
        var lots = (await _uow.FrozenLots.FindAsync(x => x.HarvestVoucherId == voucherId, ct)).ToList();
        if (lots.Any(x => x.FarmingAreaId != voucher.FarmingAreaId))
            throw AppException.Conflict("Nguồn thu hoạch có lô đông sai khu; cần đối soát.");
        if (lots.All(x => x.Id != lot.Id)) lots.Add(lot);
        var ids = lots.Select(x => x.Id).ToHashSet();
        var outbound = await _uow.FrozenInventoryAdjustments.FindAsync(
            x => ids.Contains(x.FrozenLotId) && x.QuantityDelta < 0, ct);
        var receivedQuantity = lots.Sum(x => (long)x.Quantity) - outbound.Sum(x => (long)x.QuantityDelta);
        var receivedWeight = lots.Sum(x => x.WeightKg) - outbound.Sum(x => x.WeightDeltaKg);
        if (receivedQuantity + quantity > voucher.TotalQuantity ||
            receivedWeight + weightKg > voucher.TotalWeightKg)
            throw AppException.Conflict("Tổng nhập kho vượt số lượng hoặc trọng lượng thu hoạch đã xác nhận.");
        // Existing EF concurrency token protects simultaneous receipt across lots.
        voucher.ConcurrencyVersion++;
        _uow.HarvestVouchers.Update(voucher);
    }

    public async Task<ApiResponse<IEnumerable<FrozenInventoryAdjustmentDto>>> GetAdjustmentsAsync(
        Guid? frozenLotId = null,
        CancellationToken ct = default)
    {
        if (frozenLotId is Guid lotId)
        {
            var lot = await _uow.FrozenLots.GetByIdAsync(lotId, ct)
                ?? throw AppException.NotFound("Frozen lot");
            await EnsureLotAreaAsync(lot, ct);
        }
        var allowed = await _areas.AreaIdsAsync(ct);
        var adjustments = (await _uow.FrozenInventoryAdjustments.GetAllAsync(ct))
            .Where(item => (frozenLotId is null || item.FrozenLotId == frozenLotId)
                && (allowed is null || allowed.Contains(item.FarmingAreaId)))
            .OrderByDescending(item => item.CreatedAt)
            .ToList();
        var rows = adjustments.Select(MapAdjustment).ToList();
        if (frozenLotId is Guid scopedLotId && adjustments.Count != 0)
        {
            var transactionIds = adjustments.Select(row => row.FrozenStorageTransactionId).Distinct().ToArray();
            var transactions = (await _uow.FrozenStorageTransactions.FindAsync(
                tx => tx.FrozenLotId == scopedLotId && transactionIds.Contains(tx.Id), ct))
                .ToDictionary(tx => tx.Id);
            var voucherIds = transactions.Values.Where(tx => tx.Type == FrozenStorageTransactionType.Inbound
                && tx.HarvestVoucherId.HasValue).Select(tx => tx.HarvestVoucherId!.Value).Distinct().ToArray();
            var harvestLines = voucherIds.Length == 0 ? Array.Empty<HarvestLine>() :
                await _uow.HarvestLines.FindAsync(line => voucherIds.Contains(line.HarvestVoucherId), ct);
            var vouchersByLine = harvestLines.ToDictionary(line => line.Id, line => line.HarvestVoucherId);
            var vouchers = voucherIds.Length == 0 ? Array.Empty<HarvestVoucher>() :
                await _uow.HarvestVouchers.FindAsync(voucher => voucherIds.Contains(voucher.Id), ct);
            var voucherCodes = vouchers.ToDictionary(voucher => voucher.Id, voucher => voucher.VoucherCode);
            var items = (await _uow.FrozenCrabItems.FindAsync(item => item.FrozenLotId == scopedLotId, ct)).ToList();

            rows = adjustments.Select(row =>
            {
                var dto = MapAdjustment(row);
                if (!transactions.TryGetValue(row.FrozenStorageTransactionId, out var tx) ||
                    tx.Status != FrozenStorageTransactionStatus.Completed || tx.FarmingAreaId != row.FarmingAreaId)
                    return dto;
                var matching = items.Where(item => tx.Type is FrozenStorageTransactionType.Outbound or FrozenStorageTransactionType.ExpiryDisposal
                    ? item.OutboundTransactionId == tx.Id
                    : tx.HarvestVoucherId is Guid voucherId &&
                        (vouchersByLine.TryGetValue(item.HarvestLineId, out var linkedVoucher)
                            ? linkedVoucher == voucherId
                            : voucherCodes.TryGetValue(voucherId, out var code) &&
                                !string.IsNullOrWhiteSpace(code) && string.Equals(item.HarvestVoucherCode, code, StringComparison.OrdinalIgnoreCase)))
                    .ToArray();
                var matchedByTime = false;
                if (matching.Length == 0 && tx.Type == FrozenStorageTransactionType.Inbound
                    && row.QuantityDelta > 0 && tx.PerformedAt is DateTime performedAt)
                {
                    // Phiếu cũ có thể thiếu liên kết nguồn. Chỉ nhận các cua được ghi cấp đông
                    // cùng lần thực thi và bỏ qua trường hợp hai phiếu có thời điểm chồng lấn.
                    var nearbyTransactions = transactions.Values.Count(other =>
                        other.Type == FrozenStorageTransactionType.Inbound &&
                        other.Status == FrozenStorageTransactionStatus.Completed &&
                        other.PerformedAt is DateTime otherAt && Math.Abs((otherAt - performedAt).TotalSeconds) <= 10);
                    if (nearbyTransactions == 1)
                    {
                        matchedByTime = true;
                        matching = items.Where(item => item.StockState is ("Available" or "Dispatched")
                            && Math.Abs((item.FrozenDate - performedAt).TotalSeconds) <= 5
                            && (!vouchersByLine.TryGetValue(item.HarvestLineId, out var itemVoucherId) ||
                                tx.HarvestVoucherId == null || itemVoucherId == tx.HarvestVoucherId)
                            && (tx.HarvestVoucherId is not Guid knownVoucherId ||
                                !voucherCodes.TryGetValue(knownVoucherId, out var knownCode) ||
                                string.IsNullOrWhiteSpace(item.HarvestVoucherCode) ||
                                string.Equals(item.HarvestVoucherCode, knownCode, StringComparison.OrdinalIgnoreCase)))
                            .ToArray();
                    }
                }
                // Chỉ hiển thị danh sách khớp với biến động đã ghi. Tồn tổng hợp cũ có thể thiếu liên kết.
                if (matching.Length == 0 || matching.Length != Math.Abs(row.QuantityDelta) ||
                    decimal.Round(matching.Sum(item => item.WeightGram) / 1000m, 3, MidpointRounding.AwayFromZero)
                        != Math.Abs(row.WeightDeltaKg))
                    return dto;
                return dto with { MatchedByInventoryTime = matchedByTime, Crabs = matching.OrderBy(item => item.CrabCode)
                    .Select(item => new FrozenInventoryCrabDto(item.CrabCode, item.WeightGram, item.HarvestVoucherCode)).ToArray() };
            }).ToList();
        }
        return ApiResponse<IEnumerable<FrozenInventoryAdjustmentDto>>.Ok(rows);
    }

    // Phiếu thuộc yêu cầu nhiều lô phải cập nhật cùng nhau.
    private static void EnsureLegacyTransaction(FrozenStorageTransaction transaction)
    {
        if (transaction.DispatchRequestId.HasValue)
            throw AppException.Conflict("Hãy xác nhận hoặc hủy qua yêu cầu xuất kho.");
    }

    private const string FrozenItemSnapshotPrefix = "[Frozen item snapshot] ";
    private const string LegacyFrozenSnapshotPrefix = "[FC snapshot] ";

    private static bool IsFrozenSnapshotLine(string line) =>
        line.StartsWith(FrozenItemSnapshotPrefix, StringComparison.Ordinal) ||
        line.StartsWith(LegacyFrozenSnapshotPrefix, StringComparison.Ordinal);

    private static bool ContainsFrozenSnapshotMarker(string? notes) =>
        notes?.Contains(FrozenItemSnapshotPrefix.TrimEnd(), StringComparison.OrdinalIgnoreCase) == true ||
        notes?.Contains(LegacyFrozenSnapshotPrefix.TrimEnd(), StringComparison.OrdinalIgnoreCase) == true;

    public async Task<ApiResponse<IEnumerable<FrozenInventoryOpeningBalanceDto>>>
        GetOpeningBalancesAsync(CancellationToken ct = default)
    {
        var reviewer = await _areas.CurrentUserAsync(ct);
        if (reviewer is not null
            && reviewer.Role is not (UserRole.FarmAdministrator or UserRole.FarmManager))
            throw AppException.Forbidden(
                "Chỉ Farm Administrator hoặc Farm Manager được rà soát số dư đầu kỳ.");
        var allowed = await _areas.AreaIdsAsync(ct);
        var candidates = await _uow.FrozenInventoryOpeningBalances.GetAllAsync(ct);
        var balances = new List<FrozenInventoryOpeningBalance>();
        foreach (var item in candidates)
        {
            var lot = await _uow.FrozenLots.GetByIdAsync(item.FrozenLotId, ct);
            if (lot is null) continue;
            var evidence = await ResolveOpeningBalanceAreaEvidenceAsync(
                lot, item.FarmingAreaId, ct);
            if (!evidence.Conflicting
                && evidence.AreaId is Guid evidenceAreaId
                && (allowed is null || allowed.Contains(evidenceAreaId)))
                balances.Add(item);
        }
        balances = balances
            .OrderBy(item => item.VerificationStatus)
            .ThenBy(item => item.OpeningDate)
            .ToList();

        var result = new List<FrozenInventoryOpeningBalanceDto>(balances.Count);
        foreach (var balance in balances)
            result.Add(await MapOpeningBalanceAsync(balance, ct));

        return ApiResponse<IEnumerable<FrozenInventoryOpeningBalanceDto>>.Ok(result);
    }

    public async Task<ApiResponse<FrozenInventoryOpeningBalanceDto>>
        AssignOpeningBalanceAreaAsync(
            Guid id,
            AssignFrozenOpeningBalanceAreaRequest request,
            CancellationToken ct = default)
    {
        var user = await _areas.CurrentUserAsync(ct);
        if (user is not null
            && user.Role is not (UserRole.FarmAdministrator or UserRole.FarmManager))
            throw AppException.Forbidden(
                "Chỉ Farm Administrator hoặc Farm Manager được rà soát khu của số dư.");
        if (request.FarmingAreaId == Guid.Empty)
            throw AppException.BadRequest("FarmingAreaId is required.");
        await _areas.EnsureAsync(request.FarmingAreaId, manage: false, ct);

        var reason = NormalizeOptionalText(request.Reason);
        if (reason is null)
            throw AppException.BadRequest("Cần ghi lý do và bằng chứng gán khu.");
        var balance = await _uow.FrozenInventoryOpeningBalances.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Frozen inventory opening balance");
        if (balance.VerificationStatus == FrozenOpeningBalanceVerificationStatus.Verified)
            throw AppException.Conflict("Số dư đã xác nhận là bất biến.");
        if (balance.FarmingAreaId.HasValue)
            throw AppException.Conflict("Số dư đã được gán khu; không được chuyển khu trực tiếp.");

        var lot = await _uow.FrozenLots.GetByIdAsync(balance.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        var evidence = await ResolveOpeningBalanceAreaEvidenceAsync(
            lot, balanceAreaId: null, ct);
        if (evidence.Conflicting)
            throw AppException.Conflict(
                "Bằng chứng khu của FrozenLot, HarvestVoucher hoặc ledger đang mâu thuẫn.");
        if (evidence.AreaId != request.FarmingAreaId)
            throw AppException.Conflict(
                "Không có bằng chứng lịch sử xác nhận khu được chọn; cần quy trình quản trị dữ liệu ngoại lệ.");

        var lotAreaBefore = lot.FarmingAreaId;
        if (!lot.FarmingAreaId.HasValue)
        {
            lot.FarmingAreaId = request.FarmingAreaId;
            _uow.FrozenLots.Update(lot);
        }
        balance.FarmingAreaId = request.FarmingAreaId;
        balance.VerificationNote =
            $"AreaEvidence={string.Join(",", evidence.Sources)}; ReviewReason={reason}";
        _uow.FrozenInventoryOpeningBalances.Update(balance);
        await ConfigAudit.WriteAsync(
            _uow,
            _currentUser.UserId,
            "AssignFrozenOpeningBalanceArea",
            nameof(FrozenInventoryOpeningBalance),
            balance.Id,
            $"Area={request.FarmingAreaId}; FrozenLotAreaBefore={lotAreaBefore}; "
            + $"Evidence={string.Join(",", evidence.Sources)}; Reason={reason}",
            ct);
        await SaveInventoryChangesAsync(ct);
        return ApiResponse<FrozenInventoryOpeningBalanceDto>.Ok(
            await MapOpeningBalanceAsync(balance, ct),
            "Đã gán khu theo bằng chứng lịch sử; số dư vẫn chờ Farm Manager xác nhận.");
    }

    private async Task<OpeningBalanceAreaEvidence> ResolveOpeningBalanceAreaEvidenceAsync(
        FrozenLot lot,
        Guid? balanceAreaId,
        CancellationToken ct)
    {
        var evidence = new List<(Guid AreaId, string Source)>();
        static void Add(
            List<(Guid AreaId, string Source)> target,
            Guid? areaId,
            string source)
        {
            if (areaId is Guid id && id != Guid.Empty)
                target.Add((id, source));
        }

        Add(evidence, balanceAreaId, "OpeningBalance");
        Add(evidence, lot.FarmingAreaId, "FrozenLot");
        if (lot.HarvestVoucherId is Guid voucherId)
        {
            var voucher = await _uow.HarvestVouchers.GetByIdAsync(voucherId, ct);
            Add(evidence, voucher?.FarmingAreaId, "HarvestVoucher");
            if (_uow.HarvestApprovedLines is { } approvedRepository)
            {
                var approved = await approvedRepository.FindAsync(
                    line => line.HarvestVoucherId == voucherId, ct);
                foreach (var line in approved)
                    Add(evidence, line.FarmingAreaId, "HarvestApprovedLine");
            }
        }

        if (_uow.FrozenStorageTransactions is { } transactionRepository)
        {
            var transactions = await transactionRepository.FindAsync(
                item => item.FrozenLotId == lot.Id, ct);
            foreach (var transaction in transactions)
                Add(evidence, transaction.FarmingAreaId, "FrozenStorageTransaction");
        }
        if (_uow.FrozenInventoryAdjustments is { } adjustmentRepository)
        {
            var adjustments = await adjustmentRepository.FindAsync(
                item => item.FrozenLotId == lot.Id, ct);
            foreach (var adjustment in adjustments)
                Add(evidence, adjustment.FarmingAreaId, "FrozenInventoryAdjustment");
        }

        var areas = evidence.Select(item => item.AreaId).Distinct().ToArray();
        return new OpeningBalanceAreaEvidence(
            areas.Length == 1 ? areas[0] : null,
            areas.Length > 1,
            evidence.Select(item => item.Source).Distinct().ToArray());
    }

    private sealed record OpeningBalanceAreaEvidence(
        Guid? AreaId,
        bool Conflicting,
        IReadOnlyList<string> Sources);

    public async Task<ApiResponse<FrozenInventoryOpeningBalanceDto>>
        VerifyOpeningBalanceAsync(
            Guid id,
            VerifyFrozenOpeningBalanceRequest request,
            CancellationToken ct = default)
    {
        await EnsureOpeningBalanceManagerAsync(ct);
        var balance = await _uow.FrozenInventoryOpeningBalances.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Frozen inventory opening balance");
        if (balance.VerificationStatus == FrozenOpeningBalanceVerificationStatus.Verified)
            throw AppException.Conflict("Số dư đầu kỳ đã được xác nhận và không thể sửa.");
        if (balance.FarmingAreaId is not Guid areaId || areaId == Guid.Empty)
            throw AppException.Conflict(
                "Số dư đầu kỳ chưa xác định khu và cần được quản trị dữ liệu rà soát.");
        await _areas.EnsureAsync(areaId, manage: false, ct);

        var reason = NormalizeOptionalText(request.Reason);
        if (reason is null)
            throw AppException.BadRequest("Cần ghi lý do xác nhận số dư đầu kỳ.");
        var openingWeight = decimal.Round(request.OpeningWeightKg, 3);
        if (request.OpeningQuantity < 0 || openingWeight < 0)
            throw AppException.BadRequest("Số dư đầu kỳ không được âm.");
        if ((request.OpeningQuantity == 0) != (openingWeight == 0))
            throw AppException.BadRequest(
                "Số lượng và trọng lượng đầu kỳ phải cùng bằng 0 hoặc cùng lớn hơn 0.");

        var lot = await _uow.FrozenLots.GetByIdAsync(balance.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        if (lot.FarmingAreaId.HasValue && lot.FarmingAreaId != areaId)
            throw AppException.Conflict("Khu của số dư đầu kỳ không khớp lô đông.");

        var adjustments = await _uow.FrozenInventoryAdjustments.FindAsync(
            item => item.FrozenLotId == balance.FrozenLotId, ct);
        var quantityDelta = adjustments.Sum(item => item.QuantityDelta);
        var weightDelta = decimal.Round(
            adjustments.Sum(item => item.WeightDeltaKg), 3);
        var expectedQuantity = request.OpeningQuantity + quantityDelta;
        var expectedWeight = decimal.Round(openingWeight + weightDelta, 3);
        if (expectedQuantity != lot.Quantity || expectedWeight != lot.WeightKg)
            throw AppException.Conflict(
                "Số dư đề nghị không đối soát được với tồn hiện tại và các biến động đã ghi.");

        var previous = $"{balance.OpeningQuantity}/{balance.OpeningWeightKg:0.###}/"
            + balance.VerificationStatus;
        balance.OpeningQuantity = request.OpeningQuantity;
        balance.OpeningWeightKg = openingWeight;
        balance.VerificationStatus = FrozenOpeningBalanceVerificationStatus.Verified;
        balance.VerifiedByUserId = _currentUser.UserId;
        balance.VerifiedAt = DateTime.UtcNow;
        balance.VerificationNote = reason;
        _uow.FrozenInventoryOpeningBalances.Update(balance);
        await ConfigAudit.WriteAsync(
            _uow,
            _currentUser.UserId,
            "VerifyFrozenOpeningBalance",
            nameof(FrozenInventoryOpeningBalance),
            balance.Id,
            $"Before={previous}; After={balance.OpeningQuantity}/"
            + $"{balance.OpeningWeightKg:0.###}/Verified; Reason={reason}",
            ct);
        await SaveInventoryChangesAsync(ct);

        return ApiResponse<FrozenInventoryOpeningBalanceDto>.Ok(
            await MapOpeningBalanceAsync(balance, ct),
            "Đã xác nhận số dư đầu kỳ; tồn hiện tại không bị thay đổi.");
    }
}
