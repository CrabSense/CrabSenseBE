namespace CrabSenseBE.Application.DTOs.Dashboard;

public record DashboardOverviewDto(
    int? TotalBoxes,
    int? TotalCrabs,
    int? ActiveBoxes,
    int? OpenAlerts,
    double? IotOnlinePercentage,
    DateTime LastUpdated,
    DashboardKpiSummaryDto? KpiSummary  // KPI tổng quan
)
{
    // Only clients requesting partial results can receive unavailable sections.
    public IReadOnlyList<string> UnavailableSections { get; init; } = [];
    public int? MissingWeightCount { get; init; }
    public bool IsPartial => UnavailableSections.Count > 0 || MissingWeightCount > 0;
    public string DataStatus => IsPartial ? "partial" : "ready";
    public string? ReasonCode => UnavailableSections.Count > 0 ? "section_unavailable"
        : MissingWeightCount > 0 ? "missing_weight" : null;
    public IReadOnlyList<string> MissingFields => MissingWeightCount > 0 ? ["harvestWeightTodayKg"] : [];
    // This is the time of the summary, independent of the age of device readings.
    public DateTime AsOfUtc => LastUpdated;
    public Guid? FarmingAreaId { get; init; }
    public string? ScopeVersion { get; init; }
    public int? LivingCrabs { get; init; }
    public int? MoltedCrabs { get; init; }
    public int? UnmoltedCrabs => LivingCrabs - MoltedCrabs;
    public int? OccupiedBoxes { get; init; }
    public int? AvailableBoxes { get; init; }
    public int? UnavailableBoxes => TotalBoxes - OccupiedBoxes - AvailableBoxes;
    public double? OccupancyRate => TotalBoxes is > 0 && OccupiedBoxes is int n ? Math.Round(n * 100d / TotalBoxes.Value, 1) : null;
    public int? CriticalAlerts { get; init; }
    public int? AcknowledgeableAlerts { get; init; }
    public int? NewAlerts { get; init; }
    public int? AcknowledgedAlerts { get; init; }
    public int? InProgressAlerts { get; init; }
    public int? OperationalOpenAlerts { get; init; }
    public int? OperationalCriticalAlerts { get; init; }
    public int? UnverifiedSourceAlerts { get; init; }
    public IReadOnlyList<DashboardAlertGroupDto> AlertGroups { get; init; } = [];
    public MoltingReviewPageDto? MoltingReview { get; init; }
    public int? TotalDevices { get; init; }
    public int? OnlineDevices { get; init; }
    public int? OfflineDevices { get; init; }
    public int? MaintenanceDevices { get; init; }
    public int? ErrorDevices { get; init; }
    public int? UnknownDevices => TotalDevices - OnlineDevices - OfflineDevices - MaintenanceDevices - ErrorDevices;
    public int? StockedToday { get; init; }
    public int? StockedLotsToday { get; init; }
    public int? StockedBoxesToday { get; init; }
    public int? MoltedAtHarvestToday { get; init; }
    public int? MoltsToReviewToday { get; init; }
    public int? HarvestVouchersToday { get; init; }
    public int? UnknownCauseDeathsToday { get; init; }
    public int? MoltedToday { get; init; }
    public int? HarvestedToday { get; init; }
    public decimal? HarvestWeightTodayKg { get; init; }
    public int? DeathsToday { get; init; }
}

public sealed record ProductionTrendsDto(
    Guid? FarmingAreaId, string Range, string GroupBy, string TimeZone, DateOnly FromDate, DateOnly ToDate,
    DateTime AsOfUtc, ProductionSummaryDto Summary, IReadOnlyList<ProductionPointDto> Points)
{
    public string? ScopeVersion { get; init; }
}

public sealed record ProductionSummaryDto(
    int MoltedCount, int HarvestedCount, int DeathCount, decimal? HarvestWeightKg,
    decimal? AverageWeightGram, int HarvestDays, int MissingWeightCount);

