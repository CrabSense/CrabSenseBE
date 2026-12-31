using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.DTOs.FrozenStorage;

public record AssignFrozenDispatchLine(Guid FrozenLotId, int Quantity, Guid? BinId = null, bool? IsSoftshell = null, string? Grade = null);
public record AssignFrozenDispatchRequest(Guid FarmingAreaId, Guid StaffId,
    bool? IsSoftshell, IReadOnlyList<AssignFrozenDispatchLine> Lines, DateTimeOffset? ScheduledAt = null);
public record ConfirmFrozenDispatchLine(Guid TransactionId, bool GroupChecked,
    IReadOnlyList<string> Barcodes);
public record ConfirmFrozenDispatchRequest(IReadOnlyList<ConfirmFrozenDispatchLine> Lines);
public record FrozenDispatchItemDto(string CrabCode, string Barcode, string? StorageLocation = null,
    decimal? WeightGram = null, string? ConfirmationMethod = null);
public record FrozenDispatchLineDto(Guid TransactionId, Guid LotId, string LotCode,
    int Quantity, decimal WeightKg, bool WholeTypeGroup, IReadOnlyList<FrozenDispatchItemDto> Items,
    string? TransactionCode = null, Guid? BinId = null, string? BinLabel = null, bool? IsSoftshell = null, string? Grade = null);
public record FrozenDispatchDto(Guid Id, Guid AreaId, Guid StaffId, bool IsSoftshell,
    string Status, IReadOnlyList<FrozenDispatchLineDto> Lines,
    DateTime? CreatedAt = null, string? StaffName = null,
    string? CancellationReason = null, DateTime? DeliveredAt = null, DateTime? CancelledAt = null,
    DateTimeOffset? ScheduledAt = null, IReadOnlyList<FrozenDispatchScheduleChange>? ScheduleHistory = null, bool MixedTypes = false);

public record FrozenDispatchScheduleChange(DateTimeOffset? PreviousAt, DateTimeOffset ScheduledAt,
    Guid ChangedByUserId, DateTimeOffset ChangedAt, string? ChangedByName = null);
public record RescheduleFrozenDispatchRequest(Guid ExpectedStaffId, DateTimeOffset? ExpectedScheduledAt,
    DateTimeOffset ScheduledAt);

public record CancelFrozenDispatchRequest(Guid ExpectedStaffId, string? Reason, bool ConfirmedNotDispatched);
public record ReassignFrozenDispatchRequest(Guid ExpectedStaffId, Guid StaffId);

public record FrozenLotListFilter(Guid? AreaId, bool? OpenForInbound, int Page, int PageSize);
public record FrozenTransactionListFilter(Guid? AreaId, Guid? LotId,
    FrozenStorageTransactionType? Type, bool? OpenOnly, int Page, int PageSize);

/// <summary>Thông tin lô cua cấp đông.</summary>
public record FrozenLotDto(
    Guid Id,
    string LotCode,
    Guid? HarvestVoucherId,
    DateTime FrozenDate,
    DateTime ExpiryDate,
    decimal WeightKg,
    string? Grade,
    int Quantity,
    string Status,
    string? StorageLocation,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    Guid? FarmingAreaId = null,
    bool IsOpenForInbound = false,
    decimal? CapacityKg = null)
{
    public bool? HasOpenOutbound { get; init; }
    public string? CapacityWarning { get; init; }
}

/// <summary>Yêu cầu tạo lô cua cấp đông.</summary>
public record CreateFrozenLotRequest(
    Guid FarmingAreaId,
    string? StorageLocation,
    bool IsOpenForInbound = true,
    decimal? CapacityKg = null
);

/// <summary>Yêu cầu cập nhật lô cua cấp đông.</summary>
public record UpdateFrozenLotRequest(
    DateTime FrozenDate,
    DateTime ExpiryDate,
    decimal WeightKg,
    string? Grade,
    int Quantity,
    string Status,
    string? StorageLocation,
    bool? IsOpenForInbound = null,
    decimal? CapacityKg = null
);

/// <summary>Tổng hợp tồn kho cấp đông.</summary>
public record FrozenInventorySummaryDto(
    int TotalLots,
    int TotalQuantity,
    decimal TotalWeightKg,
    int AvailableLots,
    int AvailableQuantity,
    decimal AvailableWeightKg,
    int ReservedLots,
    int ReservedQuantity,
    decimal ReservedWeightKg,
    int ExpiredLots,
    int ExpiredQuantity,
    decimal ExpiredWeightKg,
    IEnumerable<FrozenInventoryByGradeDto> ByGrade,
    IEnumerable<FrozenInventoryByLocationDto> ByLocation,
    IEnumerable<FrozenInventoryByStatusDto> ByStatus
);

