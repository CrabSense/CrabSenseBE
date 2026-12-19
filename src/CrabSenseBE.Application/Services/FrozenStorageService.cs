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

public partial class FrozenStorageService : IFrozenStorageService
{
    private static readonly HashSet<string> AllowedGrades =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "S",
            "M",
            "L"
        };

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly FarmAreaScope _areas;
    private readonly INotificationService _notifications;

    public FrozenStorageService(
        IUnitOfWork uow,
        ICurrentUserService currentUser,
        INotificationService notifications)
    {
        _uow = uow;
        _currentUser = currentUser;
        _notifications = notifications;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    public async Task<ApiResponse<IEnumerable<FrozenLotDto>>> GetAllAsync(
        CancellationToken ct = default, FrozenLotListFilter? filter = null)
    {
        var allowedAreas = await _areas.AreaIdsAsync(ct);
        if (filter is not null)
        {
            if (filter.AreaId is Guid area) await _areas.EnsureAsync(area, manage: false, ct);
            var offset = FrozenListOffset(filter.Page, filter.PageSize);
            var query = _uow.FrozenLots.Query().AsNoTracking();
            if (allowedAreas is not null)
                query = query.Where(x => x.FarmingAreaId.HasValue && allowedAreas.Contains(x.FarmingAreaId.Value));
            if (filter.AreaId is Guid scope) query = query.Where(x => x.FarmingAreaId == scope);
            if (filter.OpenForInbound is bool open) query = query.Where(x => x.IsOpenForInbound == open);
            var rows = await query.OrderByDescending(x => x.FrozenDate).ThenByDescending(x => x.Id)
                .Skip(offset).Take(filter.PageSize)
                .Select(x => new { Lot = x, HasOpenOutbound = x.StorageTransactions.Any(t =>
                    t.Type == FrozenStorageTransactionType.Outbound &&
                    (t.Status == FrozenStorageTransactionStatus.PendingApproval ||
                     t.Status == FrozenStorageTransactionStatus.Approved)) })
                .ToListAsync(ct);
            return ApiResponse<IEnumerable<FrozenLotDto>>.Ok(rows.Select(row =>
                MapToDto(row.Lot) with { HasOpenOutbound = row.HasOpenOutbound }).ToList());
        }
        var lots = (await _uow.FrozenLots.GetAllAsync(ct))
            .Where(lot => allowedAreas is null
                || (lot.FarmingAreaId is Guid areaId && allowedAreas.Contains(areaId)));

        var result = lots
            .OrderByDescending(x => x.FrozenDate)
            .Select(MapToDto)
            .ToList();

        return ApiResponse<IEnumerable<FrozenLotDto>>.Ok(
            result,
            "Lấy danh sách lô cấp đông thành công.");
    }

    private static int FrozenListOffset(int page, int pageSize)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100)
            throw AppException.BadRequest("Trang dữ liệu kho đông không hợp lệ.");
        return (page - 1) * pageSize;
    }

    public async Task<ApiResponse<FrozenLotDto>> GetByIdAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var lot = await _uow.FrozenLots.GetByIdAsync(id, ct);

        if (lot is null)
        {
            throw AppException.NotFound("Frozen lot");
        }
        await EnsureLotAreaAsync(lot, ct);

        return ApiResponse<FrozenLotDto>.Ok(
            MapToDto(lot),
            "Lấy thông tin lô cấp đông thành công.");
    }

    public async Task<ApiResponse<FrozenLotDto>> CreateAsync(
        CreateFrozenLotRequest request,
        CancellationToken ct = default)
    {

        ValidateCapacity(request.CapacityKg, 0m);
        var frozenAt = DateTime.UtcNow;
        var expiryAt = frozenAt.AddYears(1);
        var generatedLotCode =
            $"FZ-{frozenAt:yyyyMMdd}-{Guid.NewGuid():N}".ToUpperInvariant();

        if (request.FarmingAreaId == Guid.Empty)
            throw AppException.BadRequest("Cần xác định khu cho lô cấp đông.");

        if (await _uow.FrozenLots.AnyAsync(
                lot => lot.LotCode == generatedLotCode,
                ct))
        {
            throw AppException.Conflict(
                $"Mã lô cấp đông '{generatedLotCode}' đã tồn tại.");
        }

        var actor = await _areas.CurrentUserAsync(ct);
        if (actor is not null && actor.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ Farm Manager được tạo lô cấp đông.");

        await _areas.EnsureAsync(request.FarmingAreaId, manage: false, ct);

        var lot = new FrozenLot
        {
            LotCode = generatedLotCode,
            HarvestVoucherId = null,
            FarmingAreaId = request.FarmingAreaId,
            FrozenDate = frozenAt,
            ExpiryDate = expiryAt,
            WeightKg = 0,
            Quantity = 0,
            Grade = null,
            Status = FrozenLotStatus.Available,
            StorageLocation = NormalizeOptionalText(request.StorageLocation),
            IsOpenForInbound = request.IsOpenForInbound,
            CapacityKg = request.CapacityKg
        };
        await _uow.FrozenLots.AddAsync(lot, ct);
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<FrozenLotDto>.Ok(
            MapToDto(lot),
            "Tạo lô cấp đông thành công.");
    }

    public async Task<ApiResponse<FrozenLotDto>> UpdateAsync(
        Guid id,
        UpdateFrozenLotRequest request,
        CancellationToken ct = default)
    {
        ValidateUpdateRequest(request);

        var lot = await _uow.FrozenLots.GetByIdAsync(id, ct);

        if (lot is null)
        {
            throw AppException.NotFound("Lô cấp đông không tồn tại.");
        }
        await EnsureLotAreaAsync(lot, ct);
        var businessDate = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);
        var effectiveStatus = FrozenLotExpiry.EffectiveStatus(lot, businessDate);

        if (!Enum.TryParse<FrozenLotStatus>(
                request.Status,
                ignoreCase: true,
                out var requestedStatus) || !Enum.IsDefined(requestedStatus))
        {
            throw AppException.BadRequest(
                $"Trạng thái lô cấp đông '{request.Status}' không hợp lệ.");
        }
        if (request.Quantity != lot.Quantity
            || request.WeightKg != lot.WeightKg
            || (requestedStatus != lot.Status && requestedStatus != effectiveStatus))
            throw AppException.BadRequest(
                "Không sửa số tồn hoặc trạng thái qua API thông tin lô. Hãy dùng phiếu nhập/xuất kho.");

        ValidateCapacity(request.CapacityKg, lot.WeightKg);
        if (request.CapacityKg is decimal capacity && capacity != lot.CapacityKg
            && lot.WeightKg + await PendingInboundWeightKgAsync(_uow, lot.Id, ct) > capacity)
            throw AppException.BadRequest(
                "Sức chứa không được nhỏ hơn tổng trọng lượng đang tồn và chờ nhập của lô.");


        if ((request.FrozenDate.Date != lot.FrozenDate.Date || request.ExpiryDate.Date != lot.ExpiryDate.Date)
            && await _uow.FrozenCrabItems.AnyAsync(item => item.FrozenLotId == lot.Id, ct))
            throw AppException.Conflict("Không thay đổi ngày cấp đông hoặc hạn dùng khi lô đã có barcode.");
        if (effectiveStatus == FrozenLotStatus.Expired && request.ExpiryDate.Date > lot.ExpiryDate.Date)
            throw AppException.Conflict("Không thể gia hạn một lô đã quá hạn.");

        if (lot.HarvestVoucherId.HasValue)
        {
            var harvestVoucher = await _uow.HarvestVouchers.GetByIdAsync(
                lot.HarvestVoucherId.Value,
                ct);

            if (harvestVoucher is not null &&
                request.FrozenDate.Date < harvestVoucher.HarvestDate.Date)
            {
                throw AppException.BadRequest(
                    "Ngày cấp đông không được trước ngày thu hoạch.");
            }
        }
        if (request.IsOpenForInbound.HasValue)
        {
            if (request.IsOpenForInbound.Value)
            {
                await EnsureInboundAllowedAsync(lot, ct);
                if (request.ExpiryDate.Date < businessDate)
                    throw AppException.Conflict("Không thể mở nhập cho lô có ngày hết hạn đã qua.");

                // Lot đã có item thì phải tạo lot mới, không mở lại lot cũ.
                if (!lot.IsOpenForInbound &&
                    await _uow.FrozenCrabItems.AnyAsync(
                        x => x.FrozenLotId == lot.Id, ct))
                    throw AppException.BadRequest("Lot đã có lịch sử barcode; hãy tạo lô cấp đông mới.");

                // Đảm bảo chỉ có một lot mở trong khu.
                if (await _uow.FrozenLots.AnyAsync(
                        x => x.Id != lot.Id
                             && x.FarmingAreaId == lot.FarmingAreaId
                             && x.IsOpenForInbound,
                        ct))
                    throw AppException.BadRequest("Khu này đã có lô cấp đông đang mở.");
            }
            else
            {
                // Không đóng lot khi còn cua chưa được nhập kho.
                if (await _uow.FrozenCrabItems.AnyAsync(
                        x => x.FrozenLotId == lot.Id
                             && x.StockState == "PendingInbound",
                        ct))
                    throw AppException.Conflict(
                        "Không thể đóng lot khi còn cua PendingInbound.");
            }

            lot.IsOpenForInbound = request.IsOpenForInbound.Value;
        }

        lot.FrozenDate = DateTime.SpecifyKind(request.FrozenDate.Date, DateTimeKind.Utc);
        lot.ExpiryDate = DateTime.SpecifyKind(request.ExpiryDate.Date, DateTimeKind.Utc);
        if (request.CapacityKg.HasValue)
            lot.CapacityKg = request.CapacityKg;
        // Client cũ vẫn có thể cập nhật phân loại qua API hiện có.
        if (!request.CapacityKg.HasValue || request.Grade is not null)
            lot.Grade = NormalizeGrade(request.Grade);
        lot.StorageLocation = NormalizeOptionalText(request.StorageLocation);

        // Phiếu kho đọc trước khi sửa hạn dùng phải tải lại lô.
        lot.ConcurrencyVersion++;
        _uow.FrozenLots.Update(lot);
        await SaveInventoryChangesAsync(ct);

        return ApiResponse<FrozenLotDto>.Ok(
            MapToDto(lot),
            "Cập nhật lô cấp đông thành công.");
    }

    public async Task<ApiResponse> DeleteAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var lot = await _uow.FrozenLots.GetByIdAsync(id, ct);

        if (lot is null)
        {
            throw AppException.NotFound("Frozen lot");
        }
        await EnsureLotAreaAsync(lot, ct);
        if (await _uow.FrozenStorageTransactions.AnyAsync(
                transaction => transaction.FrozenLotId == id, ct))
            throw AppException.Conflict("Không thể xóa lô đã có lịch sử nhập/xuất kho.");

        if (lot.Quantity != 0 || lot.WeightKg != 0)
            throw AppException.Conflict("Không thể xóa lô còn tồn kho.");
        if (lot.Status == FrozenLotStatus.Reserved)
        {
            throw AppException.Conflict(
                "Không thể xóa lô cấp đông đang được đặt trước.");
        }

        if (lot.Status == FrozenLotStatus.Shipped)
        {
            throw AppException.Conflict(
                "Không thể xóa lô cấp đông đã xuất kho.");
        }

        _uow.FrozenLots.Remove(lot);
        await _uow.SaveChangesAsync(ct);

        return ApiResponse.Ok("Xóa lô cấp đông thành công.");
    }

    public async Task<ApiResponse<FrozenInventorySummaryDto>>
    GetInventorySummaryAsync(CancellationToken ct = default)
    {
        var allLots = await ScopedLotsAsync(ct);
        var today = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);

        /*
         * Shipped không còn nằm trong kho nên không được tính vào tồn kho.
         *
         * Một lô đã quá ExpiryDate được xem là Expired,
         * ngay cả khi Status trong database vẫn là Available hoặc Reserved.
         */
        var inventoryLots = allLots
            .Where(x => x.Status != FrozenLotStatus.Shipped)
            .Select(x => new FrozenInventoryItem(
                x,
                FrozenLotExpiry.EffectiveStatus(x, today)))
            .ToList();

        var availableLots = inventoryLots
            .Where(x => x.Status == FrozenLotStatus.Available)
            .ToList();

        var reservedLots = inventoryLots
            .Where(x => x.Status == FrozenLotStatus.Reserved)
            .ToList();

        var expiredLots = inventoryLots
            .Where(x => x.Status == FrozenLotStatus.Expired)
            .ToList();

        var byGrade = inventoryLots
            .GroupBy(x => NormalizeGroupValue(x.Lot.Grade, "Unclassified"))
            .Select(group => new FrozenInventoryByGradeDto(
                Grade: group.Key,
                TotalLots: group.Count(),
                TotalQuantity: group.Sum(x => x.Lot.Quantity),
                TotalWeightKg: group.Sum(x => x.Lot.WeightKg)))
            .OrderBy(x => x.Grade)
            .ToList();

        var byLocation = inventoryLots
            .GroupBy(x => NormalizeGroupValue(
                x.Lot.StorageLocation,
                "Unassigned"))
            .Select(group => new FrozenInventoryByLocationDto(
                StorageLocation: group.Key,
                TotalLots: group.Count(),
                TotalQuantity: group.Sum(x => x.Lot.Quantity),
                TotalWeightKg: group.Sum(x => x.Lot.WeightKg)))
            .OrderBy(x => x.StorageLocation)
            .ToList();

        var byStatus = inventoryLots
            .GroupBy(x => x.Status)
            .Select(group => new FrozenInventoryByStatusDto(
                Status: group.Key.ToString(),
                TotalLots: group.Count(),
                TotalQuantity: group.Sum(x => x.Lot.Quantity),
                TotalWeightKg: group.Sum(x => x.Lot.WeightKg)))
            .OrderBy(x => x.Status)
            .ToList();

        var summary = new FrozenInventorySummaryDto(
            TotalLots: inventoryLots.Count,
            TotalQuantity: inventoryLots.Sum(x => x.Lot.Quantity),
            TotalWeightKg: inventoryLots.Sum(x => x.Lot.WeightKg),

            AvailableLots: availableLots.Count,
            AvailableQuantity: availableLots.Sum(x => x.Lot.Quantity),
            AvailableWeightKg: availableLots.Sum(x => x.Lot.WeightKg),

            ReservedLots: reservedLots.Count,
            ReservedQuantity: reservedLots.Sum(x => x.Lot.Quantity),
            ReservedWeightKg: reservedLots.Sum(x => x.Lot.WeightKg),

            ExpiredLots: expiredLots.Count,
            ExpiredQuantity: expiredLots.Sum(x => x.Lot.Quantity),
            ExpiredWeightKg: expiredLots.Sum(x => x.Lot.WeightKg),

            ByGrade: byGrade,
            ByLocation: byLocation,
            ByStatus: byStatus);

        return ApiResponse<FrozenInventorySummaryDto>.Ok(
            summary,
            "Lấy thống kê tồn kho cấp đông thành công.");
    }


    public async Task<ApiResponse<IEnumerable<FrozenStorageAgingDto>>>
    GetStorageAgingAsync(CancellationToken ct = default)
    {
        var lots = await ScopedLotsAsync(ct);
        var today = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);

        var result = lots
            .Where(x => x.Status != FrozenLotStatus.Shipped)
            .Select(x =>
            {
                var storageDays = Math.Max(
                    0,
                    (today - x.FrozenDate.Date).Days);

                var remainingDays =
                    (x.ExpiryDate.Date - today).Days;

                var agingStatus = FrozenLotExpiry.EffectiveStatus(x, today) == FrozenLotStatus.Expired
                    ? "Expired"
                    : GetAgingStatus(remainingDays);

                return new FrozenStorageAgingDto(
                    Id: x.Id,
                    LotCode: x.LotCode,
                    FrozenDate: x.FrozenDate,
                    ExpiryDate: x.ExpiryDate,
                    StorageDays: storageDays,
                    RemainingDays: remainingDays,
                    AgingStatus: agingStatus,
                    Grade: x.Grade,
                    Quantity: x.Quantity,
                    WeightKg: x.WeightKg,
                    StorageLocation: x.StorageLocation);
            })
            .OrderBy(x => x.RemainingDays)
            .ThenBy(x => x.LotCode)
            .ToList();

        return ApiResponse<IEnumerable<FrozenStorageAgingDto>>.Ok(
            result,
            "Lấy thông tin thời gian lưu kho thành công.");
    }

    public async Task<ApiResponse<IEnumerable<ExpiringFrozenLotDto>>>
    GetExpiringLotsAsync(
        int days,
        CancellationToken ct = default)
    {
        if (days <= 0)
        {
            throw AppException.BadRequest(
                "Số ngày cảnh báo phải lớn hơn 0.");
        }

        if (days > 365)
        {
            throw AppException.BadRequest(
                "Số ngày cảnh báo không được lớn hơn 365.");
        }

        var lots = await ScopedLotsAsync(ct);
        var today = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);

        var result = lots
            .Where(x => FrozenLotExpiry.CountsAsCurrentStock(x, today))
            .Select(x =>
            {
                var storageDays = Math.Max(
                    0,
                    (today - x.FrozenDate.Date).Days);

                var remainingDays =
                    (x.ExpiryDate.Date - today).Days;

                return new
                {
                    Lot = x,
                    StorageDays = storageDays,
                    RemainingDays = remainingDays
                };
            })
            .Where(x =>
                x.RemainingDays >= 0 &&
                x.RemainingDays <= days)
            .Select(x => new ExpiringFrozenLotDto(
                Id: x.Lot.Id,
                LotCode: x.Lot.LotCode,
                FrozenDate: x.Lot.FrozenDate,
                ExpiryDate: x.Lot.ExpiryDate,
                StorageDays: x.StorageDays,
                RemainingDays: x.RemainingDays,
                AlertLevel: GetExpiryAlertLevel(
                    x.RemainingDays,
                    days),
                Status: x.Lot.Status.ToString(),
                Grade: x.Lot.Grade,
                Quantity: x.Lot.Quantity,
                WeightKg: x.Lot.WeightKg,
                StorageLocation: x.Lot.StorageLocation))
            .OrderBy(x => x.RemainingDays)
            .ThenBy(x => x.LotCode)
            .ToList();

        return ApiResponse<IEnumerable<ExpiringFrozenLotDto>>.Ok(
            result,
            $"Lấy danh sách lô cấp đông sắp hết hạn trong {days} ngày thành công.");
    }
    private static void ValidateCapacity(decimal? capacityKg, decimal currentWeightKg)
    {
        if (capacityKg is not decimal capacity) return;
        if (capacity <= 0m || capacity > 999999999.999m || decimal.Round(capacity, 3) != capacity)
            throw AppException.BadRequest(
                "Sức chứa phải lớn hơn 0, tối đa 999999999,999 kg và có tối đa 3 chữ số thập phân.");
        if (capacity < currentWeightKg)
            throw AppException.BadRequest("Sức chứa không được nhỏ hơn trọng lượng đang tồn trong lô.");
    }

    internal static async Task EnsureCapacityForHarvestAsync(
        IUnitOfWork uow, FrozenLot lot, decimal newWeightGram, CancellationToken ct)
    {
        if (!lot.CapacityKg.HasValue) return;

        // Giữ đủ chỗ cho các phiếu thu hoạch đã gắn barcode nhưng còn chờ nhập.
        var pendingWeight = await PendingInboundWeightKgAsync(uow, lot.Id, ct);
        var addedWeight = decimal.Round(newWeightGram / 1000m, 3, MidpointRounding.AwayFromZero);
        EnsureCapacity(lot, lot.WeightKg + pendingWeight + addedWeight);
    }

    private static async Task<decimal> PendingInboundWeightKgAsync(
        IUnitOfWork uow, Guid lotId, CancellationToken ct)
    {
        var pending = await uow.FrozenCrabItems.FindAsync(
            item => item.FrozenLotId == lotId && item.StockState == "PendingInbound", ct);
        return pending.GroupBy(item => item.HarvestVoucherCode)
            .Sum(group => decimal.Round(group.Sum(item => item.WeightGram) / 1000m, 3,
                MidpointRounding.AwayFromZero));
    }

    private static void EnsureCapacity(FrozenLot lot, decimal resultingWeightKg)
    {
        if (lot.CapacityKg is decimal capacity && resultingWeightKg > capacity)
            throw AppException.Conflict(
                $"Nhập kho sẽ vượt sức chứa của lô ({capacity:0.###} kg). Hãy kiểm tra lại sức chứa trước khi tiếp tục.");
    }

}
