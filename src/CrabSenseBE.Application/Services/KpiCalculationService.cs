using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public sealed record KpiCalculationResult(
    DashboardKpiSummaryDto Summary,
    int TotalCrabs,
    int AliveCrabs,
    int DeadCrabs,
    int HarvestedCrabs,
    int MoltingCrabs,
    int MoltedCrabs,
    int SurvivalCrabs,
    int MissingCrabs,
    IReadOnlyList<CrabHarvestHistory> HarvestRecords,
    IReadOnlyList<MoltingRecord> MoltingRecords,
    IReadOnlyList<KpiDailyCalculation> Trend,
    int PendingReconciliationCount = 0, int MissingWeightCount = 0);

public sealed record KpiDailyCalculation(
    DateTime Date,
    int TotalCrabs,
    int AliveCrabs,
    int DeadCrabs,
    int HarvestedCrabs,
    int MoltedCrabs,
    int SurvivalCrabs,
    int MissingCrabs,
    decimal? HarvestWeightKg,
    decimal? SurvivalRate,
    decimal? MortalityRate,
    decimal? HarvestRate,
    decimal? MoltingRate,
    decimal? MoltingAmongHarvestedRate);

public sealed class KpiCalculationService
{
    private readonly IUnitOfWork _uow;

    public KpiCalculationService(IUnitOfWork uow) => _uow = uow;