public sealed record ProductionPointDto(
    DateOnly Date, int MoltedCount, int HarvestedCount, int DeathCount,
    decimal? HarvestWeightKg, int MissingWeightCount)
{
    public decimal? AverageWeightGram { get; init; }
    public int HarvestDays { get; init; }
}

public sealed record DashboardAreaStatusPageDto(
    DateTime AsOfUtc, int Page, int PageSize, int TotalCount, int ActiveAreas, int AreasWithAlerts,
    int RowsWithBoxes, int AvailableBoxes, int MaintenanceBoxes, int AreaOnlyOpenAlerts,
    int AreaOnlyDevices, int AreaOnlyOfflineDevices,
    DashboardAreaStatusItemDto? SelectedArea, IReadOnlyList<DashboardAreaStatusItemDto> Items)
{
    public Guid? FarmingAreaId { get; init; }
    public string? ScopeVersion { get; init; }
    public int AreaOnlyUnknownDevices { get; init; }
    public int AreaOnlyMaintenanceDevices { get; init; }
    public int AreaOnlyErrorDevices { get; init; }
    public int AreaOnlyCriticalAlerts { get; init; }
    public int AreaOnlyUnverifiedAlerts { get; init; }
    public int AreaOnlyOnlineDevices => AreaOnlyDevices - AreaOnlyOfflineDevices - AreaOnlyUnknownDevices
        - AreaOnlyErrorDevices - AreaOnlyMaintenanceDevices;
}

public sealed record DashboardAreaStatusDetailDto(
    Guid FarmingAreaId, DateTime AsOfUtc, DashboardAreaStatusItemDto Item,
    int AreaOnlyOpenAlerts, int AreaOnlyDevices, IReadOnlyList<string> AssignedManagers,
    IReadOnlyList<DashboardCardRowDto> MaintenanceBoxPreview,
    IReadOnlyList<DashboardCardRowDto> DeviceIssues, IReadOnlyList<DashboardAreaIncidentDto> AlertPreview)
{
    public string? ScopeVersion { get; init; }
    public string? AllAreasScopeVersion { get; init; }
}

public sealed record DashboardAreaIncidentDto(Guid Id, Guid AreaId, Guid? RowId, string Kind,
    string Severity, string Status, string? SourceLabel, DateTime LastOccurredAt, bool CanAcknowledge);

public sealed class DashboardAreaStatusItemDto
{
    public Guid AreaId { get; init; }
    public string AreaCode { get; init; } = "";
    public string AreaName { get; init; } = "";
    public Guid? RowId { get; init; }
    public string? RowCode { get; init; }
    public string? RowName { get; init; }
    public string Status { get; init; } = "";
    public bool IsActive { get; init; }
    public int RowCount { get; internal set; }
    public int RowsWithoutBoxes { get; internal set; }
    public string AttentionLevel { get; internal set; } = "unknown";
    public IReadOnlyList<string> AttentionReasons { get; internal set; } = [];
    public int TotalBoxes { get; internal set; }
    public int OccupiedBoxes { get; internal set; }
    public int AvailableBoxes { get; internal set; }
    public int MaintenanceBoxes { get; internal set; }
    public int OtherUnavailableBoxes => TotalBoxes - OccupiedBoxes - AvailableBoxes - MaintenanceBoxes;
    public double? OccupancyRate => TotalBoxes == 0 ? null : Math.Round(OccupiedBoxes * 100d / TotalBoxes, 1);
    public int LivingCrabs { get; internal set; }
    public int MoltedCrabs { get; internal set; }
    public int UnmoltedCrabs => LivingCrabs - MoltedCrabs;
    public int PendingMoltingReviews { get; internal set; }
    public int UrgentMoltingReviews { get; internal set; }
    public int OpenAlerts { get; internal set; }
    public int OperationalOpenAlerts => OpenAlerts;
    public int AcknowledgedAlerts { get; internal set; }
    public int InProgressAlerts { get; internal set; }
    public int AcknowledgeableAlerts { get; internal set; }
    public int CriticalAlerts { get; internal set; }
    public int UnverifiedSourceAlerts { get; internal set; }
    public int TotalDevices { get; internal set; }
    public int OnlineDevices { get; internal set; }
    public int OfflineDevices { get; internal set; }
    public int MaintenanceDevices { get; internal set; }
    public int ErrorDevices { get; internal set; }
    public int UnknownDevices => TotalDevices - OnlineDevices - OfflineDevices - MaintenanceDevices - ErrorDevices;
}

