namespace CrabSenseBE.Application.DTOs.Reports;

/// <summary>
/// Bộ lọc cho báo cáo hiệu quả vận hành.
/// Lọc theo thời điểm thả cua và lô cua nhập.
/// </summary>
public record OperationalEfficiencyFilterDto
(
    DateTime? FromDate,
    DateTime? ToDate,
    Guid? CrabLotId = null,
    Guid? FarmingAreaId = null,
    bool FarmCalendar = false
);

/// <summary>
/// Báo cáo hiệu quả vận hành tổng hợp.
/// </summary>
public record OperationalEfficiencyDto
(
    int TotalCrabs,
    int AliveCrabs,          // Cua đang nuôi, chưa lột
    int MoltingCrabs,        // Cua đang trong giai đoạn lột
    int MoltedCrabs,         // Cua đã lột xong
    int HarvestedCrabs,
    int DeadCrabs,
    int UnclassifiedCrabs,

    decimal? SurvivalRate,    // Cua còn sống cuối kỳ hoặc đã thu hoạch / cohort × 100
    decimal? MoltingRate,     // Cua lột thành công trong kỳ / cohort × 100
    decimal? HarvestRate,     // Cua duy nhất thu hoạch trong kỳ / cohort × 100
    decimal? MortalityRate,   // Cua duy nhất chết trong kỳ / cohort × 100
    decimal? AliveRate,       // Tỷ lệ cua hiện còn sống; chỉ số bổ sung, không phải SurvivalRate

    decimal? HealthScore,    // Unavailable without verified assessment
    Guid? FarmingAreaId,
    string CohortBasis,
    int SurvivalCrabs = 0, // Tử số của SurvivalRate
    decimal? TotalHarvestWeightKg = null, // Tổng gram sự kiện thu hoạch / 1000
    decimal? MoltingAmongHarvestedRate = null,
    int PendingReconciliationCount = 0,
    int MissingWeightCount = 0
);
