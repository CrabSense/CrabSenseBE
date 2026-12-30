namespace CrabSenseBE.Application.DTOs.Farm;

// --- CrabLot ---
public record CrabLotDto(
    Guid Id,
    string LotCode,
    string Name,
    DateTime ImportDate,
    int Quantity,
    int PlacedCount,
    string? SupplierName,
    decimal? TotalWeightKg,
    decimal? AverageWeightGram,
    decimal? WeightMinGram,
    decimal? WeightMaxGram,
    decimal? UnitPriceVndPerKg,
    decimal? CrabCostVnd,
    decimal? ShippingCostVnd,
    decimal? OtherCostVnd,
    decimal? TotalCostVnd,
    string Condition,
    int DeadOnArrival,
    string? Notes,
    string Status,
    IReadOnlyList<string> ImageUrls,
    DateTime? StockedAt = null,
    DateTime? ClosedAt = null,
    int? UnmoltedCountAtClose = null,
    string? CloseDisposition = null,
    IReadOnlyList<Guid>? FarmingAreaIds = null,
    bool IsPartialScope = false,
    int? RegisteredCountAtClose = null,
    int? AliveCountAtClose = null,
    int? MoltedCountAtClose = null,
    int? HarvestedCountAtClose = null,
    int? DeadCountAtClose = null,
    int? UnstockedCountAtClose = null,
    int? MissingCountAtClose = null,
    string? WorkflowStatus = null,
    int? RegistrationTargetQuantity = null,
    int? RegisteredQuantity = null,
    int? RemainingQuantity = null,
    IReadOnlyList<CrabLotAreaPlanDto>? AreaPlan = null,
    string? TransportationMethod = null,
    string? OtherTransportationMethod = null,
    uint? ConcurrencyVersion = null)
{
    public string? InboundStage { get; init; }
    public int? StockingAreasTotal { get; init; }
    public int? StockingAreasCompleted { get; init; }
    public long? ActualReceivedQuantity { get; init; }
    public long? InspectionDeadQuantity { get; init; }
    public int? ApprovedStockingShortfallQuantity { get; init; }
}

public record AdjustCrabLotAreaPlanRequest(uint? ExpectedLotVersion, IReadOnlyList<CrabLotAreaPlanDto> AreaPlan);

public record CrabLotAreaPlanDto(Guid FarmingAreaId, int Quantity);

public record NextCrabLotCodeDto(string Code);

/// <summary>
/// Nhập lô. Required: name + quantity.
/// lotCode omit → LOT-yyyyMMdd-001. average / tiền tự tính từ tổng kg + số lượng + giá.
/// </summary>
public record CreateCrabLotRequest(
    string? Name = null,
    DateTime? ImportDate = null,
    int Quantity = 0,
    string? LotCode = null,
    string? SupplierName = null,
    decimal? TotalWeightKg = null,
    decimal? WeightMinGram = null,
    decimal? WeightMaxGram = null,
    decimal? UnitPriceVndPerKg = null,
    decimal? ShippingCostVnd = null,
    decimal? OtherCostVnd = null,
    string? Condition = null,
    int DeadOnArrival = 0,
    string? Notes = null,
    DateTime? StockedAt = null,
    Guid? FarmingAreaId = null,
    IReadOnlyList<Guid>? FarmingAreaIds = null,
    IReadOnlyList<CrabLotAreaPlanDto>? AreaPlan = null,
    string? TransportationMethod = null,
    string? OtherTransportationMethod = null,
    IReadOnlyList<Guid>? TemporaryAttachmentIds = null);

public record UpdateCrabLotRequest(
    string? Name = null,
    DateTime? ImportDate = null,
    int? Quantity = null,
    string? SupplierName = null,
    decimal? TotalWeightKg = null,
    decimal? WeightMinGram = null,
    decimal? WeightMaxGram = null,
    decimal? UnitPriceVndPerKg = null,
    decimal? ShippingCostVnd = null,
    decimal? OtherCostVnd = null,
    string? Condition = null,
    int? DeadOnArrival = null,
    string? Notes = null,
    string? Status = null,
    DateTime? StockedAt = null,
    IReadOnlyList<Guid>? FarmingAreaIds = null,
    string? TransportationMethod = null,
    string? OtherTransportationMethod = null);

public record CloseCrabLotRequest(string? Disposition = null, DateTime? ClosedAt = null);

// --- Allocation ---
public record CrabBoxAllocationDto(
    Guid Id, Guid CrabId, Guid BoxId, DateTime StartTime, DateTime? EndTime, string? Notes);

/// <summary>
/// Allocate crab into a box. Required: FarmingAreaId + FarmingRowId + CrabId + BoxId
/// (box must belong to row → area). Area/Row may be omitted when BoxId is set (auto-filled).
/// </summary>
public record AllocateCrabRequest(
    Guid CrabId,
    Guid BoxId,
    Guid? FarmingAreaId = null,
    Guid? FarmingRowId = null,
    string? Notes = null,
    // Mobile transfer aliases
    Guid? SourceBoxId = null,
    Guid? DestinationBoxId = null);