    public async Task<KpiCalculationResult> CalculateAsync(
        HashSet<Guid>? areaIds,
        DateTime? periodStartUtc,
        DateTime? periodEndUtc,
        Guid? crabLotId,
        CancellationToken ct,
        bool includeFrozenInventory = false, bool farmCalendar = false, bool summaryOnly = false)
    {
        // Mốc chặn sự kiện tương lai; kỳ kết thúc trước hiện tại dùng chính thời điểm cuối kỳ.
        var nowUtc = DateTime.UtcNow;
        if (periodStartUtc.HasValue != periodEndUtc.HasValue
            || (periodStartUtc.HasValue
                && (periodEndUtc <= periodStartUtc || periodStartUtc >= nowUtc)))
        {
            throw AppException.BadRequest("Khoảng thời gian KPI không hợp lệ.");
        }

        var asOfUtc = periodEndUtc is DateTime selectedEnd && selectedEnd < nowUtc
            ? selectedEnd
            : nowUtc;
        var effectivePeriodEndUtc = asOfUtc;

        if (farmCalendar && areaIds != null && !includeFrozenInventory)
            return await new DashboardProductionKpis(_uow, areaIds, nowUtc)
                .ReportAsync(crabLotId, periodStartUtc, asOfUtc, ct, summaryOnly);

        // Chỉ lấy lô được liên kết với khu người dùng được phép xem.
        HashSet<Guid>? lotIds = null;
        if (areaIds is not null)
        {
            lotIds = (await _uow.CrabLotAreas.FindAsync(link => areaIds.Contains(link.FarmingAreaId), ct))
                .Select(link => link.CrabLotId)
                .ToHashSet();
        }
        if (crabLotId is Guid selectedLotId)
        {
            var lotExists = await _uow.CrabLots.GetByIdAsync(selectedLotId, ct);
            if (lotExists is null || (lotIds is not null && !lotIds.Contains(selectedLotId)))
                throw AppException.NotFound("CrabLot");
            lotIds = new HashSet<Guid> { selectedLotId };
        }

        // Tập cua duy nhất sau khi lọc theo khu, lô và mốc dữ liệu.
        var crabQuery = _uow.Crabs.Query().AsNoTracking().Where(crab => crab.StockedAt < asOfUtc);
        if (lotIds is not null)
            crabQuery = crabQuery.Where(crab => lotIds.Contains(crab.CrabLotId));
        var crabs = (await crabQuery.ReadListAsync(ct))
            .GroupBy(crab => crab.Id)
            .Select(group => group.First())
            .ToList();
        var crabIds = crabs.Select(crab => crab.Id).ToHashSet();

        // Lịch sử cho phép dựng lại trạng thái cua tại đầu kỳ và cuối kỳ.
        var historyQuery = _uow.CrabStatusHistories.Query().AsNoTracking()
            .Where(h => crabIds.Contains(h.CrabId));
        // StatusAt uses the last transition before the window and, if there
        // was no earlier transition, the old status of the first later one.
        var inWindow = historyQuery.Where(h => h.ChangedAt < asOfUtc);
        if (periodStartUtc is DateTime start)
            inWindow = inWindow.Where(h => h.ChangedAt >= start);
        var changes = await inWindow.ReadListAsync(ct);
        if (periodStartUtc is DateTime before)
            changes.AddRange(await historyQuery.Where(h => h.ChangedAt < before)
                .GroupBy(h => h.CrabId)
                .Select(g => g.OrderByDescending(h => h.ChangedAt).ThenByDescending(h => h.Id).First())
                .ReadListAsync(ct));
        var missingHistory = crabIds.Except(changes.Select(h => h.CrabId)).ToArray();
        if (missingHistory.Length > 0)
            changes.AddRange(await historyQuery.Where(h => missingHistory.Contains(h.CrabId) && h.ChangedAt >= asOfUtc)
                .GroupBy(h => h.CrabId)
                .Select(g => g.OrderBy(h => h.ChangedAt).ThenBy(h => h.Id).First())
                .ReadListAsync(ct));
        var statusHistory = changes
            .GroupBy(history => history.CrabId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(history => history.ChangedAt)
                    .ThenBy(history => history.Id)
                    .ToList());

        CrabStatus StatusAt(Crab crab, DateTime instantUtc)
        {
            if (!statusHistory.TryGetValue(crab.Id, out var history))
                return CrabStatus.Alive;

            var previous = history
                .Where(item => item.ChangedAt < instantUtc)
                .LastOrDefault();
            if (previous is not null)
                return previous.NewStatus;

            return history.FirstOrDefault(item => item.ChangedAt >= instantUtc)?.OldStatus
                ?? CrabStatus.Alive;
        }

        // Mẫu số: cua sống đầu kỳ cộng cua còn sống lúc được thả trong kỳ.
        var ranged = periodStartUtc.HasValue;
        var cohort = ranged
            ? crabs.Where(crab =>
                crab.StockedAt < effectivePeriodEndUtc
                && (crab.StockedAt < periodStartUtc!.Value
                    ? IsLiving(StatusAt(crab, periodStartUtc.Value))
                    : IsLiving(StatusAt(crab, crab.StockedAt))))
                .ToList()
            : crabs;
        var cohortIds = cohort.Select(crab => crab.Id).ToHashSet();
        var denominator = cohort.Count;

        // Tử số chết: cua duy nhất có bản ghi tử vong trong kỳ, hoặc toàn lịch sử.
        var allDeathRecords = await _uow.CrabMortalityRecords.Query().AsNoTracking()
            .Where(d => crabIds.Contains(d.CrabId) && d.MortalityDate <= asOfUtc)
            .ReadListAsync(ct);
        var deathIds = allDeathRecords
            .Where(record => cohortIds.Contains(record.CrabId)
                && IsInPeriod(record.MortalityDate, periodStartUtc, periodEndUtc, asOfUtc))
            .Select(record => record.CrabId)
            .ToHashSet();

        // Chỉ ghi nhận lột thành công và chưa bị hủy.
        var allMoltingRecords = await _uow.MoltingRecords.Query().AsNoTracking()
            .Where(m => crabIds.Contains(m.CrabId) && (m.CompletedAt ?? m.MoltTime) <= asOfUtc)
            .ReadListAsync(ct);
        var successfulMoltsByCrab = allMoltingRecords
            .Where(record => cohortIds.Contains(record.CrabId)
                && !record.IsVoided
                && string.Equals(record.Result, "success", StringComparison.OrdinalIgnoreCase)
                && IsInPeriod(record.CompletedAt ?? record.MoltTime, null, periodEndUtc, asOfUtc))
            .GroupBy(record => record.CrabId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(record => record.CompletedAt ?? record.MoltTime).ToList());
        var moltingEvents = allMoltingRecords
            .Where(record => cohortIds.Contains(record.CrabId)
                && !record.IsVoided
                && string.Equals(record.Result, "success", StringComparison.OrdinalIgnoreCase)
                && IsInPeriod(
                    record.CompletedAt ?? record.MoltTime,
                    periodStartUtc,
                    periodEndUtc,
                    asOfUtc))
            .ToList();
        var moltIds = successfulMoltsByCrab
            .Where(pair => pair.Value.Any(moltAt =>
                periodStartUtc is null || moltAt >= periodStartUtc.Value))
            .Select(pair => pair.Key)
            .ToHashSet();

        // Tử số thu hoạch và khối lượng dùng cùng các bản ghi cua thu hoạch trong cohort.
        var allHarvestHistory = await _uow.CrabHarvestHistories.Query().AsNoTracking()
            .Where(h => crabIds.Contains(h.CrabId) && h.HarvestedAt <= asOfUtc)
            .ReadListAsync(ct);
        var harvestRecords = allHarvestHistory
            .Where(record => cohortIds.Contains(record.CrabId)
                && IsInPeriod(record.HarvestedAt, periodStartUtc, periodEndUtc, asOfUtc))
            .ToList();
        var harvestIds = harvestRecords.Select(record => record.CrabId).ToHashSet();

        // Cua sống dùng để hiển thị số lượng; tỷ lệ sống còn bao gồm cả cua đã thu hoạch.
        var aliveCount = cohort.Count(crab =>
            IsLiving(ranged ? StatusAt(crab, effectivePeriodEndUtc) : crab.Status));
        var missingCount = cohort.Count(crab =>
            (ranged ? StatusAt(crab, effectivePeriodEndUtc) : crab.Status)
            == CrabStatus.Missing);
        var survivalCount = ranged
            ? cohort.Count(crab =>
                IsLiving(StatusAt(crab, effectivePeriodEndUtc)) || harvestIds.Contains(crab.Id))
            : cohort.Count(crab => IsLiving(crab.Status) || harvestIds.Contains(crab.Id));

        // Tỷ lệ lột-trước-thu-hoạch tính cua có ít nhất một lần lột trước/sát thời điểm thu hoạch.
        var moltedAndHarvested = harvestRecords
            .Where(harvest => successfulMoltsByCrab.TryGetValue(harvest.CrabId, out var moltTimes)
                && moltTimes.Any(moltAt => moltAt <= harvest.HarvestedAt))
            .Select(harvest => harvest.CrabId)
            .Distinct()
            .Count();

        decimal? Rate(int numerator, int divisor) =>
            divisor == 0 ? null : decimal.Round(numerator * 100m / divisor, 2);

        var summary = new DashboardKpiSummaryDto(
            SurvivalRate: Rate(survivalCount, denominator),
            MoltingRate: Rate(moltIds.Count, denominator),
            HarvestRate: Rate(harvestIds.Count, denominator),
            MortalityRate: Rate(deathIds.Count, denominator),
            TotalHarvestWeightKg: harvestRecords.Sum(record => record.WeightGram ?? 0m) / 1000m,
            FrozenInventoryWeightKg: includeFrozenInventory
                ? await GetFrozenInventoryWeightAsync(areaIds, ct)
                : 0m,
            MoltingAmongHarvestedRate: Rate(moltedAndHarvested, harvestIds.Count));

        var endStatus = cohort.ToDictionary(
            crab => crab.Id,
            crab => ranged ? StatusAt(crab, effectivePeriodEndUtc) : crab.Status);
        var currentMoltingCount = cohort.Count(crab =>
            endStatus[crab.Id] == CrabStatus.Molting);
        var trend = BuildTrend(
            crabs,
            statusHistory,
            allDeathRecords,
            allMoltingRecords,
            allHarvestHistory,
            periodStartUtc,
            periodEndUtc,
            asOfUtc, new ReportCalendar(farmCalendar));

        return new KpiCalculationResult(
            summary,
            denominator,
            aliveCount,
            deathIds.Count,
            harvestIds.Count,
            currentMoltingCount,
            moltIds.Count,
            survivalCount,
            missingCount,
            harvestRecords,
            moltingEvents,
            trend);
    }

