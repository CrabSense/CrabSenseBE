using Microsoft.EntityFrameworkCore;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public partial class AlertService
{
    public async Task<ApiResponse<IEnumerable<AlertDto>>> GetAlertsAsync(
        bool? activeOnly = true,
        Guid? farmingAreaId = null,
        Guid? boxId = null,
        CancellationToken ct = default)
        => await QueryAsync(activeOnly == true, farmingAreaId, boxId, null, new(), ct);

    public async Task<ApiResponse<IEnumerable<AlertDto>>> GetHistoryAsync(
        int days = 30,
        Guid? farmingAreaId = null,
        CancellationToken ct = default)
        => await QueryAsync(false, farmingAreaId, null, days, new(), ct);

    private async Task<IQueryable<Alert>> ScopedAsync(Guid? area, CancellationToken ct)
    {
        var scope = await _areas.SelectionAsync(area, ct);
        return VisibleAlerts(_uow, scope, (await _areas.CurrentUserAsync(ct))?.Role);
    }

    internal static IQueryable<Alert> VisibleAlerts(IUnitOfWork uow, HashSet<Guid>? scope, UserRole? role)
    {
        var query = uow.Alerts.Query();
        if (scope != null)
        {
            var ids = scope.ToArray();
            var legacySensors = from sensor in uow.Sensors.Query()
                                join system in uow.WaterSystems.Query() on sensor.WaterSystemId equals (Guid?)system.Id
                                where system.FarmingAreaId.HasValue && ids.Contains(system.FarmingAreaId.Value)
                                select sensor.Id;
            query = query.Where(a => a.FarmingAreaId.HasValue ? ids.Contains(a.FarmingAreaId.Value)
                : a.SensorId.HasValue && legacySensors.Contains(a.SensorId.Value));
        }
        if (role == UserRole.FarmStaff)
        {
            var equipmentTypes = NotificationTypeCodes.FarmAdminOnlyDeviceAlertTypes.ToArray();
            query = query.Where(a => a.IncidentType != "crab_molting"
                && !equipmentTypes.Contains(a.IncidentType));
        }
        return query;
    }

    public async Task<ApiResponse<IEnumerable<AlertDto>>> QueryAsync(bool activeOnly, Guid? area,
        Guid? box, int? historyDays, AlertWindow window, CancellationToken ct)
    {
        var page = window.Page ?? 1;
        var size = window.PageSize ?? 50;
        if (page is < 1 or > 100000 || size is < 1 or > 200 || window.From >= window.To)
            throw AppException.BadRequest("Trang hoặc thời gian không hợp lệ.");
        var query = await ScopedAsync(await ResolveFarmingAreaFromBoxAsync(box, area, ct), ct);
        if (historyDays.HasValue)
        {
            var from = window.From?.UtcDateTime ?? DateTime.UtcNow.AddDays(-Math.Clamp(historyDays.Value, 1, 90));
            var to = window.To?.UtcDateTime ?? DateTime.UtcNow;
            if (from >= to || to - from > TimeSpan.FromDays(91))
                throw AppException.BadRequest("Khoảng lịch sử không hợp lệ.");
            query = query.Where(a => (a.Status == AlertStatus.Resolved || a.Status == AlertStatus.Recovered)
                && (a.ResolvedAt ?? a.CreatedAt) >= from && (a.ResolvedAt ?? a.CreatedAt) < to);
        }
        else
        {
            if (activeOnly) query = Open(query);
            if (window.From is {} start) query = query.Where(a => a.CreatedAt >= start.UtcDateTime);
            if (window.To is {} end) query = query.Where(a => a.CreatedAt < end.UtcDateTime);
        }
        if (window.IncidentStatus != null)
        {
            if (!Enum.TryParse<AlertStatus>(window.IncidentStatus, out var status)
                || !Enum.IsDefined(status) || status.ToString() != window.IncidentStatus)
                throw AppException.BadRequest("Trạng thái cảnh báo không hợp lệ.");
            query = query.Where(a => a.Status == status);
        }
        if (window.OperationalOnly || window.RowId.HasValue)
            query = query.Where(a => a.IncidentType != "crab_molting");
        if (window.RowId is Guid rowId && (rowId == Guid.Empty || !area.HasValue ||
            !await _uow.FarmingRows.AnyAsync(r => r.Id == rowId && r.FarmingAreaId == area.Value, ct)))
            throw AppException.BadRequest("Dãy không thuộc khu nuôi đã chọn.");
        if (window.SourceKind != null || window.RowId.HasValue)
        {
            if (!activeOnly || historyDays.HasValue || window.SourceKind != null && window.SourceKind is not
                ("kiosk" or "waterbench" or "device" or "sensor" or "threshold" or "tank" or "camera" or "verify" or "other"))
                throw AppException.BadRequest("Nhóm cảnh báo không hợp lệ.");
            // Resolve mutable source membership in the caller's scope before paging.
            var candidates = await query.AsNoTracking().Select(a => new Alert
            {
                Id = a.Id, FarmingAreaId = a.FarmingAreaId, IncidentType = a.IncidentType,
                SensorId = a.SensorId, SourceType = a.SourceType, SourceId = a.SourceId
            }).ReadListAsync(ct);
            var sourceMap = await AlertSource.ResolveAsync(_uow, candidates, ct);
            var matching = sourceMap.Where(pair =>
                (window.SourceKind == null || pair.Value.Kind == window.SourceKind)
                && (!window.RowId.HasValue || !pair.Value.NeedsVerification &&
                    pair.Value.AreaId == area && pair.Value.RowId == window.RowId))
                .Select(pair => pair.Key).ToArray();
            query = query.Where(a => matching.Contains(a.Id));
        }
        var history = historyDays.HasValue;
        query = window.OldestFirst
            ? query.OrderBy(a => history ? a.ResolvedAt ?? a.CreatedAt : a.CreatedAt).ThenBy(a => a.Id)
            : query.OrderByDescending(a => history ? a.ResolvedAt ?? a.CreatedAt : a.CreatedAt).ThenByDescending(a => a.Id);
        if (window.Page.HasValue || window.PageSize.HasValue) query = query.Skip((page - 1) * size).Take(size);
        return ApiResponse<IEnumerable<AlertDto>>.Ok(await MapAlertsAsync(await query.ToListAsync(ct), ct));
    }

    internal static IQueryable<Alert> Open(IQueryable<Alert> query) =>
        query.Where(a => a.Status == AlertStatus.Active || a.Status == AlertStatus.Acknowledged ||
            a.Status == AlertStatus.InProgress);

    public async Task<ApiResponse<AlertUnreadCountDto>> GetUnreadCountAsync(CancellationToken ct = default, Guid? farmingAreaId = null)
    {
        var groups = await Open(await ScopedAsync(farmingAreaId, ct)).GroupBy(a => a.Status)
            .Select(g => new { Status = g.Key, Total = g.Count() }).ToListAsync(ct);
        var fresh = groups.Where(g => g.Status == AlertStatus.Active).Sum(g => g.Total);
        return ApiResponse<AlertUnreadCountDto>.Ok(new(fresh, fresh) { OpenCount = groups.Sum(g => g.Total) });
    }

    public async Task<ApiResponse<AlertDto>> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var alert = await _uow.Alerts.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Alert");
        await EnsureAlertAreaAsync(alert, ct);
        if (!(await HideRestrictedAlertsFromStaffAsync(new[] { alert }, ct)).Any())
            throw AppException.NotFound("Alert");
        var dto = (await MapAlertsAsync(new[] { alert }, ct)).First();
        return ApiResponse<AlertDto>.Ok(dto);
    }
    private async Task<Guid?> ResolveFarmingAreaFromBoxAsync(
        Guid? boxId, Guid? farmingAreaId, CancellationToken ct)
    {
        if (boxId is Guid bid && bid != Guid.Empty)
        {
            var box = await _uow.Boxes.GetByIdAsync(bid, ct)
                ?? throw AppException.NotFound("Box");
            var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct);
            if (row is not null)
                return row.FarmingAreaId;
        }
        return farmingAreaId;
    }

    private async Task<List<AlertDto>> MapAlertsAsync(IEnumerable<Alert> alerts, CancellationToken ct)
    {
        var list = alerts.ToList();
        if (list.Count == 0) return new List<AlertDto>();
        var role = (await _areas.CurrentUserAsync(ct))?.Role;
        var sources = await AlertSource.ResolveAsync(_uow, list, ct);

        var evidence = role == UserRole.FarmAdministrator ? new Dictionary<Guid, string>()
            : await MoltingEvidence.ForAlertsAsync(_uow, list, ct);

        var sensorIds = list.Where(a => a.SensorId.HasValue).Select(a => a.SensorId!.Value).Distinct().ToList();
        var thresholdIds = list.Where(a => a.AlertThresholdId.HasValue)
            .Select(a => a.AlertThresholdId!.Value).Distinct().ToList();

        var sensors = sensorIds.Count == 0
            ? new List<Sensor>()
            : (await _uow.Sensors.FindAsync(s => sensorIds.Contains(s.Id), ct)).ToList();
        var sensorMap = sensors.ToDictionary(s => s.Id);

        var wsIds = sensors.Where(s => s.WaterSystemId.HasValue)
            .Select(s => s.WaterSystemId!.Value).Distinct().ToList();
        var waterSystems = wsIds.Count == 0
            ? new List<WaterSystem>()
            : (await _uow.WaterSystems.FindAsync(w => wsIds.Contains(w.Id), ct)).ToList();
        var wsMap = waterSystems.ToDictionary(w => w.Id);

        var areaIds = waterSystems.Where(w => w.FarmingAreaId.HasValue)
            .Select(w => w.FarmingAreaId!.Value).Distinct().ToList();
        areaIds.AddRange(list
            .Where(alert => alert.FarmingAreaId.HasValue)
            .Select(alert => alert.FarmingAreaId!.Value)
            .Distinct()
            .Where(id => !areaIds.Contains(id)));
        var areas = areaIds.Count == 0
            ? new List<FarmingArea>()
            : (await _uow.FarmingAreas.FindAsync(a => areaIds.Contains(a.Id), ct)).ToList();
        var areaMap = areas.ToDictionary(a => a.Id);

        var thresholds = thresholdIds.Count == 0
            ? new List<AlertThreshold>()
            : (await _uow.AlertThresholds.FindAsync(t => thresholdIds.Contains(t.Id), ct)).ToList();
        var thrMap = thresholds.ToDictionary(t => t.Id);

        var typeThresholds = (await _uow.AlertThresholds.FindAsync(
                t => t.IsActive, ct))
            .ToList();

        var result = new List<AlertDto>(list.Count);
        foreach (var a in list)
        {
            var source = sources.GetValueOrDefault(a.Id);
            Sensor? sensor = null;
            if (a.SensorId is Guid sid && source?.NeedsVerification != true)
                sensorMap.TryGetValue(sid, out sensor);

            WaterSystem? ws = null;
            if (sensor?.WaterSystemId is Guid wid)
                wsMap.TryGetValue(wid, out ws);

            FarmingArea? area = null;
            var snapshotAreaId = a.FarmingAreaId ?? ws?.FarmingAreaId;
            if (snapshotAreaId is Guid aid)
                areaMap.TryGetValue(aid, out area);

            AlertThreshold? thr = null;
            if (a.AlertThresholdId is Guid tid)
                thrMap.TryGetValue(tid, out thr);
            if (thr is null && sensor is not null)
                thr = PickThreshold(
                    typeThresholds.Where(candidate =>
                        string.Equals(
                            candidate.SensorType,
                            sensor.SensorType,
                            StringComparison.OrdinalIgnoreCase)),
                    snapshotAreaId,
                    sensor.WaterSystemId);

            var min = sensor?.MinThreshold ?? thr?.MinValue;
            var max = sensor?.MaxThreshold ?? thr?.MaxValue;
            var sensorType = sensor?.SensorType ?? InferSensorType(a.Message);
            var category = InferCategory(a.Message, sensorType);
            var title = BuildTitle(a.Message, sensorType);
            var (score, explanation, sla) = ComputePriority(a, min, max);
            var (aiTip, confidence) = BuildAiTip(category, sensorType, a, min, max);
            var location = area?.Name
                ?? (sensor is null ? "Hệ thống" : sensor.SensorCode);
            var kind = InferKind(a.Message, category, sensorType);
            var deviceCode = sensor?.SensorCode ?? ExtractDeviceCode(a.Message);
            var evidenceImageUrl = evidence.GetValueOrDefault(a.Id);

            result.Add(new AlertDto(
                a.Id,
                source?.NeedsVerification == true ? null : a.SensorId,
                source?.NeedsVerification == true ? "Cần xác minh nguồn cảnh báo." : a.Message,
                a.Severity.ToString(),
                a.Status.ToString(),
                a.TriggerValue,
                a.CreatedAt,
                a.AcknowledgedAt,
                source?.NeedsVerification == true ? "Cần xác minh nguồn" : title,
                category,
                sensor?.SensorCode,
                sensorType,
                sensor?.Unit,
                snapshotAreaId,
                area?.Name,
                location,
                min,
                max,
                score,
                explanation,
                sla,
                aiTip,
                confidence,
                a.AcknowledgedBy,
                source?.NeedsVerification == true ? null : FriendlyMessage(a.Message),
                source?.NeedsVerification == true ? null : source?.Label ?? SourceLabelOf(kind),
                kind,
                source?.NeedsVerification == true ? null : deviceCode,
                area?.Code,
                a.ProcessingStartedAt,
                a.ResolvedAt,
                a.ResolutionReason,
                a.ResolutionAction,
                a.ResolutionNote,
                a.OccurrenceCount < 1 ? 1 : a.OccurrenceCount,
                a.LastOccurredAt ?? a.CreatedAt,
                source?.NeedsVerification == true ? null : a.IncidentId,
                evidenceImageUrl, a.IncidentType,
                source?.NeedsVerification == true, source?.CanAcknowledge(a, role) == true)
            {
                Source = source?.Describe(a, role)
            });
        }

        return result;
    }
}