/// <summary>Mobile-friendly transfer: crabId + destinationBoxId (+ optional sourceBoxId).</summary>
public record MobileTransferCrabRequest(
    Guid CrabId,
    Guid DestinationBoxId,
    Guid? SourceBoxId = null,
    string? Notes = null,
    Guid? TargetFarmAreaId = null,
    Guid? TargetRowId = null,
    Guid? TargetBoxId = null,
    string? ReasonCode = null,
    string? ReasonText = null,
    string? Note = null);

/// <summary>Sửa bản ghi allocation (ghi chú / thời gian) — không đổi crab/box.</summary>
public record UpdateAllocationRequest(
    DateTime? StartTime,
    DateTime? EndTime,
    string? Notes);

// --- Molting history ---
public record MoltingRecordDto(
    Guid Id, Guid CrabId, Guid? BoxId, DateTime MoltTime,
    decimal? WeightAfterGram, string Result, string Source, string? Notes,
    IReadOnlyList<string> PhotoUrls,
    DateTime? StartedAt = null,
    DateTime? CompletedAt = null,
    decimal? WeightBeforeGram = null,
    decimal? ShellWidthBeforeMm = null,
    decimal? ShellLengthBeforeMm = null,
    decimal? ShellWidthAfterMm = null,
    decimal? ShellLengthAfterMm = null,
    string? CameraId = null,
    bool IsVoided = false,
    DateTime? VoidedAt = null,
    Guid? VoidedByUserId = null,
    string? VoidReason = null);

public record CreateMoltingRecordRequest(
    Guid CrabId, Guid? BoxId, DateTime? MoltTime,
    decimal? WeightAfterGram, string? Result, string? Source, string? Notes,
    DateTime? StartedAt = null,
    DateTime? CompletedAt = null,
    decimal? WeightBeforeGram = null,
    decimal? ShellWidthBeforeMm = null,
    decimal? ShellLengthBeforeMm = null,
    decimal? ShellWidthAfterMm = null,
    decimal? ShellLengthAfterMm = null,
    string? CameraId = null);

public record VoidCrabEventRequest(string Reason);

/// <summary>Sửa lần ghi lột xác (lỡ nhập sai).</summary>
public record UpdateMoltingRecordRequest(
    Guid? BoxId,
    DateTime? MoltTime,
    decimal? WeightAfterGram,
    string? Result,
    string? Source,
    string? Notes,
    DateTime? StartedAt = null,
    DateTime? CompletedAt = null,
    decimal? WeightBeforeGram = null,
    decimal? ShellWidthBeforeMm = null,
    decimal? ShellLengthBeforeMm = null,
    decimal? ShellWidthAfterMm = null,
    decimal? ShellLengthAfterMm = null,
    string? CameraId = null,
    string? CorrectionReason = null);

/// <summary>One box status change event.</summary>
public record BoxStatusHistoryDto(
    Guid Id,
    Guid BoxId,
    string? OldStatus,
    string NewStatus,
    bool? OldIsOccupied,
    bool NewIsOccupied,
    DateTime ChangedAt,
    string? Reason);

public record BoxStatusHistoryDayDto(
    DateOnly Date,
    int Normal,
    int Watch,
    int Molting,
    int Alert,
    int Empty);

public record CrabStatusHistoryDayDto(
    DateOnly Date,
    int Normal,
    int Watch,
    int Molting,
    int Alert,
    int Empty);

/// <summary>Sửa dòng audit trạng thái hộp (lỡ ghi sai).</summary>
public record UpdateBoxStatusHistoryRequest(
    string? OldStatus,
    string? NewStatus,
    bool? OldIsOccupied,
    bool? NewIsOccupied,
    DateTime? ChangedAt,
    string? Reason);

/// <summary>
/// Live farming snapshot of a box: status + current crab + open allocation + molt counts.
/// </summary>
public record BoxFarmingStatusDto(
    Guid BoxId,
    string Code,
    string? Status,
    bool IsOccupied,
    Guid FarmingRowId,
    Guid FarmingAreaId,
    string? RowName,
    string? AreaName,
    Guid? CurrentCrabId,
    string? CurrentCrabTag,
    string? CurrentMoltingStage,
    decimal? CurrentWeightGram,
    bool? CurrentCrabAlive,
    Guid? OpenAllocationId,
    DateTime? AllocationStartedAt,
    int AllocationCount,
    int MoltingCount,
    DateTime? LastMoltAt,
    string? LastMoltResult);

/// <summary>Combined farming timeline entry for a box (allocation | molting | status).</summary>
public record BoxFarmingEventDto(
    string EventType,
    DateTime At,
    string Summary,
    Guid? CrabId,
    Guid? RelatedId);
