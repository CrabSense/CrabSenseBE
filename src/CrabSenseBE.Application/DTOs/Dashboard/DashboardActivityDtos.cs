namespace CrabSenseBE.Application.DTOs.Dashboard;

public sealed record DashboardActivityPageDto(
    Guid? FarmingAreaId, string Category, IReadOnlyList<DashboardActivityDto> Items, string? NextCursor)
{
    public string Range { get; init; } = "all";
    public string? Search { get; init; }
    public string DataStatus => Items.Count == 0 ? "empty" : "ready";
    public DateTime AsOfUtc { get; init; }
    public string? ScopeVersion { get; init; }
}

public sealed record DashboardActivityDto(
    Guid Id, string Category, DateTime OccurredAt, IReadOnlyList<string> AreaCodes,
    IReadOnlyList<string> BoxCodes, string? CrabCode = null, string? LotCode = null,
    string? VoucherCode = null, int? CrabCount = null, decimal? WeightKg = null,
    string? CareType = null, string? DeviceCode = null, string? ConnectionStatus = null)
{
    public Guid? AreaId { get; init; }
    public Guid? BoxId { get; init; }
    public string? RowCode { get; init; }
    public Guid? CrabId { get; init; }
    public Guid? LotId { get; init; }
    public Guid? DeviceId { get; init; }
    public string? DeviceName { get; init; }
    public string? DeviceKind { get; init; }
    public string? PreviousStatus { get; init; }
    public string? ReasonCode { get; init; }
    public IReadOnlyList<string> CrabCodes { get; init; } = [];
}

public sealed record DashboardHarvestItemDto(
    string? CrabCode, string? LotCode, Guid BoxId, string BoxCode, decimal WeightGram);

public sealed record DashboardActivityDetailDto(
    Guid? FarmingAreaId, DashboardActivityDto Activity, DateTime AsOfUtc)
{
    public string? ScopeVersion { get; init; }
    public string? NavigationTarget => Activity.DeviceId.HasValue ? "devices" :
        Activity.BoxId.HasValue || Activity.Category == "harvest" && HarvestItems.Count > 0 ? "boxes" : null;
    public string? Source { get; init; }
    public string? ActorName { get; init; }
    public string? ConfirmedByName { get; init; }
    public DateTime? RecordedAt { get; init; }
    public DateTime? ConfirmedAt { get; init; }
    public DateTime? MortalityDate { get; init; }
    public string? Cause { get; init; }
    public decimal? WeightGram { get; init; }
    public decimal? WeightBeforeGram { get; init; }
    public decimal? WeightAfterGram { get; init; }
    public decimal? Quantity { get; init; }
    public string? Unit { get; init; }
    public IReadOnlyList<DashboardHarvestItemDto> HarvestItems { get; init; } = [];
    public IReadOnlyList<Guid> RelatedAlertIds { get; init; } = [];
    public string? ReasonCode { get; init; }
    public string DataStatus => ReasonCode == null ? "ready" : "partial";
}