public sealed record MoltingReviewPageDto(
    int PendingCount, int UrgentCount, int ExpiredTodayCount, int UnverifiedCount,
    int ReviewWindowMinutes, int UrgentThresholdMinutes, bool HasDetectionData,
    DateTime AsOfUtc, int Page, int PageSize, bool HasMore, IReadOnlyList<MoltingReviewItemDto> Items)
{
    public int ReviewedTodayCount { get; init; }
    public string Filter { get; init; } = "pending";
    public int TotalCount { get; init; }
    public Guid? RowId { get; init; }
    public string? RowCode { get; init; }
    public Guid? FarmingAreaId { get; init; }
    public string? ScopeVersion { get; init; }
}

public sealed record MoltingReviewItemDto(
    Guid AlertId, Guid? CrabId, string? CrabCode, Guid? BoxId, string? BoxCode,
    Guid? RowId, string? RowCode, Guid AreaId, string AreaCode, DateTime FirstDetectedAt,
    DateTime LastOccurredAt, int OccurrenceCount, DateTime ReviewExpiresAt, string ReviewStatus,
    int? TierNumber, int? ColumnNumber, DateTime? AllocatedAt)
{
    public DateTime? ResolvedAt { get; init; }
    public string? ConfirmedCondition { get; init; }
    public bool CanViewCrab { get; init; }
    public bool RequiresVerification { get; init; }
}

public sealed record MoltingReviewDetailDto(
    MoltingReviewItemDto Item, IReadOnlyList<string> Managers, string? ReviewedBy,
    DateTime AsOfUtc, int UrgentThresholdMinutes, Guid? FarmingAreaId, string ScopeVersion);

public sealed record DashboardAlertGroupDto(
    Guid? AreaId, string Kind, string Severity, int Count, int MasterCount, int SlaveCount,
    IReadOnlyList<DashboardAlertItemDto> Items)
{
    public int AcknowledgedCount { get; init; }
    public int InProgressCount { get; init; }
    public int AcknowledgeableCount { get; init; }
    public int UpstreamOfflineCount { get; init; }
}

public sealed record DashboardAlertItemDto(
    Guid Id, string? IncidentType, string Status, string Severity, string? SourceLabel,
    DateTime? LastSeenAt, DateTime CreatedAt, DateTime LastOccurredAt, int OccurrenceCount,
    bool CanAcknowledge)
{
    public Guid? FarmingAreaId { get; init; }
    public DateTime? AcknowledgedAt { get; init; }
    public DateTime? ProcessingStartedAt { get; init; }
    public Alert.AlertSourceInfo? Source { get; init; }
}

public sealed record DeviceCountsDto(int TotalDevices, int OnlineDevices, int OfflineDevices,
    int MaintenanceDevices, int ErrorDevices, int UnknownDevices)
{
    public double? IotOnlinePercentage => TotalDevices == 0 ? null : Math.Round(OnlineDevices * 100d / TotalDevices, 1);
}

public sealed class DashboardCardFilters
{
    public Guid? ItemId { get; init; }
    public Guid? CrabLotId { get; init; }
    public string? Condition { get; init; }
    public string? Reason { get; init; }
    public int PageSize { get; init; } = 25;
    public Guid? RowId { get; init; }
    public string? Search { get; init; }
    public string? Sort { get; init; }
}