/// <summary>Tồn kho được phân nhóm theo kích cỡ.</summary>
public record FrozenInventoryByGradeDto(
    string Grade,
    int TotalLots,
    int TotalQuantity,
    decimal TotalWeightKg
);

/// <summary>Tồn kho được phân nhóm theo vị trí lưu trữ.</summary>
public record FrozenInventoryByLocationDto(
    string StorageLocation,
    int TotalLots,
    int TotalQuantity,
    decimal TotalWeightKg
);

/// <summary>Tồn kho được phân nhóm theo trạng thái.</summary>
public record FrozenInventoryByStatusDto(
    string Status,
    int TotalLots,
    int TotalQuantity,
    decimal TotalWeightKg
);

public record FrozenStorageAgingDto(
    Guid Id,
    string LotCode,
    DateTime FrozenDate,
    DateTime ExpiryDate,
    int StorageDays,
    int RemainingDays,
    string AgingStatus,
    string? Grade,
    int Quantity,
    decimal WeightKg,
    string? StorageLocation
);

/// <summary>
/// Thông tin lô cấp đông sắp hết thời gian bảo quản.
/// </summary>
public record ExpiringFrozenLotDto(
    Guid Id,
    string LotCode,
    DateTime FrozenDate,
    DateTime ExpiryDate,
    int StorageDays,
    int RemainingDays,
    string AlertLevel,
    string Status,
    string? Grade,
    int Quantity,
    decimal WeightKg,
    string? StorageLocation
);
/// <summary>
/// Thông tin của một cua được đóng gói trong lô.
/// WeightGram và Grade là số liệu riêng của từng cua.
/// </summary>
public record FrozenCrabItemInput(
    Guid HarvestLineId,
    decimal WeightGram,
    string Grade);

/// <summary>
/// Đăng ký toàn bộ sản phẩm cua trong lô để sinh barcode.
/// </summary>
public record RegisterFrozenCrabItemsRequest(
    IReadOnlyCollection<FrozenCrabItemInput> Items);

/// <summary>
/// Dữ liệu trả về khi tạo hoặc tra cứu barcode cua cấp đông.
/// </summary>
public record FrozenCrabItemDto(
    Guid Id,
    string BarcodeValue,
    string LotCode,
    string CrabCode,
    string? HarvestVoucherCode,
    DateTime HarvestDate,
    DateTime FrozenDate,
    DateTime ExpiryDate,
    decimal WeightGram,
    string Grade,
    string StockState = "Unverified",
    DateTime? DispatchedAt = null,
    Guid? OutboundTransactionId = null,
    bool? IsSoftshell = null,
    string? StorageLocation = null, Guid? FrozenBinId = null);

public record ReconcileFrozenItemsRequest(IReadOnlyList<Guid> AvailableItemIds, string Reason);

public record CreateFrozenStorageTransactionRequest(
    Guid FrozenLotId,
    string Type,
    int RequestedQuantity,
    decimal RequestedWeightKg,
    string? Notes = null,
    string? StorageLocation = null);

public record RejectFrozenStorageTransactionRequest(string Reason);

public record ExecuteFrozenStorageTransactionRequest(
    int ActualQuantity,
    decimal ActualWeightKg,
    string? Notes = null,
    string? VarianceReason = null,
    IReadOnlyList<Guid>? FrozenCrabItemIds = null);

public record FrozenStorageTransactionDto(
    Guid Id,
    string TransactionCode,
    Guid FrozenLotId,
    Guid FarmingAreaId,
    Guid? HarvestVoucherId,
    string Type,
    string Status,
    int RequestedQuantity,
    decimal RequestedWeightKg,
    int? ActualQuantity,
    decimal? ActualWeightKg,
    Guid CreatedByUserId,
    Guid? ApprovedByUserId,
    DateTime? ApprovedAt,
    string? RejectionReason,
    Guid? PerformedByUserId,
    DateTime? PerformedAt,
    string? Notes,
    DateTime CreatedAt,
    int? ApprovedQuantity = null,
    decimal? ApprovedWeightKg = null,
    int? QuantityVariance = null,
    decimal? WeightVarianceKg = null,
    string? VarianceReason = null,
    Guid? CancelledByUserId = null,
    DateTime? CancelledAt = null,
    string? CancellationReason = null,
    string? StorageLocation = null,
    string? SoftshellStorageLocation = null,
    string? HardshellStorageLocation = null,
    Guid? DispatchRequestId = null,
    DateTime? InboundDeadlineUtc = null,
    bool? InboundSubmittedLate = null, IReadOnlyList<FrozenPlacementItem>? Placement = null);

