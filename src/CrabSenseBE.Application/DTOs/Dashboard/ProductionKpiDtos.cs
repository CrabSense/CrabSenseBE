namespace CrabSenseBE.Application.DTOs.Dashboard;

public sealed record ProductionKpisDto(
    Guid? FarmingAreaId, Guid? CrabLotId, string PeriodType, string TimeZone, DateTime AsOfUtc,
    ProductionKpiPeriodDto Current, ProductionKpiPeriodDto? Previous)
{
    public string? ScopeVersion { get; init; }
}

public sealed record ProductionKpiPeriodDto(
    DateTime? StartUtc, DateTime EndUtcExclusive, DateOnly? FromDate, DateOnly ToDate, bool IsPartial,
    int TotalCrabs, int SurvivalCrabs, int MoltedCrabs, int HarvestedCrabs, int DeadCrabs,
    int MissingCrabs, int MoltedBeforeHarvestCount, int PendingReconciliationCount, int MissingWeightCount,
    decimal? SurvivalRate, decimal? MoltingRate, decimal? HarvestRate, decimal? MortalityRate,
    decimal? TotalHarvestWeightKg, decimal? AverageHarvestWeightGram, decimal? MoltingAmongHarvestedRate);

public sealed record KpiDetailFilter(string Metric, string Period = "current", string Status = "all",
    string? Search = null, int Page = 1, int PageSize = 10);

public sealed record KpiDetailItemDto(Guid CrabId, string CrabCode, string? LotCode, Guid AreaId,
    string AreaCode, Guid BoxId, string BoxCode, string? RowCode, string Status, bool Included,
    DateTime? MoltedAt, DateTime? HarvestedAt, DateTime? DiedAt, decimal? WeightGram,
    ProductionVoucherDto? Voucher)
{
    public string? Source { get; init; }
    public decimal? WeightBeforeGram { get; init; }
    public decimal? WeightAfterGram { get; init; }
    public string? Cause { get; init; }
    public DateTime? ConfirmedAt { get; init; }
}

public sealed record KpiDetailPageDto(Guid? FarmingAreaId, Guid? CrabLotId, string PeriodType,
    DateTime AsOfUtc, KpiDetailFilter Filter, ProductionKpiPeriodDto Summary,
    int VoucherCount, int TotalCount, IReadOnlyList<KpiDetailItemDto> Items)
{
    public string? ScopeVersion { get; init; }
    public string TimeZone => "Asia/Ho_Chi_Minh";
    public bool HasMore => Filter.Page * Filter.PageSize < TotalCount;
}
