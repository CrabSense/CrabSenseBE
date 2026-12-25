using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public class OperationLogService : IOperationLogService
{
    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;

    public OperationLogService(IUnitOfWork uow, ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    public async Task<ApiResponse<List<OperationTaskDto>>> GetTodayTasksAsync(
        Guid? farmingAreaId = null, CancellationToken ct = default)
    {
        var tasks = new List<OperationTaskDto>();
        var allowedAreas = await _areas.SelectionAsync(farmingAreaId, ct);
        var boxes = await GetBoxesForAreasAsync(allowedAreas, ct);
        var endOfDay = DateTime.UtcNow.Date.AddDays(1).AddTicks(-1);
        var moltingBoxIds = boxes
            .Where(box => box.Status == BoxStatuses.Molting)
            .Select(box => box.Id)
            .ToHashSet();
        var now = DateTime.UtcNow;
        var sources = moltingBoxIds.Select(id => id.ToString("D")).ToArray();
        var alerts = (await _uow.Alerts.FindAsync(a => a.IncidentType == "crab_molting"
                && a.SourceType == "Box" && a.SourceId != null && sources.Contains(a.SourceId)
                && a.CreatedAt <= now && (a.Status == AlertStatus.Active ||
                    a.Status == AlertStatus.Acknowledged || a.Status == AlertStatus.InProgress), ct))
            .ToLookup(a => a.SourceId);
        var occupants = (await _uow.Crabs.FindAsync(c => c.BoxId.HasValue &&
                moltingBoxIds.Contains(c.BoxId.Value) && c.Status == CrabStatus.Molting, ct))
            .ToLookup(c => c.BoxId);
        var moltingAtByBox = (await _uow.BoxStatusHistories.FindAsync(
                history => moltingBoxIds.Contains(history.BoxId)
                    && history.NewStatus == BoxStatuses.Molting
                    && history.OldStatus != BoxStatuses.Molting && history.ChangedAt <= now,
                ct))
            .GroupBy(history => history.BoxId)
            .ToDictionary(group => group.Key, group => group.Max(history => history.ChangedAt));

        foreach (var box in boxes.Where(b =>
                     string.Equals(b.Status, BoxStatuses.Molting, StringComparison.OrdinalIgnoreCase)))
        {
            var crab = occupants[box.Id].OrderByDescending(c => c.StockedAt).FirstOrDefault();
            var since = crab?.StockedAt ?? DateTime.MinValue;
            var moltAt = AiMoltingCycle.FirstOpenAlert(alerts[box.Id.ToString("D")], now, since);
            if (crab?.MoltingStartedAt is DateTime started && started >= since && started <= now)
                moltAt ??= started;
            if (moltingAtByBox.TryGetValue(box.Id, out var historyAt) && historyAt >= since)
                moltAt ??= historyAt;
            tasks.Add(new OperationTaskDto(
                Id: $"molt-{box.Id}",
                Title: moltAt.HasValue ? "Kiểm tra / thu hoạch cua lột" : "Kiểm tra ngay: thiếu thời điểm lột xác",
                Target: box.Code,
                Deadline: moltAt + AiMoltingCycle.Window ?? now,
                Priority: "high",
                IsCompleted: false));
        }

        foreach (var box in boxes.Where(b =>
                     string.Equals(b.Status, BoxStatuses.Quarantine, StringComparison.OrdinalIgnoreCase)))
        {
            tasks.Add(new OperationTaskDto(
                Id: $"quar-{box.Id}",
                Title: "Theo dõi box cách ly",
                Target: box.Code,
                Deadline: endOfDay,
                Priority: "medium",
                IsCompleted: false));
        }

        var sensorIds = await GetSensorIdsForAreasAsync(allowedAreas, ct);
        var activeAlerts = (await _uow.Alerts.FindAsync(a => a.Status == AlertStatus.Active, ct))
            .Where(a => allowedAreas is null
                        || (a.SensorId is Guid sid && sensorIds.Contains(sid)))
            .Take(5);
        foreach (var alert in activeAlerts)
        {
            tasks.Add(new OperationTaskDto(
                Id: $"alert-{alert.Id}",
                Title: "Xử lý cảnh báo",
                Target: alert.Message.Length > 40 ? alert.Message[..40] + "…" : alert.Message,
                Deadline: endOfDay,
                Priority: alert.Severity == AlertSeverity.Critical ? "high" : "medium",
                IsCompleted: false));
        }

        if (tasks.Count == 0)
        {
            tasks.Add(new OperationTaskDto(
                Id: "routine-feed",
                Title: "Kiểm tra cho ăn định kỳ",
                Target: farmingAreaId.HasValue && farmingAreaId != Guid.Empty
                    ? "Khu đang chọn"
                    : "Toàn trang trại",
                Deadline: endOfDay,
                Priority: "low",
                IsCompleted: false));
        }

        return ApiResponse<List<OperationTaskDto>>.Ok(tasks);
    }

    public async Task<ApiResponse<List<RecentActivityDto>>> GetRecentAsync(
        int limit = 20, Guid? farmingAreaId = null, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 100);
        var allowedAreas = await _areas.SelectionAsync(farmingAreaId, ct);
        var query = _uow.OperationLogs.Query().AsNoTracking();
        if (allowedAreas is not null)
        {
            var boxIds = (await GetBoxesForAreasAsync(allowedAreas, ct)).Select(b => b.Id).ToArray();
            var areaKeys = allowedAreas.Select(id => id.ToString("N")).ToArray();
            query = query.Where(l => (l.EntityId.HasValue && boxIds.Contains(l.EntityId.Value))
                || ((l.EntityType == "RasComponent" || l.EntityType == "Device")
                    && l.Details != null && areaKeys.Any(key => l.Details.Contains(key))));
        }
        var logs = await query.OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id)
            .Take(limit).ReadListAsync(ct);

        var items = logs.Select(l =>
        {
            var type = MapActivityType(l.Action, l.EntityType);
            return new RecentActivityDto(
                Id: l.Id.ToString(),
                Title: HumanizeAction(l.Action),
                Description: l.Details ?? $"{l.EntityType ?? "system"} {l.EntityId}",
                Type: type,
                Timestamp: l.CreatedAt);
        }).ToList();

        if (items.Count == 0)
        {
            var alertQuery = _uow.Alerts.Query().AsNoTracking();
            if (allowedAreas is not null)
            {
                var sensorIds = await GetSensorIdsForAreasAsync(allowedAreas, ct);
                alertQuery = alertQuery.Where(a => a.SensorId.HasValue && sensorIds.Contains(a.SensorId.Value));
            }
            var alerts = await alertQuery.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
                .Take(limit).ReadListAsync(ct);
            items = alerts.Select(a => new RecentActivityDto(
                Id: a.Id.ToString(),
                Title: "Cảnh báo hệ thống",
                Description: a.Message,
                Type: "alertHandled",
                Timestamp: a.CreatedAt)).ToList();
        }

        return ApiResponse<List<RecentActivityDto>>.Ok(items);
    }

    private async Task<List<Domain.Entities.Box>> GetBoxesForAreasAsync(
        HashSet<Guid>? areaIds, CancellationToken ct)
    {
        if (areaIds is null)
            return (await _uow.Boxes.GetAllAsync(ct)).ToList();

        var rowIds = (await _uow.FarmingRows.FindAsync(r => areaIds.Contains(r.FarmingAreaId), ct))
            .Select(r => r.Id)
            .ToHashSet();
        return (await _uow.Boxes.FindAsync(b => rowIds.Contains(b.FarmingRowId), ct)).ToList();
    }

    private async Task<HashSet<Guid>> GetSensorIdsForAreasAsync(
        HashSet<Guid>? areaIds, CancellationToken ct)
    {
        if (areaIds is null)
            return (await _uow.Sensors.GetAllAsync(ct)).Select(s => s.Id).ToHashSet();

        var wsIds = (await _uow.WaterSystems.FindAsync(
                w => w.FarmingAreaId != null && areaIds.Contains(w.FarmingAreaId.Value), ct))
            .Select(w => w.Id)
            .ToHashSet();
        return (await _uow.Sensors.FindAsync(
                s => s.WaterSystemId != null && wsIds.Contains(s.WaterSystemId.Value), ct))
            .Select(s => s.Id)
            .ToHashSet();
    }

    private static string MapActivityType(string action, string? entityType)
    {
        var a = (action ?? "").ToLowerInvariant();
        var e = (entityType ?? "").ToLowerInvariant();
        if (a.StartsWith("ras") || e.Contains("rascomponent")) return "ras";
        if (a.Contains("qr") || e.Contains("qr")) return "qrScan";
        if (a.Contains("sensor") || a.Contains("iot") || e.Contains("sensor")) return "sensorUpdate";
        if (a.Contains("ai") || a.Contains("detect")) return "aiDetection";
        if (a.Contains("harvest") || e.Contains("harvest")) return "harvest";
        if (a.Contains("sync")) return "sync";
        if (a.Contains("alert")) return "alertHandled";
        return "sync";
    }

    private static string HumanizeAction(string action)
    {
        if (string.IsNullOrWhiteSpace(action))
            return "Hoạt động hệ thống";

        return action.ToLowerInvariant() switch
        {
            "box_feeding" => "Cho ăn",
            "box_care" => "Chăm sóc",
            "box_mortality" => "Báo cua chết",
            "box_molting" => "Ghi nhận cua lột",
            "box_harvested" => "Đã thu hoạch",
            "crab_added" => "Thêm cua",
            "crab_assigned" => "Gán cua vào hộp",
            "crab_transferred" => "Chuyển hộp cua",
            "ras_on" => "Bật thiết bị",
            "ras_off" => "Tắt thiết bị",
            _ => action.Replace('_', ' ')
        };
    }
}
