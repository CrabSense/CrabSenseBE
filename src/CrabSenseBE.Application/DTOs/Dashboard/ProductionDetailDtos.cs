namespace CrabSenseBE.Application.DTOs.Dashboard;

public sealed record ProductionDetailFilter(
    string Range = "30d", DateOnly? Date = null, string Category = "all", string? Search = null,
    int Page = 1, int PageSize = 10);

public sealed record ProductionDetailPageDto(
    Guid? FarmingAreaId, DateTime AsOfUtc, DateOnly FromDate, DateOnly ToDate,
    ProductionDetailFilter Filter, ProductionSummaryDto Summary, int VoucherCount,
    int TotalCount, IReadOnlyList<ProductionEventDto> Items)
{
    public string? ScopeVersion { get; init; }
    public bool HasMore => Filter.Page * Filter.PageSize < TotalCount;
    public string TimeZone => "Asia/Ho_Chi_Minh";
}

public sealed record ProductionVoucherDto(Guid Id, string Code, DateTime CompletedAt, DateTime? ConfirmedAt);

public sealed record ProductionEventDto(
    string Category, Guid EventId, DateTime OccurredAt, Guid CrabId, string CrabCode, string? LotCode,
    Guid AreaId, string AreaCode, string? RowCode, Guid BoxId, string BoxCode)
{
    public string? Source { get; init; }
    public decimal? WeightGram { get; init; }
    public decimal? WeightBeforeGram { get; init; }
    public decimal? WeightAfterGram { get; init; }
    public DateTime? ConfirmedAt { get; init; }
    public string? Cause { get; init; }
    public ProductionVoucherDto? Voucher { get; init; }
    public DateTime? ReviewAgainstUtc { get; init; }
    public Guid? LotId { get; init; }
    public DateTime? RecordedAt { get; init; }
    public DateTime? MoltedAt { get; init; }
    public DateTime? EarlierMoltAt { get; init; }
    public DateTime? HarvestedAt { get; init; }
    public string? Grade { get; init; }
    public decimal? CarapaceLengthMm { get; init; }
    public decimal? CarapaceWidthMm { get; init; }
    public string? RecordedByName { get; init; }
    public string? ConfirmedByName { get; init; }
    public StockingReviewDto? StockingSummary { get; init; }
    public bool RequiresReview => ReviewAgainstUtc.HasValue;
    public int? TimeDifferenceSeconds => RequiresReview && MoltedAt.HasValue && HarvestedAt.HasValue
        ? (int)Math.Round((MoltedAt.Value - HarvestedAt.Value).TotalSeconds) : null;
}
