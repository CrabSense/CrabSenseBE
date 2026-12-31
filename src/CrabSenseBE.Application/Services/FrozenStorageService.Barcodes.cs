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
    public async Task<ApiResponse<IEnumerable<FrozenCrabItemDto>>> RegisterCrabItemsAsync(
    Guid lotId,
    RegisterFrozenCrabItemsRequest request,
    CancellationToken ct = default)
    {
        if (lotId == Guid.Empty)
            throw AppException.BadRequest("Frozen lot id is required.");

        if (request.Items is null || request.Items.Count == 0)
            throw AppException.BadRequest("At least one frozen crab item is required.");

        var lot = await _uow.FrozenLots.GetByIdAsync(lotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        await EnsureLotAreaAsync(lot, ct);

        var manager = await _areas.CurrentUserAsync(ct);
        if (manager?.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ quản lý đối soát lô cũ.");
        if (lot.IsOpenForInbound)
            throw AppException.Conflict(
                "Barcode của lot đang mở được tạo tự động khi hoàn tất Assignment.");

        if (lot.HarvestVoucherId is not Guid voucherId || voucherId == Guid.Empty)
            throw AppException.BadRequest(
                "The frozen lot must be linked to a harvest voucher before registering crab items.");

        var voucher = await _uow.HarvestVouchers.GetByIdAsync(voucherId, ct)
            ?? throw AppException.NotFound("Harvest voucher");
        if (voucher.Status != HarvestStatus.Completed)
            throw AppException.Conflict(
                "Chỉ được đăng ký sản phẩm đông từ phiếu thu hoạch đã được xác nhận hoàn tất.");
        if (voucher.FarmingAreaId is null || voucher.FarmingAreaId != lot.FarmingAreaId)
            throw AppException.Conflict("Phiếu thu hoạch và lô đông phải thuộc cùng khu.");

        // Request đăng ký toàn bộ sản phẩm cua của lô trong một lần.
        if (request.Items.Count != lot.Quantity)
            throw AppException.BadRequest(
                $"The number of crab items ({request.Items.Count}) must match the lot quantity ({lot.Quantity}).");

        var inputs = request.Items.ToList();

        if (inputs.Any(x => x.HarvestLineId == Guid.Empty))
            throw AppException.BadRequest("Every item must have a valid HarvestLineId.");

        var harvestLineIds = inputs
            .Select(x => x.HarvestLineId)
            .ToList();

        // Mỗi dòng thu hoạch chỉ được xuất hiện một lần trong request.
        if (harvestLineIds.Distinct().Count() != harvestLineIds.Count)
            throw AppException.BadRequest(
                "A HarvestLineId cannot be used more than once in the same request.");

        // Kiểm tra cân nặng riêng của từng con cua.
        if (decimal.Round(inputs.Sum(x => x.WeightGram) / 1000m, 3, MidpointRounding.AwayFromZero) != lot.WeightKg)
            throw AppException.BadRequest("Tổng trọng lượng barcode phải khớp trọng lượng tồn của lô.");
        if (inputs.Any(x => x.WeightGram <= 0 || decimal.Round(x.WeightGram, 2) != x.WeightGram))
            throw AppException.BadRequest("Every crab weight must be greater than zero.");

        // Chuẩn hóa size và chỉ chấp nhận S, M hoặc L.
        var normalizedGrades = inputs
            .Select(x => string.IsNullOrWhiteSpace(x.Grade)
                ? string.Empty
                : x.Grade.Trim().ToUpperInvariant())
            .ToList();

        if (normalizedGrades.Any(grade => !AllowedGrades.Contains(grade)))
            throw AppException.BadRequest("Crab size must be S, M, or L.");

        // Không cho đăng ký sản phẩm cua lần thứ hai cho cùng một lô.
        var existingItemsForLot = await _uow.FrozenCrabItems.FindAsync(
            x => x.FrozenLotId == lotId,
            ct);

        if (existingItemsForLot.Any())
            throw AppException.Conflict(
                "Crab items have already been registered for this frozen lot.");

        var requestedIds = harvestLineIds.ToHashSet();

        // Chỉ chấp nhận các dòng thu hoạch thuộc phiếu đã liên kết với lô này.
        var harvestLines = (await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == voucherId
                    && requestedIds.Contains(line.Id),
            ct)).ToList();

        if (harvestLines.Count != inputs.Count)
            throw AppException.BadRequest(
                "Every HarvestLineId must belong to the harvest voucher linked to this frozen lot.");

        var linesById = harvestLines.ToDictionary(line => line.Id);

        // Đảm bảo mỗi dòng thu hoạch hợp lệ và thực sự tham chiếu đến một con cua.
        foreach (var input in inputs)
        {
            var line = linesById[input.HarvestLineId];

            if (!line.CrabId.HasValue || line.CrabId.Value == Guid.Empty)
                throw AppException.BadRequest(
                    $"Harvest line '{line.Id}' is not linked to a crab.");

            if (!string.Equals(line.Result, "passed", StringComparison.OrdinalIgnoreCase))
                throw AppException.BadRequest(
                    $"Harvest line '{line.Id}' is not a passed harvest item.");
        }

        // Không cho cùng một con cua được đăng ký nhiều lần qua các dòng khác nhau.
        var crabIds = inputs
            .Select(input => linesById[input.HarvestLineId].CrabId!.Value)
            .ToList();

        if (crabIds.Distinct().Count() != crabIds.Count)
            throw AppException.BadRequest(
                "A crab cannot be registered more than once in the same frozen lot.");

        // Không cho một dòng thu hoạch đã đăng ký ở lô khác được dùng lại.
        var registeredLines = await _uow.FrozenCrabItems.FindAsync(
            item => requestedIds.Contains(item.HarvestLineId),
            ct);

        if (registeredLines.Any())
            throw AppException.Conflict(
                "One or more harvest lines have already been registered as frozen crab items.");

        var createdItems = new List<FrozenCrabItem>(inputs.Count);

        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            var line = linesById[input.HarvestLineId];
            var crabId = line.CrabId!.Value;

            // Mã barcode được lưu cố định để các lần tra cứu sau dùng cùng một mã.
            var item = new FrozenCrabItem
            {
                FrozenLotId = lot.Id,
                HarvestLineId = line.Id,
                CrabId = crabId,
                BarcodeValue = $"FC-{Guid.NewGuid():N}".ToUpperInvariant(),

                // Lưu snapshot mã lô, mã cua và mã phiếu tại thời điểm đóng gói.
                LotCode = lot.LotCode,
                CrabCode = string.IsNullOrWhiteSpace(line.CrabCode)
                    ? crabId.ToString()
                    : line.CrabCode.Trim(),
                HarvestVoucherCode = voucher.VoucherCode,

                // Lưu snapshot các mốc thời gian để tra cứu sản phẩm.
                HarvestDate = voucher.HarvestDate,
                FrozenDate = lot.FrozenDate,
                ExpiryDate = lot.ExpiryDate,

                // Đây là cân nặng và size của từng con, không phải tổng của cả lô.
                WeightGram = input.WeightGram,
                Grade = normalizedGrades[i],
                StockState = "Available"
            };

            createdItems.Add(item);
        }

        // Chỉ thêm dữ liệu sau khi đã kiểm tra hợp lệ toàn bộ request.
        foreach (var item in createdItems)
            await _uow.FrozenCrabItems.AddAsync(item, ct);

        // Serialize registration with concurrent inventory transactions.
        lot.ConcurrencyVersion++;
        _uow.FrozenLots.Update(lot);
        await SaveInventoryChangesAsync(ct);

        return ApiResponse<IEnumerable<FrozenCrabItemDto>>.Ok(
            createdItems.Select(MapToFrozenCrabItemDto).ToList(),
            "Frozen crab items and barcodes registered.");
    }

    public async Task<ApiResponse<IEnumerable<FrozenCrabItemDto>>> ListCrabItemsAsync(
        Guid lotId, CancellationToken ct = default)
    {
        var lot = await _uow.FrozenLots.GetByIdAsync(lotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        await EnsureLotAreaAsync(lot, ct);
        var items = await _uow.FrozenCrabItems.FindAsync(x => x.FrozenLotId == lotId, ct);
        var lineIds = items.Select(x => x.HarvestLineId).Distinct().ToArray();
        if (lineIds.Length == 0)
            return ApiResponse<IEnumerable<FrozenCrabItemDto>>.Ok([]);
        var harvest = (await _uow.HarvestLines.FindAsync(x => lineIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id);
        return ApiResponse<IEnumerable<FrozenCrabItemDto>>.Ok(items.Select(item =>
            MapToFrozenCrabItemDto(item) with
            {
                IsSoftshell = harvest.GetValueOrDefault(item.HarvestLineId)?.IsSoftshell
            }).ToList());
    }

    public async Task<ApiResponse<IEnumerable<FrozenCrabItemDto>>> ReconcileCrabItemsAsync(
        Guid lotId, ReconcileFrozenItemsRequest request, CancellationToken ct = default)
    {
        var actor = await _areas.CurrentUserAsync(ct);
        if (actor?.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ Farm Manager được đối soát barcode.");
        var lot = await _uow.FrozenLots.GetByIdAsync(lotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        await EnsureLotAreaAsync(lot, ct);
        var reason = NormalizeOptionalText(request.Reason);
        if (reason is null || reason.Length > 1000 || request.AvailableItemIds is null)
            throw AppException.BadRequest("Cần danh sách barcode còn thực tế và lý do đối soát (tối đa 1000 ký tự).");
        var items = (await _uow.FrozenCrabItems.FindAsync(x => x.FrozenLotId == lotId, ct)).ToList();
        if (items.Count == 0 || items.Any(x => x.StockState != "Unverified"))
            throw AppException.Conflict("Chỉ đối soát lô barcode legacy chưa xác minh; không ghi đè lịch sử đã xác nhận.");
        var ids = request.AvailableItemIds.ToHashSet();
        var available = items.Where(x => ids.Contains(x.Id)).ToList();
        if (ids.Count != request.AvailableItemIds.Count || available.Count != ids.Count
            || available.Count != lot.Quantity || decimal.Round(available.Sum(x => x.WeightGram) / 1000m, 3, MidpointRounding.AwayFromZero) != lot.WeightKg)
            throw AppException.Conflict("Barcode còn kho phải khớp số lượng/trọng lượng tồn, không trùng hoặc sai lô.");
        foreach (var item in items)
        {
            item.StockState = ids.Contains(item.Id) ? "Available" : "Dispatched";
            // Historical dispatch timestamp and transaction are unknown; never fabricate.
            _uow.FrozenCrabItems.Update(item);
        }
        lot.ConcurrencyVersion++;
        _uow.FrozenLots.Update(lot);
        await ConfigAudit.WriteAsync(_uow, actor.Id, "ReconcileFrozenItems", "FrozenLot", lot.Id,
            System.Text.Json.JsonSerializer.Serialize(new { reason, availableItemIds = ids }), ct);
        await SaveInventoryChangesAsync(ct);
        return ApiResponse<IEnumerable<FrozenCrabItemDto>>.Ok(items.Select(MapToFrozenCrabItemDto).ToList());
    }

    public async Task<ApiResponse<FrozenCrabItemDto>> GetCrabItemByBarcodeAsync(
        string barcodeValue,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(barcodeValue))
            throw AppException.BadRequest("Barcode value is required.");

        // Chuẩn hóa mã trước khi tìm kiếm.
        var normalizedBarcode = barcodeValue.Trim().ToUpperInvariant();

        var item = await _uow.FrozenCrabItems.FirstOrDefaultAsync(
            x => x.BarcodeValue == normalizedBarcode,
            ct)
            ?? throw AppException.NotFound("Frozen crab item");
        var itemLot = await _uow.FrozenLots.GetByIdAsync(item.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        await EnsureLotAreaAsync(itemLot, ct);

        return ApiResponse<FrozenCrabItemDto>.Ok(
            MapToFrozenCrabItemDto(item));
    }

    public async Task<byte[]> GetCrabItemBarcodePngAsync(
    string barcodeValue,
    CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(barcodeValue))
            throw AppException.BadRequest("Barcode value is required.");

        // Chuẩn hóa giá trị trước khi tìm barcode đã lưu.
        var normalizedBarcode = barcodeValue.Trim().ToUpperInvariant();

        var item = await _uow.FrozenCrabItems.FirstOrDefaultAsync(
            x => x.BarcodeValue == normalizedBarcode,
            ct)
            ?? throw AppException.NotFound("Frozen crab item");
        var itemLot = await _uow.FrozenLots.GetByIdAsync(item.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");
        await EnsureLotAreaAsync(itemLot, ct);

        // Tạo ảnh Code 128; giá trị encode chính là mã đã lưu cho cua này.
        var writer = new BarcodeWriter
        {
            Format = BarcodeFormat.CODE_128,
            Options = new EncodingOptions
            {
                Width = 600,
                Height = 160,
                Margin = 20
            }
        };

        using var bitmap = writer.Write(item.BarcodeValue);
        // Giữ nguyên dữ liệu Code 128, thêm mã cua bên dưới để đối chiếu trên tem.
        using var label = new SKBitmap(bitmap.Width, bitmap.Height + 44);
        using var canvas = new SKCanvas(label);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(bitmap, 0, 0);
        using var font = new SKFont(SKTypeface.Default, 26);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        var width = font.MeasureText(item.CrabCode);
        if (width > bitmap.Width - 32) font.Size *= (bitmap.Width - 32) / width;
        canvas.DrawText(item.CrabCode, bitmap.Width / 2f, bitmap.Height + 30, SKTextAlign.Center, font, paint);
        using var image = SKImage.FromBitmap(label);
        using var png = image.Encode(SKEncodedImageFormat.Png, quality: 100);

        return png.ToArray();
    }

    public Task<ApiResponse<FrozenStorageTransactionDto>> ConfirmHarvestVoucherInboundAsync(
        ConfirmHarvestVoucherInboundRequest request, CancellationToken ct = default) =>
        // Dùng chung giao dịch của HarvestMutation để giữ khóa đến khi kiểm tra quyền lần cuối.
        // Khi gọi riêng từ dịch vụ, vẫn phải bảo vệ sức chứa bằng giao dịch Serializable.
        _uow.HasSerializableTransaction
            ? ConfirmVoucherPlacementAsync(request, ct)
            : _uow.ExecuteSerializableAsync(token => ConfirmVoucherPlacementAsync(request, token), ct);

    private async Task<ApiResponse<FrozenStorageTransactionDto>> ConfirmVoucherPlacementAsync(
        ConfirmHarvestVoucherInboundRequest request, CancellationToken ct)
    {
        var voucher = await _uow.HarvestVouchers.GetByIdAsync(
            request.HarvestVoucherId, ct)
            ?? throw AppException.NotFound("Harvest voucher");

        if (voucher.Status != HarvestStatus.Completed)
            throw AppException.Conflict("Chỉ xác nhận voucher thu hoạch đã hoàn tất.");

        var lot = await _uow.FrozenLots.GetByIdAsync(
            request.FrozenLotId, ct)
            ?? throw AppException.NotFound("Frozen lot");

        await EnsureLotAreaAsync(lot, ct);

        if (lot.FarmingAreaId != voucher.FarmingAreaId)
            throw AppException.Conflict(
                "Voucher và Frozen Lot phải thuộc cùng một khu.");


        var matchingTransactions = (await _uow.FrozenStorageTransactions.FindAsync(
            transaction =>
                transaction.HarvestVoucherId == voucher.Id
                && transaction.Type == FrozenStorageTransactionType.Inbound,
            ct)).ToList();

        // Không cho tạo phiếu thứ hai khi voucher đã có phiếu đang xử lý hoặc đã hoàn tất.
        var existing = matchingTransactions.FirstOrDefault(transaction =>
            transaction.Status == FrozenStorageTransactionStatus.PendingApproval
            || transaction.Status == FrozenStorageTransactionStatus.Approved
            || transaction.Status == FrozenStorageTransactionStatus.Completed);

        if (existing is not null)
        {
            if (existing.Status != FrozenStorageTransactionStatus.Completed)
            {
                var existingLot = await _uow.FrozenLots.GetByIdAsync(existing.FrozenLotId, ct)
                    ?? throw AppException.NotFound("Frozen lot");
                await EnsureLotAreaAsync(existingLot, ct);
                EnsureNotExpired(existingLot);
            }

            return ApiResponse<FrozenStorageTransactionDto>.Ok(
                MapTransaction(existing),
                "Voucher này đã có phiếu nhập kho.");
        }

        FrozenMonthPolicy.EnsureNewInbound(lot, DateTimeOffset.UtcNow);
        await EnsureInboundAllowedAsync(lot, ct);

        var lines = (await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == request.HarvestVoucherId,
            ct)).ToList();

        if (lines.Count == 0)
            throw AppException.Conflict(
                "Voucher không có Harvest Line để nhập kho.");

        var lineIds = lines.Select(line => line.Id).ToHashSet();

        var pendingItems = (await _uow.FrozenCrabItems.FindAsync(
            item =>
                item.FrozenLotId == request.FrozenLotId
                && item.StockState == "PendingInbound"
                && lineIds.Contains(item.HarvestLineId),
            ct)).ToList();

        if (pendingItems.Count == 0)
            throw AppException.Conflict("Không có cua chờ nhập kho của phiếu thu hoạch này.");

        if (pendingItems.Count != lines.Count)
            throw AppException.Conflict("Số barcode cua chờ nhập kho không khớp số Harvest Line.");

        var cabinets = (await _uow.FrozenCabinets.FindAsync(
            c => c.FarmingAreaId == voucher.FarmingAreaId, ct)).ToArray();
        if (cabinets.Length == 0)
            throw AppException.Conflict("Khu chưa cấu hình tủ/ngăn đông. Liên hệ Farm Admin để bổ sung ngăn trước khi nhập kho.");
        if (request.PreparePlacement)
        {
            await ReservePlacementAsync(pendingItems, lines, cabinets, ct);
            await SaveInventoryChangesAsync(ct);
            return ApiResponse<FrozenStorageTransactionDto>.Ok(MapTransaction(new FrozenStorageTransaction
            {
                FrozenLotId = lot.Id, HarvestVoucherId = voucher.Id, FarmingAreaId = lot.FarmingAreaId!.Value,
                Type = FrozenStorageTransactionType.Inbound, RequestedQuantity = pendingItems.Count
            }) with { Placement = PlacementItems(pendingItems) });
        }
        if (pendingItems.Any(item => !item.FrozenBinId.HasValue))
            throw AppException.Conflict("Cần giữ chỗ và xác nhận cất cua theo phương án phân ngăn trước khi gửi phiếu.");
        var quantity = pendingItems.Count;
        var weightKg = decimal.Round(
            pendingItems.Sum(item => item.WeightGram) / 1000m,
            3,
            MidpointRounding.AwayFromZero);


        if (weightKg <= 0)
            throw AppException.Conflict("Tổng trọng lượng cua không hợp lệ.");

        var transaction = new FrozenStorageTransaction
        {
            TransactionCode = NewTransactionCode(
                FrozenStorageTransactionType.Inbound),
            FrozenLotId = lot.Id,
            HarvestVoucherId = voucher.Id,
            FarmingAreaId = lot.FarmingAreaId!.Value,
            Type = FrozenStorageTransactionType.Inbound,
            Status = FrozenStorageTransactionStatus.PendingApproval,
            RequestedQuantity = quantity,
            RequestedWeightKg = weightKg,
            StorageLocation = string.Join("; ", pendingItems.Select(x => x.InboundStorageLocation).Distinct()),
            CreatedByUserId = _currentUser.UserId,
            Notes = NormalizeOptionalText(request.Notes)
                ?? "Staff xác nhận đã đưa cua vào Frozen Lot."
        };

        await _uow.FrozenStorageTransactions.AddAsync(
            transaction, ct);

        lot.ConcurrencyVersion++;
        _uow.FrozenLots.Update(lot);
        await SaveInventoryChangesAsync(ct);
        // Gửi thông báo cho Farm Manager duyệt phiếu nhập kho.
        await _notifications.NotifyAfterSaveAsync(
    NotificationTypeCodes.HarvestInboundPending,
    $"Harvest Voucher {voucher.VoucherCode} đã được gửi yêu cầu nhập kho, vui lòng kiểm tra và phê duyệt.",
    areaId: lot.FarmingAreaId,
    tokens: new Dictionary<string, string?> { ["targetType"] = "frozen_inbound", ["targetId"] = transaction.Id.ToString() },
    ct: ct);
        return ApiResponse<FrozenStorageTransactionDto>.Ok(
            MapTransaction(transaction) with { Placement = PlacementItems(pendingItems) },
            "Đã xác nhận và tạo phiếu nhập kho, chờ Farm Manager duyệt.");
    }

    public async Task<byte[]> GetFrozenLotBarcodePngAsync(
    Guid lotId,
    CancellationToken ct = default)
    {
        if (lotId == Guid.Empty)
            throw AppException.BadRequest("ID của lô cấp đông không được để trống.");

        var lot = await _uow.FrozenLots.GetByIdAsync(lotId, ct)
            ?? throw AppException.NotFound("Frozen lot");

        await EnsureLotAreaAsync(lot, ct);

        if (string.IsNullOrWhiteSpace(lot.LotCode))
            throw AppException.BadRequest("Mã lô cấp đông không được để trống.");

        var writer = new BarcodeWriter
        {
            Format = BarcodeFormat.CODE_128,
            Options = new EncodingOptions
            {
                Width = 600,
                Height = 160,
                Margin = 20
            }
        };

        using var bitmap = writer.Write(lot.LotCode);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, quality: 100);

        return png.ToArray();
    }

    public async Task<ApiResponse<FrozenLotDto>> GetLotByBarcodeAsync(
    string barcodeValue,
    CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(barcodeValue))
            throw AppException.BadRequest("Lot barcode is required.");

        var barcode = barcodeValue.Trim().ToUpperInvariant();
        if (!barcode.StartsWith("FZ-", StringComparison.Ordinal))
            throw AppException.BadRequest("Barcode không phải mã lô cấp đông.");

        var lot = await _uow.FrozenLots.FirstOrDefaultAsync(x => x.LotCode == barcode, ct)
        ?? throw AppException.NotFound("Frozen lot");

        await EnsureLotAreaAsync(lot, ct);
        return ApiResponse<FrozenLotDto>.Ok(MapToDto(lot));
    }

    public async Task<ApiResponse<PublicFrozenCrabTraceabilityDto>>
    GetPublicCrabTraceabilityByBarcodeAsync(
        string barcodeValue,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(barcodeValue))
            throw AppException.BadRequest("Crab barcode is required.");

        var barcode = barcodeValue.Trim().ToUpperInvariant();

        if (!barcode.StartsWith("FC-", StringComparison.Ordinal) || barcode.Length > 100)
            throw AppException.NotFound("Frozen crab item");
        var item = await _uow.FrozenCrabItems.FirstOrDefaultAsync(
            x => x.BarcodeValue == barcode,
            ct) ?? throw AppException.NotFound("Frozen crab item");
        if (item.StockState is not ("Available" or "Dispatched" or "Disposed"))
            throw AppException.NotFound("Frozen crab item");
        var crab = await _uow.Crabs.GetByIdAsync(item.CrabId, ct)
        ?? throw AppException.NotFound("Crab");

        var sourceLot = await _uow.CrabLots.GetByIdAsync(crab.CrabLotId, ct)
            ?? throw AppException.NotFound("CrabLot");

        // Chỉ trả snapshot nguồn gốc cần cho khách; không trả ID nội bộ,
        // tồn kho, trạng thái dispatch hay dữ liệu giao dịch.
        return ApiResponse<PublicFrozenCrabTraceabilityDto>.Ok(
            new PublicFrozenCrabTraceabilityDto(
                item.CrabCode,
                item.LotCode,
                sourceLot.LotCode,  // mã lô cua nhập ban đầu, lấy qua Crab.CrabLotId
                item.HarvestVoucherCode,
                item.HarvestDate,
                item.FrozenDate,
                item.WeightGram,
                item.Grade, item.ExpiryDate));
    }

    // Chuyển entity sản phẩm cua cấp đông sang DTO trả về cho API.
    private static FrozenCrabItemDto MapToFrozenCrabItemDto(FrozenCrabItem item)
    {
        return new FrozenCrabItemDto(
            item.Id,
            item.BarcodeValue,
            item.LotCode,
            item.CrabCode,
            item.HarvestVoucherCode,
            item.HarvestDate,
            item.FrozenDate,
            item.ExpiryDate,
            item.WeightGram,
            item.Grade,
            item.StockState,
            item.DispatchedAt,
            item.OutboundTransactionId,
            StorageLocation: item.InboundStorageLocation, FrozenBinId: item.FrozenBinId);
    }
    //helper//

    private static void ValidateUpdateRequest(UpdateFrozenLotRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Status))
        {
            throw AppException.BadRequest(
                "Trạng thái lô cấp đông không được để trống.");
        }

        ValidateCommonFields(
            request.FrozenDate,
            request.ExpiryDate,
            requirePositiveInventory: true,
            request.WeightKg,
            request.Quantity,
            request.Grade);
    }

    private static void ValidateCommonFields(
        DateTime frozenDate,
        DateTime expiryDate,
        bool requirePositiveInventory,
        decimal weightKg,
        int quantity,
        string? grade)
    {
        if (frozenDate == default)
        {
            throw AppException.BadRequest(
                "Ngày cấp đông không hợp lệ.");
        }

        if (expiryDate == default)
        {
            throw AppException.BadRequest(
                "Ngày hết hạn không hợp lệ.");
        }

        if (expiryDate <= frozenDate)
        {
            throw AppException.BadRequest(
                "Ngày hết hạn phải sau ngày cấp đông.");
        }

        if (requirePositiveInventory && weightKg < 0)
        {
            throw AppException.BadRequest(
                "Trọng lượng tồn không được âm.");
        }

        if (requirePositiveInventory && quantity < 0)
        {
            throw AppException.BadRequest(
                "Số lượng tồn không được âm.");
        }

        if (!string.IsNullOrWhiteSpace(grade) &&
            !AllowedGrades.Contains(grade.Trim()))
        {
            throw AppException.BadRequest(
                "Phân loại lô chỉ chấp nhận S, M hoặc L.");
        }
    }

    private static string? NormalizeGrade(string? grade)
    {
        return string.IsNullOrWhiteSpace(grade)
            ? null
            : grade.Trim().ToUpperInvariant();
    }

    private static string? NormalizeOptionalText(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }
}
