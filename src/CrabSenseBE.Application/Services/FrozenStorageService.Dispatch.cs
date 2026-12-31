using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.FrozenStorage;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public partial class FrozenStorageService
{
    private const string DispatchAssigned = "frozen_dispatch_assigned";
    private const string DispatchCompleted = "frozen_dispatch_completed";

    public Task<ApiResponse<Guid>> AssignDispatchAsync(AssignFrozenDispatchRequest request, CancellationToken ct)
    {
        if (request.Lines is not { Count: > 0 } || request.Lines.Any(x => x.Quantity <= 0))
            throw AppException.BadRequest("Chọn số lượng xuất lớn hơn 0.");
        var byBin = request.Lines.Any(x => x.BinId.HasValue);
        if (byBin
            ? request.Lines.Any(x => !x.BinId.HasValue || !x.IsSoftshell.HasValue || string.IsNullOrWhiteSpace(x.Grade)) ||
                request.Lines.Select(x => x.BinId).Distinct().Count() != request.Lines.Count
            : !request.IsSoftshell.HasValue || request.Lines.Select(x => x.FrozenLotId).Distinct().Count() != request.Lines.Count)
            throw AppException.BadRequest("Cần chọn đúng loại và size; mỗi ngăn chỉ được chọn một lần.");

        return _uow.ExecuteSerializableAsync(async token =>
        {
            await _areas.EnsureAsync(request.FarmingAreaId, manage: false, token);
            var managerId = _currentUser.UserId;
            await EnsureDispatchStaffAsync(managerId, request.StaffId, request.FarmingAreaId, token);

            var scheduledAt = request.ScheduledAt?.ToUniversalTime() ?? DateTimeOffset.UtcNow.AddDays(1);
            EnsureFutureDispatchSchedule(scheduledAt);
            var requestId = Guid.NewGuid();
            foreach (var line in request.Lines.OrderBy(x => x.FrozenLotId))
            {
                var lot = await LoadDispatchLotAsync(line.FrozenLotId, request.FarmingAreaId, token);
                if (await HasActiveOutboundAsync(lot.Id, token, legacyOnly: true))
                    throw AppException.Conflict("Lô đang được giữ cho phiếu xuất toàn lô.");
                var stock = await LoadDispatchStockAsync(lot.Id, token);
                if (line.BinId is Guid binId)
                {
                    await AddBinDispatchLineAsync(request, line, requestId, managerId, scheduledAt, lot, stock, token);
                    continue;
                }

                var softshell = request.IsSoftshell!.Value;
                var selection = FrozenDispatchPolicy.Select(stock.Where(x => !x.Item.FrozenBinId.HasValue)
                    .Select(x => x.Candidate), softshell, line.Quantity);
                var ids = selection.Items.Select(x => x.Id).ToHashSet();
                var chosen = stock.Where(x => ids.Contains(x.Item.Id)).Select(x => x.Item).ToArray();
                var weight = decimal.Round(chosen.Sum(x => x.WeightGram) / 1000m, 3, MidpointRounding.AwayFromZero);
                if (weight <= 0 || lot.Quantity < chosen.Length || lot.WeightKg < weight)
                    throw AppException.Conflict("Sổ kho không đủ tồn để giữ danh sách cua đã chọn.");

                // Mỗi dòng dùng một phiếu xuất để tái sử dụng lịch sử biến động theo lô.
                var transaction = new FrozenStorageTransaction
                {
                    TransactionCode = NewTransactionCode(FrozenStorageTransactionType.Outbound),
                    Type = FrozenStorageTransactionType.Outbound,
                    Status = FrozenStorageTransactionStatus.Approved,
                    FarmingAreaId = request.FarmingAreaId,
                    FrozenLotId = lot.Id,
                    DispatchRequestId = requestId,
                    DispatchScheduledAt = scheduledAt,
                    AssignedStaffId = request.StaffId,
                    DispatchIsSoftshell = softshell,
                    DispatchWholeTypeGroup = selection.WholeTypeGroup && stock.Length == lot.Quantity &&
                        FrozenDispatchPolicy.CanConfirmByLocation(selection.Items, stock.Select(x => x.Candidate).ToArray()),
                    RequestedQuantity = chosen.Length,
                    ApprovedQuantity = chosen.Length,
                    RequestedWeightKg = weight,
                    ApprovedWeightKg = weight,
                    CreatedByUserId = managerId,
                    ApprovedByUserId = managerId,
                    ApprovedAt = DateTime.UtcNow
                };
                await _uow.FrozenStorageTransactions.AddAsync(transaction, token);
                foreach (var item in chosen)
                {
                    item.OutboundTransactionId = transaction.Id;
                    _uow.FrozenCrabItems.Update(item);
                }
                lot.ConcurrencyVersion++;
                _uow.FrozenLots.Update(lot);
            }

            await AddDispatchNotificationAsync(request.StaffId, request.FarmingAreaId, requestId,
                DispatchAssigned, $"Bạn có yêu cầu xuất kho đông lạnh mới. Hẹn giao lúc {DispatchTimeLabel(scheduledAt)}.", token);
            await SaveInventoryChangesAsync(token);
            return ApiResponse<Guid>.Ok(requestId);
        }, ct);
    }

    public async Task<ApiResponse<IReadOnlyList<FrozenDispatchDto>>> ListDispatchesAsync(
        Guid areaId, CancellationToken ct)
    {
        await _areas.EnsureAsync(areaId, manage: false, ct);
        var staff = (await _areas.CurrentUserAsync(ct))?.Role == UserRole.FarmStaff;
        var actor = _currentUser.UserId;
        var transactions = await _uow.FrozenStorageTransactions.FindAsync(x =>
            x.FarmingAreaId == areaId && x.DispatchRequestId != null &&
            (!staff || x.AssignedStaffId == actor), ct);
        var ids = transactions.Select(x => x.Id).ToArray();
        var items = (await _uow.FrozenCrabItems.FindAsync(x =>
            x.OutboundTransactionId.HasValue && ids.Contains(x.OutboundTransactionId.Value), ct))
            .ToLookup(x => x.OutboundTransactionId);
        var staffIds = transactions.Select(x => x.AssignedStaffId).OfType<Guid>()
            .Concat(transactions.SelectMany(ReadDispatchScheduleHistory).Select(change => change.ChangedByUserId))
            .Distinct().ToArray();
        var staffNames = staffIds.Length == 0
            ? new Dictionary<Guid, string>()
            : (await _uow.Users.FindAsync(user => staffIds.Contains(user.Id), ct))
                .ToDictionary(user => user.Id, user => user.FullName);
        var cancelledLotIds = transactions.Where(x => x.Status == FrozenStorageTransactionStatus.Cancelled || x.DispatchBinId.HasValue)
            .Select(x => x.FrozenLotId).Distinct().ToArray();
        var cancelledLotCodes = cancelledLotIds.Length == 0
            ? new Dictionary<Guid, string>()
            : (await _uow.FrozenLots.FindAsync(lot => cancelledLotIds.Contains(lot.Id), ct))
                .ToDictionary(lot => lot.Id, lot => lot.LotCode);
        IReadOnlyList<FrozenDispatchDto> result = transactions
            .OrderByDescending(x => x.CreatedAt).GroupBy(x => x.DispatchRequestId!.Value)
            .Select(group =>
            {
                var first = group.First();
                return new FrozenDispatchDto(group.Key, areaId, first.AssignedStaffId!.Value,
                    first.DispatchIsSoftshell == true, first.Status.ToString(),
                    group.Select(x => new FrozenDispatchLineDto(x.Id, x.FrozenLotId,
                        items[x.Id].FirstOrDefault()?.LotCode ?? cancelledLotCodes.GetValueOrDefault(x.FrozenLotId) ?? string.Empty,
                        x.ActualQuantity ?? x.RequestedQuantity,
                        x.ActualWeightKg ?? x.RequestedWeightKg, x.DispatchWholeTypeGroup &&
                            items[x.Id].Count() == x.RequestedQuantity &&
                            items[x.Id].All(item => !string.IsNullOrWhiteSpace(item.InboundStorageLocation)), items[x.Id]
                            .Select(item => new FrozenDispatchItemDto(
                                item.CrabCode, item.BarcodeValue, item.InboundStorageLocation, item.WeightGram, item.DispatchConfirmationMethod))
                            .ToArray(), x.TransactionCode, x.DispatchBinId, x.StorageLocation, x.DispatchIsSoftshell, x.DispatchGrade)).ToArray(), first.CreatedAt,
                    staffNames.GetValueOrDefault(first.AssignedStaffId!.Value), first.CancellationReason,
                    first.Status == FrozenStorageTransactionStatus.Completed ? group.Max(x => x.PerformedAt) : null,
                    first.Status == FrozenStorageTransactionStatus.Cancelled ? group.Max(x => x.CancelledAt) : null,
                    first.DispatchScheduledAt, ReadDispatchScheduleHistory(first).Select(change => change with
                    {
                        ChangedByName = staffNames.GetValueOrDefault(change.ChangedByUserId)
                    }).ToArray(), group.Select(x => x.DispatchIsSoftshell).Distinct().Count() > 1);
            }).ToArray();
        return ApiResponse<IReadOnlyList<FrozenDispatchDto>>.Ok(result);
    }

    public Task<ApiResponse> ConfirmDispatchAsync(Guid id, ConfirmFrozenDispatchRequest request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            var lines = (await _uow.FrozenStorageTransactions.FindAsync(
                x => x.DispatchRequestId == id, token)).OrderBy(x => x.FrozenLotId).ToArray();
            var first = lines.FirstOrDefault() ?? throw AppException.NotFound("Yêu cầu xuất kho");
            await _areas.EnsureAsync(first.FarmingAreaId, manage: false, token);
            var actor = _currentUser.UserId;
            if (first.AssignedStaffId != actor)
                throw AppException.Forbidden("Chỉ nhân viên được giao mới có thể xác nhận.");
            if (lines.All(x => x.Status == FrozenStorageTransactionStatus.Completed))
                return ApiResponse.Ok("Yêu cầu đã được ghi nhận xuất kho.");

            if (request.Lines is null || request.Lines.Count != lines.Length ||
                request.Lines.Select(x => x.TransactionId).Distinct().Count() != lines.Length)
                throw AppException.BadRequest("Cần xác nhận từng dòng của yêu cầu xuất.");
            var checks = request.Lines.ToDictionary(x => x.TransactionId);
            var now = DateTime.UtcNow;
            foreach (var line in lines)
            {
                if (line.Status != FrozenStorageTransactionStatus.Approved ||
                    !checks.TryGetValue(line.Id, out var check))
                    throw AppException.Conflict("Yêu cầu hoặc dòng xuất đã thay đổi.");

                var lot = await LoadDispatchLotAsync(line.FrozenLotId, first.FarmingAreaId, token);
                var stock = await LoadDispatchStockAsync(lot.Id, token);
                var reserved = stock.Where(x => x.Item.OutboundTransactionId == line.Id).ToArray();
                if (reserved.Length != line.RequestedQuantity ||
                    reserved.Any(x => x.Candidate.IsSoftshell != line.DispatchIsSoftshell))
                    throw AppException.Conflict("Danh sách cua đã giữ không còn đầy đủ.");

                if (line.DispatchBinId.HasValue && reserved.Any(row => !MatchesBinLine(row.Item, row.Candidate, line)))
                    throw AppException.Conflict("Barcode đã giữ không còn thuộc đúng ngăn, loại hoặc size.");

                var held = reserved.Select(x => x.Candidate).ToArray();
                var current = stock.Select(x => x.Candidate).ToArray();
                if (check.GroupChecked && line.DispatchWholeTypeGroup && (stock.Length != lot.Quantity ||
                    !FrozenDispatchPolicy.CanConfirmByLocation(held, current)))
                    throw AppException.Conflict("Vị trí lưu chưa rõ hoặc nhóm cua đã thay đổi. Hãy quét từng con đã giữ.");

                // Chỉ so với tồn tại các vị trí đã giữ. Cua mới ở vị trí khác
                // không làm mất quyền xác nhận cả nhóm cũ.
                var positions = held.Where(x => x.StorageLocation is not null)
                    .Select(x => FrozenInboundLocations.PositionKey(x.StorageLocation!)).ToHashSet();
                var currentAtPositions = current.Where(x => x.StorageLocation is not null &&
                    positions.Contains(FrozenInboundLocations.PositionKey(x.StorageLocation))).Select(x => x.Id);
                FrozenDispatchPolicy.ValidateConfirmation(held, line.DispatchWholeTypeGroup,
                    check.GroupChecked, check.Barcodes ?? [], currentAtPositions);

                var actualWeight = line.DispatchBinId.HasValue
                    ? decimal.Round(reserved.Sum(x => x.Item.WeightGram) / 1000m, 3, MidpointRounding.AwayFromZero)
                    : line.RequestedWeightKg;
                var quantity = lot.Quantity - line.RequestedQuantity;
                var weight = lot.WeightKg - actualWeight;
                if (quantity < 0 || weight < 0 || (quantity == 0) != (weight == 0))
                    throw AppException.Conflict("Sổ kho không khớp với số cua đã giữ.");

                await _uow.FrozenInventoryAdjustments.AddAsync(new FrozenInventoryAdjustment
                {
                    FrozenLotId = lot.Id, FrozenStorageTransactionId = line.Id, FarmingAreaId = first.FarmingAreaId,
                    QuantityBefore = lot.Quantity, QuantityAfter = quantity, QuantityDelta = -line.RequestedQuantity,
                    WeightBeforeKg = lot.WeightKg, WeightAfterKg = weight, WeightDeltaKg = -actualWeight,
                    PerformedByUserId = actor
                }, token);
                lot.Quantity = quantity;
                lot.WeightKg = weight;
                if (quantity == 0 && !lot.IsOpenForInbound) lot.Status = FrozenLotStatus.Shipped;
                lot.ConcurrencyVersion++;
                _uow.FrozenLots.Update(lot);
                foreach (var row in reserved)
                {
                    if (!line.DispatchBinId.HasValue)
                        row.Item.DispatchConfirmationMethod = check.GroupChecked ? "Group" : "Scan";
                    row.Item.StockState = "Dispatched";
                    row.Item.DispatchedAt = now;
                    _uow.FrozenCrabItems.Update(row.Item);
                }

                line.Status = FrozenStorageTransactionStatus.Completed;
                line.ActualQuantity = line.RequestedQuantity;
                line.ActualWeightKg = actualWeight;
                line.PerformedByUserId = actor;
                line.PerformedAt = now;
                line.ConcurrencyVersion++;
                _uow.FrozenStorageTransactions.Update(line);
            }

            // Nếu một dòng lỗi, giao dịch hủy toàn bộ biến động và thông báo.
            await AddDispatchNotificationAsync(first.CreatedByUserId, first.FarmingAreaId, id,
                DispatchCompleted, "Đã giao hàng và cập nhật tồn kho.", token);
            await SaveInventoryChangesAsync(token);
            return ApiResponse.Ok("Đã xác nhận xuất kho.");
        }, ct);

    private static bool MatchesBinLine(FrozenCrabItem item, FrozenDispatchPolicy.Candidate candidate,
        FrozenStorageTransaction line) => item.FrozenBinId == line.DispatchBinId &&
        item.FrozenLotId == line.FrozenLotId && item.Grade == line.DispatchGrade &&
        candidate.IsSoftshell == line.DispatchIsSoftshell && item.StockState == "Available";

    private async Task AddBinDispatchLineAsync(AssignFrozenDispatchRequest request, AssignFrozenDispatchLine line,
        Guid id, Guid actor, DateTimeOffset at, FrozenLot lot,
        (FrozenCrabItem Item, FrozenDispatchPolicy.Candidate Candidate)[] stock, CancellationToken ct)
    {
        var bin = await _uow.FrozenBins.GetByIdAsync(line.BinId!.Value, ct)
            ?? throw AppException.NotFound("Ngăn đông");
        var cabinet = await _uow.FrozenCabinets.GetByIdAsync(bin.CabinetId, ct);
        if (cabinet?.FarmingAreaId != request.FarmingAreaId)
            throw AppException.Forbidden("Ngăn không thuộc khu này.");
        var grade = line.Grade!.Trim().ToUpperInvariant();
        // Xác thực size theo cua đang tồn trong ngăn, không dùng cấu hình size cũ.
        var reservations = await _uow.FrozenStorageTransactions.FindAsync(x =>
            x.DispatchBinId == bin.Id && x.FrozenLotId == lot.Id && x.DispatchIsSoftshell == line.IsSoftshell &&
            x.DispatchGrade == grade && x.Status == FrozenStorageTransactionStatus.Approved, ct);
        var available = stock.Count(x => x.Item.FrozenBinId == bin.Id && x.Item.Grade == grade &&
            x.Candidate.IsSoftshell == line.IsSoftshell);
        if (line.Quantity > available - reservations.Sum(x => x.RequestedQuantity))
            throw AppException.Conflict("Ngăn không còn đủ cua khả dụng đúng loại và size.");

        // Giữ số lượng khi giao. Chỉ gắn cua cụ thể sau khi quét barcode.
        await _uow.FrozenStorageTransactions.AddAsync(new FrozenStorageTransaction
        {
            TransactionCode = NewTransactionCode(FrozenStorageTransactionType.Outbound),
            Type = FrozenStorageTransactionType.Outbound, Status = FrozenStorageTransactionStatus.Approved,
            FarmingAreaId = request.FarmingAreaId, FrozenLotId = lot.Id,
            DispatchRequestId = id, DispatchScheduledAt = at, AssignedStaffId = request.StaffId,
            DispatchBinId = bin.Id, DispatchGrade = grade, DispatchIsSoftshell = line.IsSoftshell,
            StorageLocation = BinLabel(cabinet.Name, bin.Name),
            RequestedQuantity = line.Quantity, ApprovedQuantity = line.Quantity,
            CreatedByUserId = actor, ApprovedByUserId = actor, ApprovedAt = DateTime.UtcNow
        }, ct);
        lot.ConcurrencyVersion++;
        _uow.FrozenLots.Update(lot);
    }

    public Task<ApiResponse> ScanDispatchAsync(Guid id, ScanFrozenDispatchRequest request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            var line = await _uow.FrozenStorageTransactions.GetByIdAsync(request.TransactionId, token)
                ?? throw AppException.NotFound("Dòng yêu cầu xuất");
            if (line.DispatchRequestId != id || !line.DispatchBinId.HasValue)
                throw AppException.NotFound("Dòng xuất theo ngăn");
            await _areas.EnsureAsync(line.FarmingAreaId, manage: false, token);
            if (line.AssignedStaffId != _currentUser.UserId)
                throw AppException.Forbidden("Chỉ người xử lý được giao mới có thể quét.");
            if (line.Status != FrozenStorageTransactionStatus.Approved)
                throw AppException.Conflict("Yêu cầu không còn chờ giao.");

            await LoadDispatchLotAsync(line.FrozenLotId, line.FarmingAreaId, token);
            var barcode = request.Barcode?.Trim();
            if (string.IsNullOrEmpty(barcode)) throw AppException.BadRequest("Cần barcode cua.");
            var stock = await LoadDispatchStockAsync(line.FrozenLotId, token);
            var row = stock.FirstOrDefault(x => x.Item.BarcodeValue == barcode);
            if (row.Item is null || !MatchesBinLine(row.Item, row.Candidate, line))
                throw AppException.BadRequest("Barcode không khớp lô, ngăn, loại hoặc size đang xuất.");
            if (request.Remove)
            {
                if (row.Item.OutboundTransactionId != line.Id) return ApiResponse.Ok();
                row.Item.OutboundTransactionId = null;
                row.Item.DispatchConfirmationMethod = null;
            }
            else
            {
                var method = FrozenDispatchPolicy.CheckMethod(request.ConfirmationMethod, request.CrabCode, row.Item.CrabCode);
                if (row.Item.OutboundTransactionId == line.Id) return ApiResponse.Ok();
                if (row.Item.OutboundTransactionId.HasValue)
                    throw AppException.Conflict("Cua đã được quét cho yêu cầu khác.");
                if (stock.Count(x => x.Item.OutboundTransactionId == line.Id) >= line.RequestedQuantity)
                    throw AppException.Conflict("Dòng này đã quét đủ số lượng.");
                row.Item.OutboundTransactionId = line.Id;
                row.Item.DispatchConfirmationMethod = method;
            }
            line.ConcurrencyVersion++;
            _uow.FrozenStorageTransactions.Update(line);
            _uow.FrozenCrabItems.Update(row.Item);
            await SaveInventoryChangesAsync(token);
            return ApiResponse.Ok();
        }, ct);

    public Task<ApiResponse> CancelDispatchAsync(Guid id, CancelFrozenDispatchRequest request, CancellationToken ct)
    {
        var reason = NormalizeOptionalText(request.Reason);
        if (reason is null || reason.Length > 500)
            throw AppException.BadRequest("Cần nhập lý do hủy từ 1 đến 500 ký tự.");
        if (!request.ConfirmedNotDispatched)
            throw AppException.BadRequest("Cần xác nhận hàng chưa rời kho.");

        return _uow.ExecuteSerializableAsync(async token =>
        {
            var lines = await LoadDispatchForChangeAsync(id, request.ExpectedStaffId, token);
            var first = lines[0];
            var lineIds = lines.Select(line => line.Id).ToArray();
            var held = await _uow.FrozenCrabItems.FindAsync(item =>
                item.OutboundTransactionId.HasValue && lineIds.Contains(item.OutboundTransactionId.Value), token);
            if (held.Any(item => item.StockState != "Available" || item.DispatchedAt is not null) ||
                await _uow.FrozenInventoryAdjustments.AnyAsync(adjustment =>
                    lineIds.Contains(adjustment.FrozenStorageTransactionId), token))
                throw AppException.Conflict("Yêu cầu đã có biến động xuất kho. Hãy kiểm tra lại.");

            var now = DateTime.UtcNow;
            foreach (var line in lines)
            {
                var lot = await _uow.FrozenLots.GetByIdAsync(line.FrozenLotId, token)
                    ?? throw AppException.NotFound("Lô cấp đông");
                if (lot.FarmingAreaId != first.FarmingAreaId)
                    throw AppException.Conflict("Lô cấp đông không thuộc khu của yêu cầu.");

                // Chỉ giải phóng giữ chỗ. Không đổi số tồn, trạng thái lô hay ngày hết hạn.
                lot.ConcurrencyVersion++;
                _uow.FrozenLots.Update(lot);
                line.Status = FrozenStorageTransactionStatus.Cancelled;
                line.CancelledByUserId = _currentUser.UserId;
                line.CancelledAt = now;
                line.CancellationReason = reason;
                line.ConcurrencyVersion++;
                _uow.FrozenStorageTransactions.Update(line);
            }
            foreach (var item in held)
            {
                item.OutboundTransactionId = null;
                item.DispatchConfirmationMethod = null;
                _uow.FrozenCrabItems.Update(item);
            }
            await AddDispatchNotificationAsync(request.ExpectedStaffId, first.FarmingAreaId, id,
                "frozen_dispatch_cancelled", "Yêu cầu xuất kho đã bị hủy. " + reason, token);
            await SaveInventoryChangesAsync(token);
            return ApiResponse.Ok("Đã hủy yêu cầu và giải phóng cua đã giữ.");
        }, ct);
    }

    public Task<ApiResponse> ReassignDispatchAsync(Guid id, ReassignFrozenDispatchRequest request, CancellationToken ct)
    {
        if (request.StaffId == Guid.Empty || request.StaffId == request.ExpectedStaffId)
            throw AppException.BadRequest("Cần chọn một nhân viên khác.");

        return _uow.ExecuteSerializableAsync(async token =>
        {
            var lines = await LoadDispatchForChangeAsync(id, request.ExpectedStaffId, token);
            var area = lines[0].FarmingAreaId;
            await EnsureDispatchStaffAsync(_currentUser.UserId, request.StaffId, area, token);

            // Giữ nguyên từng phiếu xuất và danh sách cua đã giữ cho yêu cầu.
            foreach (var line in lines)
            {
                line.AssignedStaffId = request.StaffId;
                line.ConcurrencyVersion++;
                _uow.FrozenStorageTransactions.Update(line);
            }
            await AddDispatchNotificationAsync(request.ExpectedStaffId, area, id,
                "frozen_dispatch_reassigned", "Yêu cầu xuất kho đã được giao cho nhân viên khác.", token);
            await AddDispatchNotificationAsync(request.StaffId, area, id,
                DispatchAssigned, "Bạn được giao lại yêu cầu xuất kho. Hãy kiểm tra hàng trước khi xác nhận giao.", token);
            await SaveInventoryChangesAsync(token);
            return ApiResponse.Ok("Đã giao yêu cầu cho nhân viên mới.");
        }, ct);
    }

    public Task<ApiResponse> RescheduleDispatchAsync(Guid id, RescheduleFrozenDispatchRequest request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            var lines = await LoadDispatchForChangeAsync(id, request.ExpectedStaffId, token);
            var first = lines[0];
            var scheduledAt = request.ScheduledAt.ToUniversalTime();
            if (lines.Any(line => line.DispatchScheduledAt != request.ExpectedScheduledAt))
                throw AppException.Conflict("Giờ hẹn đã thay đổi. Hãy tải lại.");
            EnsureFutureDispatchSchedule(scheduledAt);
            if (scheduledAt == first.DispatchScheduledAt) return ApiResponse.Ok("Giờ hẹn chưa thay đổi.");

            // Cùng một giờ hẹn cho mọi dòng lô. Không thay đổi danh sách cua đã giữ.
            var actor = _currentUser.UserId;
            var history = ReadDispatchScheduleHistory(first).Append(new FrozenDispatchScheduleChange(
                first.DispatchScheduledAt, scheduledAt, actor, DateTimeOffset.UtcNow));
            var audit = JsonSerializer.Serialize(history);
            foreach (var line in lines)
            {
                line.DispatchScheduledAt = scheduledAt;
                line.DispatchScheduleHistory = audit;
                line.ConcurrencyVersion++;
                _uow.FrozenStorageTransactions.Update(line);
            }

            if (request.ExpectedStaffId != actor)
                await AddDispatchNotificationAsync(request.ExpectedStaffId, first.FarmingAreaId, id,
                    "frozen_dispatch_rescheduled", $"Giờ hẹn giao mới: {DispatchTimeLabel(scheduledAt)}.", token);
            await SaveInventoryChangesAsync(token);
            return ApiResponse.Ok("Đã đổi giờ hẹn giao.");
        }, ct);

    internal static FrozenDispatchScheduleChange[] ReadDispatchScheduleHistory(FrozenStorageTransaction line) =>
        line.DispatchScheduleHistory is { } history
            ? JsonSerializer.Deserialize<FrozenDispatchScheduleChange[]>(history) ?? []
            : [];

    internal static string DispatchTimeLabel(DateTimeOffset at) =>
        at.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm") + " (giờ Việt Nam)";

    private static void EnsureFutureDispatchSchedule(DateTimeOffset scheduledAt)
    {
        if (scheduledAt <= DateTimeOffset.UtcNow)
            throw AppException.BadRequest("Giờ hẹn giao phải ở tương lai.");
    }

    private async Task<FrozenStorageTransaction[]> LoadDispatchForChangeAsync(
        Guid id, Guid expectedStaffId, CancellationToken ct)
    {
        var lines = (await _uow.FrozenStorageTransactions.FindAsync(x => x.DispatchRequestId == id, ct))
            .OrderBy(x => x.FrozenLotId).ToArray();
        var first = lines.FirstOrDefault() ?? throw AppException.NotFound("Yêu cầu xuất kho");
        await _areas.EnsureAsync(first.FarmingAreaId, manage: false, ct);
        if (expectedStaffId == Guid.Empty || lines.Any(line => line.FarmingAreaId != first.FarmingAreaId ||
            line.Status != FrozenStorageTransactionStatus.Approved || line.PerformedAt.HasValue ||
            line.AssignedStaffId != expectedStaffId))
            throw AppException.Conflict("Yêu cầu đã thay đổi hoặc không còn chờ giao. Hãy tải lại.");
        return lines;
    }

    private async Task EnsureDispatchStaffAsync(Guid managerId, Guid staffId, Guid areaId, CancellationToken ct)
    {
        if (staffId == managerId && (await _areas.CurrentUserAsync(ct)) is { IsActive: true, Role: UserRole.FarmManager })
            return;
        var staff = await _uow.Users.GetByIdAsync(staffId, ct);
        if (staff is not { IsActive: true, Role: UserRole.FarmStaff } ||
            !await _uow.FarmStaffAssignments.AnyAsync(x => x.ManagerUserId == managerId &&
                x.StaffUserId == staffId && x.FarmingAreaId == areaId, ct))
            throw AppException.BadRequest("Nhân viên không thuộc phạm vi giao việc của bạn.");
    }

    private async Task<FrozenLot> LoadDispatchLotAsync(Guid lotId, Guid areaId, CancellationToken ct)
    {
        var lot = await _uow.FrozenLots.GetByIdAsync(lotId, ct)
            ?? throw AppException.NotFound("Lô cấp đông");
        if (lot.FarmingAreaId != areaId) throw AppException.Forbidden("Lô không thuộc trại.");
        EnsureNotExpired(lot);
        if (lot.Status != FrozenLotStatus.Available)
            throw AppException.Conflict("Lô cấp đông không sẵn sàng xuất.");
        return lot;
    }

    private async Task<(FrozenCrabItem Item, FrozenDispatchPolicy.Candidate Candidate)[]> LoadDispatchStockAsync(
        Guid lotId, CancellationToken ct)
    {
        var stock = await _uow.FrozenCrabItems.FindAsync(x =>
            x.FrozenLotId == lotId && x.StockState == "Available", ct);
        var ids = stock.Select(x => x.HarvestLineId).Distinct().ToArray();
        var harvest = (await _uow.HarvestLines.FindAsync(x => ids.Contains(x.Id), ct))
            .ToDictionary(x => x.Id);
        return stock.Select(x => (x, new FrozenDispatchPolicy.Candidate(x.Id, x.BarcodeValue,
            x.HarvestDate, harvest.GetValueOrDefault(x.HarvestLineId)?.IsSoftshell,
            x.OutboundTransactionId.HasValue, x.InboundStorageLocation))).ToArray();
    }

    private async Task AddDispatchNotificationAsync(Guid recipient, Guid area, Guid id, string type,
        string body, CancellationToken ct)
    {
        await _uow.Notifications.AddAsync(new Notification
        {
            UserId = recipient, TargetAreaId = area, TargetId = id, TargetType = type,
            TypeCode = type, Title = "Xuất kho đông lạnh", Body = body, Channel = "in_app"
        }, ct);
    }
}