    private async Task<decimal> GetFrozenInventoryWeightAsync(
        HashSet<Guid>? areaIds,
        CancellationToken ct)
    {
        // Snapshot hiện tại; không lọc theo ngày hoặc lô cua nhập.
        var businessDate = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);
        var frozenLots = await _uow.FrozenLots.GetAllAsync(ct);
        return frozenLots
            .Where(lot => FrozenLotExpiry.CountsAsCurrentStock(lot, businessDate))
            .Where(lot => areaIds is null
                || (lot.FarmingAreaId is Guid areaId && areaIds.Contains(areaId)))
            .Sum(lot => lot.WeightKg);
    }

    private static bool IsLiving(CrabStatus status) =>
        status is CrabStatus.Alive or CrabStatus.Molting or CrabStatus.Quarantined;

    private static bool IsInPeriod(
        DateTime eventAtUtc,
        DateTime? periodStartUtc,
        DateTime? periodEndUtc,
        DateTime asOfUtc) =>
        eventAtUtc <= asOfUtc
        && (periodStartUtc is null || eventAtUtc >= periodStartUtc.Value)
        && (periodEndUtc is null || eventAtUtc < periodEndUtc.Value);

    private static IReadOnlyList<KpiDailyCalculation> BuildTrend(
        IReadOnlyList<Crab> crabs,
        IReadOnlyDictionary<Guid, List<CrabStatusHistory>> statusHistory,
        IReadOnlyList<CrabMortalityRecord> deathRecords,
        IReadOnlyList<MoltingRecord> moltingRecords,
        IReadOnlyList<CrabHarvestHistory> harvestHistory,
        DateTime? periodStartUtc,
        DateTime? periodEndUtc,
        DateTime asOfUtc, ReportCalendar calendar)
    {
        CrabStatus StatusAt(Crab crab, DateTime instantUtc)
        {
            if (!statusHistory.TryGetValue(crab.Id, out var history))
                return CrabStatus.Alive;

            var previous = history
                .Where(item => item.ChangedAt < instantUtc)
                .LastOrDefault();
            if (previous is not null)
                return previous.NewStatus;

            return history.FirstOrDefault(item => item.ChangedAt >= instantUtc)?.OldStatus
                ?? CrabStatus.Alive;
        }

        var dates = crabs.Select(crab => calendar.Day(crab.StockedAt))
            .Concat(deathRecords.Select(record => calendar.Day(record.MortalityDate)))
            .Concat(moltingRecords.Select(record =>
                calendar.Day(record.CompletedAt ?? record.MoltTime)))
            .Concat(harvestHistory.Select(record => calendar.Day(record.HarvestedAt)))
            .Where(date => date <= calendar.Day(asOfUtc)
                && (periodStartUtc is null || date >= calendar.Day(periodStartUtc.Value))
                && (periodEndUtc is null || date < calendar.Day(periodEndUtc.Value)))
            .Distinct()
            .OrderBy(date => date)
            .ToList();
        var successfulMoltTimesByCrab = moltingRecords
            .Where(record => !record.IsVoided
                && string.Equals(
                    record.Result,
                    "success",
                    StringComparison.OrdinalIgnoreCase))
            .GroupBy(record => record.CrabId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(record => record.CompletedAt ?? record.MoltTime)
                    .ToList());

        var result = new List<KpiDailyCalculation>(dates.Count);
        foreach (var date in dates)
        {
            // Mỗi điểm xu hướng dùng chính công thức cohort, tính riêng cho ngày đó.
            var dayStart = calendar.Start(date);
            var dayEnd = dayStart.AddDays(1);
            if (periodStartUtc is DateTime selectedStart && selectedStart > dayStart)
                dayStart = selectedStart;
            if (periodEndUtc is DateTime selectedEnd && selectedEnd < dayEnd)
                dayEnd = selectedEnd;
            if (asOfUtc < dayEnd)
                dayEnd = asOfUtc;
            if (dayStart >= dayEnd)
                continue;

            var cohort = crabs.Where(crab =>
                crab.StockedAt < dayEnd
                && (crab.StockedAt < dayStart
                    ? IsLiving(StatusAt(crab, dayStart))
                    : IsLiving(StatusAt(crab, crab.StockedAt))))
                .ToList();
            var cohortIds = cohort.Select(crab => crab.Id).ToHashSet();
            var dayDeaths = deathRecords
                .Where(record => cohortIds.Contains(record.CrabId)
                    && record.MortalityDate >= dayStart
                    && record.MortalityDate < dayEnd)
                .Select(record => record.CrabId)
                .ToHashSet();
            var dayHarvests = harvestHistory
                .Where(record => cohortIds.Contains(record.CrabId)
                    && record.HarvestedAt >= dayStart
                    && record.HarvestedAt < dayEnd)
                .ToList();
            var dayHarvestIds = dayHarvests.Select(record => record.CrabId).ToHashSet();
            var dayMolts = moltingRecords
                .Where(record => cohortIds.Contains(record.CrabId)
                    && !record.IsVoided
                    && string.Equals(record.Result, "success", StringComparison.OrdinalIgnoreCase)
                    && (record.CompletedAt ?? record.MoltTime) >= dayStart
                    && (record.CompletedAt ?? record.MoltTime) < dayEnd)
                .Select(record => record.CrabId)
                .ToHashSet();
            // Tử số lột-trước-thu-hoạch gồm cua thu hoạch trong ngày đã lột thành công trước đó.
            var dayMoltedAndHarvested = dayHarvests
                .Where(harvest =>
                    successfulMoltTimesByCrab.TryGetValue(
                        harvest.CrabId,
                        out var moltTimes)
                    && moltTimes.Any(moltAt => moltAt <= harvest.HarvestedAt))
                .Select(harvest => harvest.CrabId)
                .Distinct()
                .Count();
            var alive = cohort.Count(crab => IsLiving(StatusAt(crab, dayEnd)));
            var missing = cohort.Count(crab => StatusAt(crab, dayEnd) == CrabStatus.Missing);
            var survivors = cohort.Count(crab =>
                IsLiving(StatusAt(crab, dayEnd)) || dayHarvestIds.Contains(crab.Id));

            decimal? Rate(int numerator, int denominator) =>
                denominator == 0 ? null : decimal.Round(numerator * 100m / denominator, 2);

            result.Add(new KpiDailyCalculation(
                date,
                cohort.Count,
                alive,
                dayDeaths.Count,
                dayHarvestIds.Count,
                dayMolts.Count,
                survivors,
                missing,
                dayHarvests.Sum(record => record.WeightGram ?? 0m) / 1000m,
                Rate(survivors, cohort.Count),
                Rate(dayDeaths.Count, cohort.Count),
                Rate(dayHarvestIds.Count, cohort.Count),
                Rate(dayMolts.Count, cohort.Count),
                Rate(dayMoltedAndHarvested, dayHarvestIds.Count)));
        }

        return result;
    }
}
