namespace CrabSenseBE.Application.DTOs.Dashboard;

public sealed record ProductionTodayFilter(string Category, Guid? CrabLotId = null, string? Search = null,
    string Status = "all", string? Source = null, string? Cause = null, Guid? VoucherId = null,
    int Page = 1, int PageSize = 10);

public sealed record ProductionTodaySummaryDto(int TotalCrabs, int LotCount, int BoxCount,
    int VoucherCount, int HarvestObservationCount, int PendingReconciliationCount, int UnknownCauseCount,
    int MissingWeightCount, decimal? TotalWeightKg, decimal? AverageWeightGram);

public sealed record StockingReviewDto(int Revision, string Status, int RegisteredCount, int BoxCount,
    decimal TotalInitialWeightGram, DateTime? ReviewedAt);

public sealed record ProductionTodayOption(Guid Id, string Code);

public sealed record ProductionTodayPageDto(Guid? FarmingAreaId, DateTime AsOfUtc,
    ProductionTodayFilter Filter, ProductionTodaySummaryDto Summary, int TotalCount,
    IReadOnlyList<ProductionEventDto> Items, IReadOnlyList<ProductionTodayOption> Lots,
    IReadOnlyList<ProductionTodayOption> Vouchers, IReadOnlyList<string> Sources, IReadOnlyList<string> Causes)
{
    public string? ScopeVersion { get; init; }
    public DateOnly Date => DateOnly.FromDateTime(AsOfUtc.AddHours(7));
    public string TimeZone => "Asia/Ho_Chi_Minh";
    public bool HasMore => Filter.Page * Filter.PageSize < TotalCount;
}
