using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Item = CrabSenseBE.Application.DTOs.Dashboard.DashboardAreaStatusItemDto;

namespace CrabSenseBE.Application.Services;

/// <summary>Read-only capacity and incidents for the assigned areas, or the rows of one area.</summary>
internal sealed class DashboardAreaStatus(IUnitOfWork uow, HashSet<Guid> allowed, DateTime now)
{
    public async Task<DashboardAreaStatusPageDto> ReadAsync(Guid? selectedId, int page, int pageSize, CancellationToken ct)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100)
            throw AppException.BadRequest("Trang hoặc số dòng không hợp lệ.");
        var (areas, rows, selected, _, _) = await BuildAsync(selectedId, false, ct);
        var all = selected == null ? areas.Values : rows.Values;
        var items = all.OrderBy(Priority)
            .ThenByDescending(x => x.UrgentMoltingReviews).ThenByDescending(x => x.CriticalAlerts)
            .ThenByDescending(x => x.OpenAlerts).ThenByDescending(x => x.PendingMoltingReviews)
            .ThenBy(x => x.RowCode ?? x.AreaCode, StringComparer.Ordinal).ThenBy(x => x.RowId ?? x.AreaId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return new(now, page, pageSize, all.Count, areas.Values.Count(x => x.IsActive),
            areas.Values.Count(x => x.OpenAlerts > 0), rows.Values.Count(x => x.TotalBoxes > 0),
            areas.Values.Sum(x => x.AvailableBoxes), areas.Values.Sum(x => x.MaintenanceBoxes),
            areas.Values.Sum(x => x.OpenAlerts) - rows.Values.Sum(x => x.OpenAlerts),
            areas.Values.Sum(x => x.TotalDevices) - rows.Values.Sum(x => x.TotalDevices),
            areas.Values.Sum(x => x.OfflineDevices) - rows.Values.Sum(x => x.OfflineDevices), selected, items)
        {
            AreaOnlyCriticalAlerts = areas.Values.Sum(x => x.CriticalAlerts) - rows.Values.Sum(x => x.CriticalAlerts),
            AreaOnlyUnverifiedAlerts = areas.Values.Sum(x => x.UnverifiedSourceAlerts) - rows.Values.Sum(x => x.UnverifiedSourceAlerts),
            AreaOnlyUnknownDevices = areas.Values.Sum(x => x.UnknownDevices) - rows.Values.Sum(x => x.UnknownDevices),
            AreaOnlyMaintenanceDevices = areas.Values.Sum(x => x.MaintenanceDevices) - rows.Values.Sum(x => x.MaintenanceDevices),
            AreaOnlyErrorDevices = areas.Values.Sum(x => x.ErrorDevices) - rows.Values.Sum(x => x.ErrorDevices)
        };
    }

    private sealed record Snapshot(Dictionary<Guid, Item> Areas, Dictionary<Guid, Item> Rows, Item? Selected,
        IReadOnlyList<DashboardCardRowDto> Devices, IReadOnlyList<DashboardAreaIncidentDto> Incidents);

    private async Task<Snapshot> BuildAsync(Guid? selectedId, bool detail, CancellationToken ct)
    {
        if (selectedId.HasValue && !allowed.Contains(selectedId.Value)) throw AppException.Forbidden();
        HashSet<Guid> scope = selectedId is Guid id ? [id] : allowed;
        var ids = scope.ToArray();
        // UNION ALL keeps empty areas and suspended rows without a second trip.
        var structure = await uow.FarmingAreas.Query().AsNoTracking().Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, Parent = (Guid?)null, a.Code, a.Name, a.Status, a.IsActive })
            .Concat(uow.FarmingRows.Query().AsNoTracking().Where(r => ids.Contains(r.FarmingAreaId))
                .Select(r => new { r.Id, Parent = (Guid?)r.FarmingAreaId, r.Code, r.Name, r.Status, r.IsActive }))
            .ReadListAsync(ct);
        var areas = structure.Where(a => a.Parent == null)
            .ToDictionary(a => a.Id, a => new Item
            {
                AreaId = a.Id, AreaCode = a.Code, AreaName = a.Name, Status = a.Status.ToString(),
                IsActive = a.IsActive && a.Status == FarmStatus.Active
            });
        var selected = selectedId.HasValue
            ? areas.GetValueOrDefault(selectedId.Value) ?? throw AppException.Forbidden() : null;

        // Build from physical rows first so empty and suspended rows remain visible.
        var rows = new Dictionary<Guid, Item>();
        foreach (var row in structure.Where(r => r.Parent.HasValue))
        {
            if (!areas.TryGetValue(row.Parent!.Value, out var parent)) continue;
            parent.RowCount++;
            rows[row.Id] = new Item
            {
                AreaId = parent.AreaId, AreaCode = parent.AreaCode, AreaName = parent.AreaName,
                RowId = row.Id, RowCode = row.Code, RowName = row.Name, Status = row.Status.ToString(),
                IsActive = parent.IsActive && row.IsActive && row.Status == FarmStatus.Active
            };
        }

        // A shared device or unresolved source contributes once to its area, never to every row.
        IEnumerable<Item> Targets(Guid areaId, Guid? rowId)
        {
            if (!areas.TryGetValue(areaId, out var area)) yield break;
            yield return area;
            if (rowId is Guid key && rows.TryGetValue(key, out var row) && row.AreaId == areaId)
                yield return row;
        }

        var cards = new DashboardCards(uow, scope, now);
        var counts = await cards.Boxes().GroupBy(b => new { b.AreaId, b.RowId }).Select(g => new
        {
            g.Key.AreaId, Row = (Guid?)g.Key.RowId, Total = g.Count(), Occupied = g.Count(b => b.Occupied),
            Ready = g.Count(b => b.Available), Maintenance = g.Count(b => b.Maintenance), Living = 0, Molted = 0
        }).Concat(cards.Living().GroupBy(c => new { c.AreaId, c.RowId }).Select(g => new
        {
            g.Key.AreaId, Row = (Guid?)g.Key.RowId, Total = 0, Occupied = 0, Ready = 0, Maintenance = 0,
            Living = g.Count(), Molted = g.Count(c => c.State == "molted")
        })).ReadListAsync(ct);
        foreach (var b in counts)
        foreach (var item in Targets(b.AreaId, b.Row))
        {
            item.TotalBoxes += b.Total;
            item.OccupiedBoxes += b.Occupied;
            item.AvailableBoxes += b.Ready;
            item.MaintenanceBoxes += b.Maintenance;
            item.LivingCrabs += b.Living;
            item.MoltedCrabs += b.Molted;
        }

        var devices = await new FarmDeviceInventory(uow, scope, now).ReadAsync(ct, details: detail);
        foreach (var device in devices)
        foreach (var item in Targets(device.AreaId, device.RowId))
        {
            item.TotalDevices++;
            if (device.State == "online") item.OnlineDevices++;
            if (device.State == "offline") item.OfflineDevices++;
            if (device.State == "maintenance") item.MaintenanceDevices++;
            if (device.State == "error") item.ErrorDevices++;
        }

        var open = await cards.OpenAlerts(UserRole.FarmAdministrator).ReadListAsync(ct);
        var alerts = open.Where(a => a.IncidentType != "crab_molting").ToArray();
        var sources = await AlertSource.ResolveAsync(uow, alerts, ct, now);
        var preview = new List<DashboardAreaIncidentDto>();
        var reviews = new DashboardMoltingReviews(uow, scope, now);
        var pending = await reviews.PendingAsync(open, ct);
        foreach (var review in pending)
        foreach (var item in Targets(review.AreaId, review.RowId))
        {
            item.PendingMoltingReviews++;
            if (reviews.IsUrgent(review)) item.UrgentMoltingReviews++;
        }

        // Match VisibleAlerts' fallback even when a legacy sensor can no longer be verified.
        var legacyIds = alerts.Where(a => !a.FarmingAreaId.HasValue).Select(a => a.SensorId)
            .OfType<Guid>().Distinct().ToArray();
        Dictionary<Guid, Guid?> legacy = legacyIds.Length == 0 ? [] :
            (await (from sensor in uow.Sensors.Query()
                    join water in uow.WaterSystems.Query() on sensor.WaterSystemId equals (Guid?)water.Id
                    where legacyIds.Contains(sensor.Id) && water.FarmingAreaId.HasValue
                        && ids.Contains(water.FarmingAreaId.Value)
                    select new { sensor.Id, water.FarmingAreaId }).ReadListAsync(ct))
                .ToDictionary(x => x.Id, x => x.FarmingAreaId);
        foreach (var alert in alerts)
        {
            var source = sources[alert.Id];
            var areaId = alert.FarmingAreaId ?? legacy.GetValueOrDefault(alert.SensorId ?? Guid.Empty);
            if (!areaId.HasValue) continue;
            var rowId = source.RowId is Guid key && rows.TryGetValue(key, out var row) &&
                row.AreaId == areaId && !source.NeedsVerification ? source.RowId : null;
            var actionable = source.CanAcknowledge(alert, UserRole.FarmAdministrator);
            if (detail) preview.Add(new(alert.Id, areaId.Value, rowId, source.Kind, alert.Severity.ToString(),
                alert.Status.ToString(), source.Label, alert.LastOccurredAt ?? alert.CreatedAt, actionable));
            foreach (var item in Targets(areaId.Value, rowId))
            {
                item.OpenAlerts++;
                if (alert.Status == AlertStatus.Acknowledged) item.AcknowledgedAlerts++;
                if (alert.Status == AlertStatus.InProgress) item.InProgressAlerts++;
                if (actionable) item.AcknowledgeableAlerts++;
                if (alert.Severity == AlertSeverity.Critical) item.CriticalAlerts++;
                if (source.NeedsVerification) item.UnverifiedSourceAlerts++;
            }
        }

        foreach (var row in rows.Values.Where(r => r.TotalBoxes == 0))
            areas[row.AreaId].RowsWithoutBoxes++;
        foreach (var item in areas.Values.Concat(rows.Values)) SetAttention(item);
        return new(areas, rows, selected, devices, preview);
    }

    private static int Priority(Item item) => item.AttentionLevel switch
    {
        "critical" => 0, "attention" => 1, "review" => 2, "unknown" => 3, "normal" => 4, _ => 5
    };

    // Operational urgency is separate from whether the area is enabled and the box occupancy.
    private static void SetAttention(Item item)
    {
        var reasons = new List<string>();
        if (item.CriticalAlerts > 0) reasons.Add("critical");
        if (item.OpenAlerts > item.CriticalAlerts) reasons.Add("alerts");
        if (item.UnverifiedSourceAlerts > 0) reasons.Add("verify");
        if (item.UrgentMoltingReviews > 0) reasons.Add("urgent");
        if (item.OfflineDevices > 0) reasons.Add("offline");
        if (item.ErrorDevices > 0) reasons.Add("error");
        if (item.MaintenanceBoxes > 0) reasons.Add("boxes");
        if (item.MaintenanceDevices > 0) reasons.Add("maintenance");
        var needsAttention = reasons.Count > 0;
        if (item.PendingMoltingReviews > item.UrgentMoltingReviews) reasons.Add("review");
        if (item.UnknownDevices > 0) reasons.Add("unknown");
        if (item.TotalDevices == 0) reasons.Add("noDevices");
        item.AttentionReasons = reasons;
        item.AttentionLevel = item.CriticalAlerts > 0 ? "critical"
            : !item.IsActive ? "inactive" : needsAttention ? "attention"
            : item.PendingMoltingReviews > 0 ? "review"
            : item.TotalDevices == 0 || item.UnknownDevices > 0 ? "unknown" : "normal";
    }

    public async Task<DashboardAreaStatusDetailDto> DetailAsync(Guid areaId, Guid? rowId, CancellationToken ct)
    {
        if (areaId == Guid.Empty || rowId == Guid.Empty)
            throw AppException.BadRequest("Mã khu hoặc dãy không hợp lệ.");
        var snapshot = await BuildAsync(areaId, true, ct);
        var area = snapshot.Selected!;
        var item = rowId is Guid key
            ? snapshot.Rows.GetValueOrDefault(key) ?? throw AppException.NotFound("Farming row")
            : area;
        var managers = await (from link in uow.FarmManagerAssignments.Query()
                              join user in uow.Users.Query() on link.ManagerUserId equals user.Id
                              where link.FarmingAreaId == areaId && user.IsActive && user.Role == UserRole.FarmManager
                              orderby user.FullName, user.Id
                              select user.FullName).ReadListAsync(ct);
        const int limit = 5;
        var boxes = item.MaintenanceBoxes == 0 ? [] : await new DashboardCards(uow, [areaId], now)
            .Boxes().Where(b => b.Maintenance && (!rowId.HasValue || b.RowId == rowId))
            .OrderBy(b => b.Code).ThenBy(b => b.Id).Take(limit)
            .Select(b => new DashboardCardRowDto
            {
                Id = b.Id, Code = b.Code, RowCode = b.RowCode, RowId = b.RowId, AreaId = b.AreaId,
                State = "unavailable", ReasonCode = "maintenance"
            }).ReadListAsync(ct);
        var incidents = snapshot.Incidents.Where(a => !rowId.HasValue || a.RowId == rowId)
            .OrderByDescending(a => a.Severity == "Critical").ThenByDescending(a => a.CanAcknowledge)
            .ThenByDescending(a => a.LastOccurredAt).ThenBy(a => a.Id).Take(limit).ToList();
        var issues = snapshot.Devices.Where(d => d.State != "online" && (!rowId.HasValue || d.RowId == rowId))
            .OrderByDescending(d => d.State is "offline" or "error").ThenBy(d => d.Code)
            .ThenBy(d => d.Id).Take(limit).ToList();
        return new(areaId, now, item, area.OpenAlerts - snapshot.Rows.Values.Sum(r => r.OpenAlerts),
            area.TotalDevices - snapshot.Rows.Values.Sum(r => r.TotalDevices), managers, boxes, issues, incidents);
    }
}
