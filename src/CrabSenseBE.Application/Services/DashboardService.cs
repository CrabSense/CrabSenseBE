using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public class DashboardService : IDashboardService
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;
    private readonly KpiCalculationService _kpi;

    public DashboardService(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
        _kpi = new KpiCalculationService(uow);
    }

    public async Task<ApiResponse<DashboardOverviewDto>> GetOverviewAsync(
        Guid? farmingAreaId = null,
        DateTimeOffset? periodStartUtc = null,
        DateTimeOffset? periodEndUtc = null,
        Guid? crabLotId = null,
        CancellationToken ct = default)
    {
        if (periodStartUtc.HasValue != periodEndUtc.HasValue
            || (periodStartUtc.HasValue
                && (periodEndUtc <= periodStartUtc
                    || periodStartUtc >= DateTimeOffset.UtcNow))
            || crabLotId == Guid.Empty)
        {
            throw AppException.BadRequest(
                "Tham số lô cua hoặc khoảng thời gian KPI không hợp lệ.");
        }

        var scope = await ResolveScopeAsync(farmingAreaId, ct);
        var boxes = scope.Boxes;
        var crabs = (await _uow.Crabs.GetAllAsync(ct))
            .Where(c => c.BoxId is Guid bid && scope.BoxIds.Contains(bid))
            .ToList();
        var alerts = await FilterAlertsAsync(scope, ct);
        var devices = scope.Devices;

        var totalBoxes = boxes.Count;
        var activeBoxes = boxes.Count(b =>
            string.Equals(b.Status, BoxStatuses.Active, StringComparison.OrdinalIgnoreCase)
            || string.Equals(b.Status, BoxStatuses.Molting, StringComparison.OrdinalIgnoreCase)
            || b.IsOccupied);
        var totalCrabs = crabs.Count;
        var openAlerts = alerts.Count;
        var online = devices.Count(d => d.Status == DeviceStatus.Online);
        var iotPct = devices.Count == 0 ? 0 : Math.Round(online * 100.0 / devices.Count, 1);
        // ============================================================
        // MỚI: TÍNH KPI SUMMARY
        // ============================================================
        var kpiSummary = (await _kpi.CalculateAsync(
            scope.AreaIds,
            periodStartUtc?.UtcDateTime,
            periodEndUtc?.UtcDateTime,
            crabLotId,
            ct,
            includeFrozenInventory: true)).Summary;

        return ApiResponse<DashboardOverviewDto>.Ok(new DashboardOverviewDto(
            totalBoxes,
            totalCrabs,
            activeBoxes,
            openAlerts,
            iotPct,
            DateTime.UtcNow,
            kpiSummary));
    }

    public async Task<ApiResponse<DashboardMetricsDto>> GetMetricsAsync(
        Guid? farmingAreaId = null, CancellationToken ct = default)
    {
        var scope = await ResolveScopeAsync(farmingAreaId, ct);
        var devices = scope.Devices;
        var boxes = scope.Boxes;
        var sensors = scope.Sensors;
        var activeAlerts = await FilterAlertsAsync(scope, ct);

        int? deviceScore = devices.Count == 0
            ? null
            : (int)Math.Round(devices.Count(d => d.Status == DeviceStatus.Online) * 100.0 / devices.Count);

        var occupied = boxes.Count(b => b.IsOccupied
            || !string.Equals(b.Status, BoxStatuses.Empty, StringComparison.OrdinalIgnoreCase));
        var healthyBoxes = boxes.Count(b =>
            string.Equals(b.Status, BoxStatuses.Active, StringComparison.OrdinalIgnoreCase)
            || string.Equals(b.Status, BoxStatuses.Molting, StringComparison.OrdinalIgnoreCase));
        int? crabScore = occupied == 0
            ? null
            : (int)Math.Round(healthyBoxes * 100.0 / Math.Max(occupied, 1));

        var quarantine = boxes.Count(b =>
            string.Equals(b.Status, BoxStatuses.Quarantine, StringComparison.OrdinalIgnoreCase));
        if (crabScore.HasValue)
            crabScore = Math.Clamp(crabScore.Value - quarantine * 5
                - activeAlerts.Count(a => a.Severity == AlertSeverity.Critical) * 8, 0, 100);

        var activeSensors = sensors.Count(s => s.IsActive);
        var staleCutoff = DateTime.UtcNow.AddHours(-2);
        var freshSensors = sensors.Count(s => s.IsActive && s.LastSeenAt != null && s.LastSeenAt > staleCutoff);
        int? waterScore = activeSensors == 0
            ? null
            : (int)Math.Round(freshSensors * 100.0 / activeSensors);
        if (waterScore.HasValue)
            waterScore = Math.Clamp(waterScore.Value
                - activeAlerts.Count(a => a.Severity >= AlertSeverity.Warning) * 4, 0, 100);

        var components = new[] { waterScore, crabScore, deviceScore }
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .ToArray();
        int? score = components.Length == 0
            ? null
            : Math.Clamp((int)Math.Round(components.Average()), 0, 100);

        var (level, label) = score switch
        {
            >= 85 => ("excellent", "Excellent"),
            >= 70 => ("good", "Good"),
            >= 50 => ("warning", "Warning"),
            not null => ("danger", "Critical"),
            _ => ("no_data", "No data")
        };

        var areaLabel = farmingAreaId.HasValue ? "khu đang chọn" : "trang trại";
        var explanation = score is null
            ? $"Chưa có dữ liệu thiết bị, cảm biến hoặc cua cho {areaLabel}."
            : activeAlerts.Count > 0
            ? $"Có {activeAlerts.Count} cảnh báo đang mở trên {areaLabel}; điểm thiết bị {deviceScore}%, nước {waterScore}%, cua {crabScore}%."
            : $"Điểm theo dõi vận hành {areaLabel}: độ phủ sensor mới {waterScore}%, cua {crabScore}%, thiết bị {deviceScore}%. Không thay thế kết quả đo chất lượng nước.";

        return ApiResponse<DashboardMetricsDto>.Ok(new DashboardMetricsDto(
            score,
            level,
            label,
            DeltaVsYesterday: null,
            DateTime.UtcNow,
            waterScore,
            crabScore,
            deviceScore,
            explanation));
    }

    public async Task<ApiResponse<List<AiRecommendationDto>>> GetRecommendationsAsync(
        Guid? farmingAreaId = null, CancellationToken ct = default)
    {
        var list = new List<AiRecommendationDto>();
        var scope = await ResolveScopeAsync(farmingAreaId, ct);
        var boxes = scope.Boxes;
        var alerts = await FilterAlertsAsync(scope, ct);

        foreach (var box in boxes.Where(b =>
                     string.Equals(b.Status, BoxStatuses.Molting, StringComparison.OrdinalIgnoreCase)).Take(5))
        {
            list.Add(new AiRecommendationDto(
                Id: box.Id.ToString(),
                Type: "harvest",
                Title: $"Thu hoạch box {box.Code}",
                Description: $"Box {box.Code} đang ở trạng thái lột — nên kiểm tra cửa sổ softshell và thu hoạch khi đạt.",
                TargetBoxOrArea: box.Code,
                ConfidencePercentage: null,
                Priority: "high",
                Reason: "Box status = molting",
                OptimalTimeframe: "Trong 6 giờ",
                ExpectedImpact: "Tăng tỷ lệ cua lột loại A",
                HasActiveRecommendation: true));
        }

        foreach (var alert in alerts.Where(a => a.Severity >= AlertSeverity.Warning).Take(3))
        {
            list.Add(new AiRecommendationDto(
                Id: alert.Id.ToString(),
                Type: alert.Severity == AlertSeverity.Critical ? "waterTreatment" : "inspect",
                Title: alert.Severity == AlertSeverity.Critical ? "Xử lý cảnh báo nghiêm trọng" : "Kiểm tra cảnh báo",
                Description: string.IsNullOrWhiteSpace(alert.Message)
                    ? "Cần kiểm tra thông số môi trường / thiết bị."
                    : alert.Message,
                TargetBoxOrArea: farmingAreaId.HasValue ? "Khu đang chọn" : "Trang trại",
                ConfidencePercentage: null,
                Priority: alert.Severity == AlertSeverity.Critical ? "high" : "medium",
                Reason: $"Cảnh báo {alert.Severity}",
                OptimalTimeframe: "Ngay khi có thể",
                ExpectedImpact: "Ổn định chất lượng nước / thiết bị",
                HasActiveRecommendation: true));
        }

        if (list.Count == 0)
        {
            list.Add(new AiRecommendationDto(
                Id: "none",
                Type: "observe",
                Title: "Chưa có khuyến nghị theo quy tắc",
                Description: "Không có đủ tín hiệu để sinh khuyến nghị; tiếp tục theo dõi dữ liệu vận hành.",
                TargetBoxOrArea: farmingAreaId.HasValue ? "Khu đang chọn" : "Toàn trang trại",
                ConfidencePercentage: null,
                Priority: "low",
                Reason: "NoDataOrNoRuleMatch",
                OptimalTimeframe: "Duy trì giám sát",
                ExpectedImpact: "Ổn định vận hành",
                HasActiveRecommendation: false));
        }

        return ApiResponse<List<AiRecommendationDto>>.Ok(list);
    }

    private async Task<List<Domain.Entities.Alert>> FilterAlertsAsync(AreaScope scope, CancellationToken ct)
    {
        var alerts = (await _uow.Alerts.FindAsync(a => a.Status == AlertStatus.Active, ct)).ToList();
        if (!scope.IsFiltered) return alerts;
        return alerts
            .Where(a => a.SensorId is Guid sid && scope.SensorIds.Contains(sid))
            .ToList();
    }

    private async Task<AreaScope> ResolveScopeAsync(Guid? farmingAreaId, CancellationToken ct)
    {
        var allowed = await _areas.SelectionAsync(farmingAreaId, ct);
        if (allowed is null)
        {
            var allBoxes = (await _uow.Boxes.GetAllAsync(ct)).ToList();
            var allSensors = (await _uow.Sensors.GetAllAsync(ct)).ToList();
            var allDevices = (await _uow.Devices.GetAllAsync(ct)).ToList();
            return AreaScope.Unfiltered(allBoxes, allSensors, allDevices);
        }

        var rowIds = (await _uow.FarmingRows.GetAllAsync(ct))
            .Where(row => allowed.Contains(row.FarmingAreaId))
            .Select(row => row.Id)
            .ToHashSet();
        var boxes = (await _uow.Boxes.GetAllAsync(ct))
            .Where(box => rowIds.Contains(box.FarmingRowId))
            .ToList();
        var boxIds = boxes.Select(box => box.Id).ToHashSet();

        var waterSystemIds = (await _uow.WaterSystems.GetAllAsync(ct))
            .Where(system => system.FarmingAreaId is Guid areaId && allowed.Contains(areaId))
            .Select(system => system.Id)
            .ToHashSet();
        var sensors = (await _uow.Sensors.GetAllAsync(ct))
            .Where(sensor => sensor.WaterSystemId is Guid systemId && waterSystemIds.Contains(systemId))
            .ToList();
        var sensorIds = sensors.Select(sensor => sensor.Id).ToHashSet();
        var deviceIds = sensors.Where(sensor => sensor.DeviceId is Guid).Select(sensor => sensor.DeviceId!.Value).ToHashSet();
        var devices = (await _uow.Devices.GetAllAsync(ct))
            .Where(device => deviceIds.Contains(device.Id)
                || (device.FarmingAreaId is Guid areaId && allowed.Contains(areaId)))
            .ToList();

        return new AreaScope(true, boxes, boxIds, sensors, sensorIds, devices, allowed);
    }

    private sealed class AreaScope
    {
        public bool IsFiltered { get; }
        public List<Domain.Entities.Box> Boxes { get; }
        public HashSet<Guid> BoxIds { get; }
        public List<Domain.Entities.Sensor> Sensors { get; }
        public HashSet<Guid> SensorIds { get; }
        public List<Domain.Entities.Device> Devices { get; }
        public HashSet<Guid>? AreaIds { get; }

        public AreaScope(
            bool isFiltered,
            List<Domain.Entities.Box> boxes,
            HashSet<Guid> boxIds,
            List<Domain.Entities.Sensor> sensors,
            HashSet<Guid> sensorIds,
            List<Domain.Entities.Device> devices,
            HashSet<Guid>? areaIds = null)
        {
            IsFiltered = isFiltered;
            Boxes = boxes;
            BoxIds = boxIds;
            Sensors = sensors;
            SensorIds = sensorIds;
            Devices = devices;
            AreaIds = areaIds;
        }

        public static AreaScope Unfiltered(
            List<Domain.Entities.Box> boxes,
            List<Domain.Entities.Sensor> sensors,
            List<Domain.Entities.Device> devices) =>
            new(false, boxes, boxes.Select(b => b.Id).ToHashSet(),
                sensors, sensors.Select(s => s.Id).ToHashSet(), devices);
    }
    // ============================================================
    // TÍNH KPI SUMMARY CHO DASHBOARD
    // ============================================================
    private async Task<DashboardKpiSummaryDto?> CalculateKpiSummaryAsync(
        AreaScope scope,
        DateTime? periodStartUtc,
        DateTime? periodEndUtc,
        Guid? crabLotId,
        CancellationToken ct)
    {
        // Thời điểm hiện tại để giới hạn dữ liệu KPI, không tính sự kiện trong tương lai.
        var nowUtc = DateTime.UtcNow;
        // Mốc chốt dữ liệu: hết kỳ nếu kỳ đã kết thúc, nếu không thì dùng thời điểm hiện tại.
        var asOfUtc = periodEndUtc is DateTime selectedEnd
            && selectedEnd < nowUtc
            ? selectedEnd
            : nowUtc;
        // Mốc cuối kỳ thực tế dùng để dựng lại trạng thái của cua.
        var effectivePeriodEndUtc = periodEndUtc is DateTime periodEnd
            ? (periodEnd < nowUtc ? periodEnd : nowUtc)
            : nowUtc;
        // Danh sách liên kết lô-khu để chỉ lấy lô thuộc phạm vi người dùng được phép xem.
        var crabLotAreaLinks = await _uow.CrabLotAreas.GetAllAsync(ct);
        var selectedLotIds = scope.AreaIds is null
            ? null
            : crabLotAreaLinks
                .Where(link => scope.AreaIds.Contains(link.FarmingAreaId))
                .Select(link => link.CrabLotId)
                .ToHashSet();
        if (crabLotId is Guid selectedCrabLotId)
        {
            var lotExists = await _uow.CrabLots.GetByIdAsync(
                selectedCrabLotId,
                ct);
            if (lotExists is null
                || (selectedLotIds is not null
                    && !selectedLotIds.Contains(selectedCrabLotId)))
            {
                throw AppException.NotFound("CrabLot");
            }

            selectedLotIds = new HashSet<Guid> { selectedCrabLotId };
        }

        // Tập cua đầu vào sau khi áp dụng quyền khu, lô đã chọn và mốc dữ liệu.
        var crabs = (await _uow.Crabs.GetAllAsync(ct))
            .Where(crab => crab.StockedAt < asOfUtc
                && (selectedLotIds is null
                    || selectedLotIds.Contains(crab.CrabLotId)))
            .GroupBy(crab => crab.Id)
            .Select(group => group.First())
            .ToList();
        // Tập mã cua duy nhất dùng để tra cứu lịch sử trạng thái.
        var crabIds = crabs.Select(crab => crab.Id).ToHashSet();

        // Lịch sử trạng thái dùng để dựng lại trạng thái tại đầu kỳ và cuối kỳ.
        var statusHistory = (await _uow.CrabStatusHistories.GetAllAsync(ct))
            .Where(history => crabIds.Contains(history.CrabId))
            .GroupBy(history => history.CrabId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(history => history.ChangedAt)
                    .ThenBy(history => history.Id)
                    .ToList());

        // Trả về trạng thái của cua tại một mốc; nếu thiếu lịch sử thì mặc định là Alive.
        CrabStatus StatusAt(Domain.Entities.Crab crab, DateTime instantUtc)
        {
            if (!statusHistory.TryGetValue(crab.Id, out var history))
            {
                // Cua mới tạo mặc định còn sống; không suy ra trạng thái
                // lịch sử từ snapshot hiện tại nếu không có audit record.
                return CrabStatus.Alive;
            }

            var previous = history
                .Where(item => item.ChangedAt < instantUtc)
                .LastOrDefault();
            if (previous is not null)
                return previous.NewStatus;

            var next = history.FirstOrDefault(
                item => item.ChangedAt >= instantUtc);
            return next?.OldStatus ?? CrabStatus.Alive;
        }
        // Cho biết KPI có lọc theo kỳ hay đang tính toàn bộ lịch sử.
        var ranged = periodStartUtc.HasValue;
        // Nhóm/mẫu số gồm cua sống đầu kỳ và cua còn sống lúc được thả trong kỳ.
        // Mỗi mã cua chỉ xuất hiện một lần để tỷ lệ không vượt 100%.
        var cohortCrabs = ranged
            ? crabs.Where(crab =>
                crab.StockedAt < effectivePeriodEndUtc
                && (crab.StockedAt < periodStartUtc!.Value
                    ? IsLiving(StatusAt(crab, periodStartUtc.Value))
                    : IsLiving(StatusAt(crab, crab.StockedAt))))
                .ToList()
            : crabs;
        // Tập mã cua đủ điều kiện; mọi tử số sự kiện đều phải thuộc tập này.
        var cohortCrabIds = cohortCrabs
            .Select(crab => crab.Id)
            .ToHashSet();
        // Mẫu số chung của các tỷ lệ: tổng số cua trong cohort.
        var denominator = cohortCrabs.Count;

        // Tử số tỷ lệ chết: cua duy nhất trong cohort chết trong kỳ đã chọn
        // hoặc trong toàn lịch sử nếu không lọc kỳ.
        var deathRecords = await _uow.CrabMortalityRecords.GetAllAsync(ct);
        var deathIds = deathRecords
            .Where(record => cohortCrabIds.Contains(record.CrabId)
                && IsInPeriod(
                    record.MortalityDate,
                    periodStartUtc,
                    periodEndUtc,
                    asOfUtc))
            .Select(record => record.CrabId)
            .ToHashSet();
        // Đọc lịch sử thu hoạch và lột để tính sự kiện phát sinh trên cùng cohort.
        var harvestHistory = await _uow.CrabHarvestHistories.GetAllAsync(ct);
        var moltingRecords = await _uow.MoltingRecords.GetAllAsync(ct);
        // Lưu các lần lột thành công theo cua; bỏ bản ghi bị hủy.
        var successfulMoltsByCrab = moltingRecords
            .Where(record => cohortCrabIds.Contains(record.CrabId)
                && !record.IsVoided
                && string.Equals(
                    record.Result,
                    "success",
                    StringComparison.OrdinalIgnoreCase)
                && IsInPeriod(
                    record.CompletedAt ?? record.MoltTime,
                    null,
                    periodEndUtc,
                    asOfUtc))
            .GroupBy(record => record.CrabId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(record => record.CompletedAt ?? record.MoltTime)
                    .ToList());
        // Tử số tỷ lệ lột: cua duy nhất lột thành công trong kỳ đã chọn
        // hoặc trong toàn lịch sử nếu không lọc kỳ.
        var moltingIdsInPeriod = successfulMoltsByCrab
            .Where(pair => pair.Value.Any(moltAt =>
                periodStartUtc is null || moltAt >= periodStartUtc.Value))
            .Select(pair => pair.Key)
            .ToHashSet();
        // Các bản ghi thu hoạch của cohort, giới hạn theo kỳ nếu người dùng đã chọn kỳ.
        var harvestRecordsInPeriod = harvestHistory
            .Where(record => cohortCrabIds.Contains(record.CrabId)
                && IsInPeriod(
                    record.HarvestedAt,
                    periodStartUtc,
                    periodEndUtc,
                    asOfUtc))
            .ToList();
        // Tử số tỷ lệ thu hoạch: cua duy nhất được thu hoạch trong kỳ đã chọn
        // hoặc trong toàn lịch sử nếu không lọc kỳ.
        var harvestIds = harvestRecordsInPeriod
            .Select(record => record.CrabId)
            .ToHashSet();
        // Tử số tỷ lệ sống: còn sống cuối kỳ hoặc thu hoạch trong kỳ;
        // nếu không lọc kỳ thì đang sống hoặc từng được thu hoạch.
        var survivorsOrHarvested = ranged
            ? cohortCrabs.Count(crab =>
                (IsLiving(StatusAt(crab, effectivePeriodEndUtc))
                    || harvestIds.Contains(crab.Id)))
            : cohortCrabs.Count(crab =>
                IsLiving(crab.Status)
                || harvestIds.Contains(crab.Id));

        // Tổng kg thu hoạch: cộng trọng lượng các bản ghi trên, đổi từ gram sang kg.
        var totalHarvestWeightKg = harvestRecordsInPeriod
            .Sum(record => record.WeightGram ?? 0m) / 1000m;

        // Tồn kho đông là ảnh chụp hiện tại theo khu, không lọc theo kỳ hoặc lô cua.
        var frozenLots = await _uow.FrozenLots.GetAllAsync(ct);
        var frozenWeightKg = frozenLots
            .Where(lot =>
                lot.Status is FrozenLotStatus.Available
                    or FrozenLotStatus.Reserved)
            .Where(lot =>
                scope.AreaIds is null
                || (lot.FarmingAreaId is Guid areaId
                    && scope.AreaIds.Contains(areaId)))
            .Sum(lot => lot.WeightKg);

        // Công thức tỷ lệ: tử số / mẫu số * 100, làm tròn hai chữ số; mẫu số 0 thì chưa có tỷ lệ.
        decimal? Rate(int numerator, int divisor) =>
            divisor == 0
                ? null
                : decimal.Round(numerator * 100m / divisor, 2);

        // Số cua thu hoạch có ít nhất một lần lột thành công trước hoặc đúng lúc thu hoạch.
        var moltedAndHarvested = harvestRecordsInPeriod
            .Where(harvest => successfulMoltsByCrab.TryGetValue(
                harvest.CrabId,
                out var moltTimes)
                && moltTimes.Any(moltAt => moltAt <= harvest.HarvestedAt))
            .Select(harvest => harvest.CrabId)
            .Distinct()
            .Count();

        return new DashboardKpiSummaryDto(
            SurvivalRate: Rate(survivorsOrHarvested, denominator),
            MoltingRate: Rate(moltingIdsInPeriod.Count, denominator),
            HarvestRate: Rate(harvestIds.Count, denominator),
            MortalityRate: Rate(deathIds.Count, denominator),
            TotalHarvestWeightKg: totalHarvestWeightKg,
            FrozenInventoryWeightKg: frozenWeightKg,
            MoltingAmongHarvestedRate:
                Rate(moltedAndHarvested, harvestIds.Count));
    }

    private static bool IsLiving(CrabStatus status) =>
        status is CrabStatus.Alive
            or CrabStatus.Molting
            or CrabStatus.Quarantined;

    private static bool IsInPeriod(
        DateTime eventAtUtc,
        DateTime? periodStartUtc,
        DateTime? periodEndUtc,
        DateTime asOfUtc) =>
        eventAtUtc <= asOfUtc
        && (periodStartUtc is null || eventAtUtc >= periodStartUtc.Value)
        && (periodEndUtc is null || eventAtUtc < periodEndUtc.Value);
}