public record FrozenInventoryCrabDto(string CrabCode, decimal WeightGram, string? HarvestVoucherCode);

public record FrozenInventoryAdjustmentDto(
    Guid Id,
    Guid FrozenLotId,
    Guid FrozenStorageTransactionId,
    Guid FarmingAreaId,
    int QuantityDelta,
    decimal WeightDeltaKg,
    int QuantityBefore,
    int QuantityAfter,
    decimal WeightBeforeKg,
    decimal WeightAfterKg,
    Guid PerformedByUserId,
    string? Reason,
    DateTime CreatedAt,
    IReadOnlyList<FrozenInventoryCrabDto>? Crabs = null,
    bool MatchedByInventoryTime = false);

public record VerifyFrozenOpeningBalanceRequest(
    int OpeningQuantity,
    decimal OpeningWeightKg,
    string Reason);

public record AssignFrozenOpeningBalanceAreaRequest(
    Guid FarmingAreaId,
    string Reason);

public record FrozenInventoryOpeningBalanceDto(
    Guid Id,
    Guid FrozenLotId,
    Guid? FarmingAreaId,
    int OpeningQuantity,
    decimal OpeningWeightKg,
    DateTime OpeningDate,
    string Source,
    string VerificationStatus,
    Guid? VerifiedByUserId,
    DateTime? VerifiedAt,
    string? VerificationNote,
    int RecordedQuantityDelta,
    decimal RecordedWeightDeltaKg,
    int ExpectedCurrentQuantity,
    decimal ExpectedCurrentWeightKg,
    int ActualCurrentQuantity,
    decimal ActualCurrentWeightKg,
    bool IsReconciled);

// Staff xác nhận đã đưa toàn bộ cua của Voucher vào lot.
public record ConfirmHarvestVoucherInboundRequest(
    Guid HarvestVoucherId,
    Guid FrozenLotId,
    string? Notes = null,
    string? StorageLocation = null,
    string? SoftshellStorageLocation = null,
    string? HardshellStorageLocation = null,
    bool PreparePlacement = false);

    // Dữ liệu dành cho khách hàng truy xuất nguồn gốc; không chứa Id nội bộ hay trạng thái kho.
public record PublicFrozenCrabTraceabilityDto(
    string CrabCode,
    string FrozenLotCode,
    string SourceCrabLotCode,
    string? HarvestVoucherCode,
    DateTime HarvestDate,
    DateTime FrozenDate,
    decimal WeightGram,
    string Grade, DateTime? ExpiryDate = null);

public record CancelFrozenOutboundRequest(
    string Reason,
    bool ConfirmedNotDispatched);
public record SaveFrozenCabinet(string Name, int Priority, bool Active = true, int? BinCount = null, int? BinCapacity = null);
public record SaveFrozenBin(string Name, string? Grade, int Capacity, int Priority, bool Active = true);
public record FrozenBinDto(Guid Id, string Name, string Grade, int Capacity, int Priority, bool Active, int Occupied, string? LotCode = null, bool? IsSoftshell = null);
public record FrozenCabinetDto(Guid Id, string Name, int Priority, bool Active, IReadOnlyList<FrozenBinDto> Bins);
public record FrozenBinStock(Guid BinId, string BinLabel, Guid LotId, string LotCode, bool IsSoftshell,
    string Grade, int Quantity, int Available, DateTime? FirstStockedAt, DateTime? LastStockedAt, DateTime OldestHarvest);
public record FrozenCabinetOverview(IReadOnlyList<FrozenCabinetDto> Cabinets, IReadOnlyList<FrozenBinStock> Stock,
    IReadOnlyList<Guid> LegacyLotIds);
public record ReleaseFrozenPlacementRequest(Guid HarvestVoucherId, Guid FrozenLotId, bool ConfirmedRemoved);
public record FrozenPlacementItem(Guid BinId, string Location, string CrabCode, string Grade);
public record ScanFrozenDispatchRequest(Guid TransactionId, string Barcode, bool Remove = false,
    string? ConfirmationMethod = null, string? CrabCode = null);