public sealed record DashboardRowOptionDto(Guid Id, Guid AreaId, string Code, string Name);

public sealed record DashboardCardPageDto(
    IReadOnlyList<DashboardCardRowDto> Items, int Page, bool HasMore, DateTime AsOfUtc)
{
    public Guid? FarmingAreaId { get; init; }
    public string? ScopeVersion { get; init; }
    public DeviceCountsDto? DeviceTotals { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public IReadOnlyDictionary<string, int>? StateCounts { get; init; }
    public IReadOnlyList<DashboardRowOptionDto>? RowOptions { get; init; }
    public IReadOnlyList<InventoryLotDto>? LotOptions { get; init; }
    public IReadOnlyDictionary<string, int>? ReasonCounts { get; init; }
}

public sealed record InventoryLotDto(Guid Id, string Code);
public sealed record InventoryCrabDto(Guid Id, string Code, string? LotCode, DateTime StockedAt,
    decimal? InitialWeightGram, decimal? WeightGram, string Status, string Condition, bool Molted);
public sealed record InventoryAssignmentDto(string BoxCode, string CrabCode, DateTime StartTime, DateTime? EndTime);
public sealed record InventoryDetailDto(Guid? FarmingAreaId, string ScopeVersion, DateTime AsOfUtc,
    DashboardCardRowDto Item, IReadOnlyList<InventoryAssignmentDto> History, bool HasMoreHistory);

public sealed class DashboardCardRowDto
{
    public int? BoxAlertCount { get; set; }
    public Guid? BoxId { get; init; }
    public int? BoxCapacity { get; init; }
    public InventoryCrabDto? CurrentCrab { get; set; }
    public string? ReviewReason { get; set; }
    public string? DeviceName { get; init; }
    public string? DeviceKind { get; init; }
    public DateTime? CameraProbedAt { get; init; }
    public string? ReasonCode { get; init; }
    internal Guid EventId { get; init; }
    internal Guid? EventBoxId { get; init; }
    internal string? EventSource { get; init; }
    internal CrabSenseBE.Domain.Enums.MortalityCause? DeathCause { get; init; }
    public Guid? RowId { get; init; }
    public string? RowCode { get; init; }
    public string? RowName { get; init; }
    public int? TierNumber { get; init; }
    public int? ColumnNumber { get; init; }
    public Guid Id { get; init; }
    public string Code { get; init; } = "";
    public Guid AreaId { get; init; }
    public string? BoxCode { get; init; }
    public string? LotCode { get; set; }
    public Guid? LotId { get; init; }
    public string? State { get; init; }
    public DateTime? OccurredAt { get; init; }
    public decimal? WeightGram { get; init; }
}

public record DashboardMetricsDto(
    int? Score,
    string StatusLevel,
    string StatusLabel,
    double? DeltaVsYesterday,
    DateTime LastAiUpdated,
    int? WaterQualityScore,
    int? CrabHealthScore,
    int? DeviceStatusScore,
    string Explanation
);

public record AiRecommendationDto(
    string Id,
    string Type,
    string Title,
    string Description,
    string TargetBoxOrArea,
    int? ConfidencePercentage,
    string Priority,
    string Reason,
    string OptimalTimeframe,
    string ExpectedImpact,
    bool HasActiveRecommendation
);

public record OperationTaskDto(
    string Id,
    string Title,
    string Target,
    DateTime Deadline,
    string Priority,
    bool IsCompleted
);

public record RecentActivityDto(
    string Id,
    string Title,
    string Description,
    string Type,
    DateTime Timestamp
);

/// <summary>KPI tóm tắt cho dashboard.</summary>
public record DashboardKpiSummaryDto(
    decimal? SurvivalRate,
    decimal? MoltingRate,
    decimal? HarvestRate,
    decimal? MortalityRate,
    decimal? TotalHarvestWeightKg,
    decimal FrozenInventoryWeightKg,
    decimal? MoltingAmongHarvestedRate
);
