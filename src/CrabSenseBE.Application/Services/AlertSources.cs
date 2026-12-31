using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

// A missing or reassigned source is an unresolved incident, not evidence of recovery.
// Lookups are batched by source type. Never expose device credentials or a new area's data.
internal sealed record AlertSource(string Kind, Guid? AreaId, string? Label = null,
    DateTime? LastSeenAt = null, string? Board = null, Guid? RowId = null,
    Guid? VerifiedId = null, string? Status = null, string? Reason = null, bool? StationLinked = null,
    Guid? BoxId = null)
{
    public bool NeedsVerification => Kind == "verify";

    public bool CanAcknowledge(Alert alert, UserRole? role) =>
        role == UserRole.FarmAdministrator && alert.Status == AlertStatus.Active
        && alert.IncidentType != "crab_molting" && !NeedsVerification;

    public AlertSourceInfo Describe(Alert alert, UserRole? role)
    {
        var blocked = alert.Status switch
        {
            AlertStatus.Acknowledged => "already_acknowledged",
            AlertStatus.InProgress => "in_progress",
            AlertStatus.Recovered or AlertStatus.Resolved => "closed",
            _ when Kind == "molting" => "molting_review",
            _ when NeedsVerification => "verify_source",
            _ => CanAcknowledge(alert, role) ? null : "role_restricted"
        };
        var target = VerifiedId.HasValue && AreaId.HasValue && role == UserRole.FarmAdministrator
            && Kind is "device" or "waterbench" or "kiosk" or "sensor" or "threshold" ? "monitoring" : null;
        return new(Kind, VerifiedId, Board, StationLinked, Status, NeedsVerification ? null : Reason,
            LastSeenAt, NeedsVerification ? Reason ?? "source_unverified" : null, blocked, target);
    }

    private static string Category(Alert a) => a.IncidentType switch
    {
        "device_disconnect" => "device",
        "kiosk_disconnect" => "kiosk",
        "sensor_disconnect" or "sensor_read_error" => "sensor",
        "threshold_violation" => "threshold",
        "tank_empty" or "tank_overflow" or "tank_sensor_conflict" => "tank",
        "rail_capture_failed" or "rail_ai_failed" or "rail_limit" or "rail_motion_fault"
            or "rail_lost" or "capture_gap" => "camera",
        "crab_molting" => "molting",
        _ => "other"
    };

    private static Guid IdOf(Alert a) => Guid.TryParse(a.SourceId, out var id) ? id : Guid.Empty;

    public static async Task<Dictionary<Guid, AlertSource>> ResolveAsync(
        IUnitOfWork uow, IReadOnlyList<Alert> alerts, CancellationToken ct, DateTime? asOf = null)
    {
        var result = alerts.ToDictionary(a => a.Id, a => new AlertSource(Category(a), a.FarmingAreaId));
        var devices = alerts.Where(a => a.IncidentType == "device_disconnect").ToArray();
        var kiosks = alerts.Where(a => a.IncidentType == "kiosk_disconnect").ToArray();
        var sensors = alerts.Where(a => Category(a) is "sensor" or "threshold").ToArray();

        if (devices.Length + kiosks.Length > 0)
            await ResolveConnectionsAsync(uow, devices, kiosks, result, asOf ?? DateTime.UtcNow, ct);

        if (sensors.Length > 0)
            await ResolveSensorsAsync(uow, sensors, result, asOf ?? DateTime.UtcNow, ct);
        var equipment = alerts.Where(a => Category(a) is "tank" or "camera").ToArray();
        if (equipment.Length > 0)
            await ResolveEquipmentAsync(uow, equipment, result, ct);
        return result;
    }

    private static async Task ResolveConnectionsAsync(IUnitOfWork uow, Alert[] alerts, Alert[] kioskAlerts,
        Dictionary<Guid, AlertSource> result, DateTime now, CancellationToken ct)
    {
        var ids = alerts.Select(IdOf).Where(id => id != Guid.Empty).Distinct().ToArray();
        var rows = ids.Length == 0 ? [] : await (from d in uow.Devices.Query().AsNoTracking()
            where ids.Contains(d.Id)
            join row in uow.FarmingRows.Query() on d.FarmingRowId equals (Guid?)row.Id into matches
            from r in matches.DefaultIfEmpty()
            select new
            {
                Device = new Device { Id = d.Id, DeviceCode = d.DeviceCode, Name = d.Name,
                    FarmingAreaId = d.FarmingAreaId, FarmingRowId = d.FarmingRowId, KioskId = d.KioskId,
                    LastSeenAt = d.LastSeenAt, EdgeState = d.EdgeState, FirmwareVersion = d.FirmwareVersion,
                    Status = d.Status, DeviceType = d.DeviceType, CameraProbedAt = d.CameraProbedAt,
                    WaterBenchCameraStationId = d.WaterBenchCameraStationId },
                Camera = CameraConfiguration.IsCamera(d.DeviceType, d.StreamUrl, d.SnapshotUrl),
                RowArea = r == null ? null : (Guid?)r.FarmingAreaId
            }).ReadListAsync(ct);
        var byId = rows.ToDictionary(x => x.Device.Id);
        var devices = rows.Select(x => x.Device).ToArray();
        var cameras = rows.Where(x => x.Camera).Select(x => x.Device.Id).ToArray();
        Dictionary<Guid, Guid?> agents = cameras.Length == 0 ? [] : (await uow.CameraRecordingAgents.Query()
            .Where(x => cameras.Contains(x.DeviceId)).Select(x => new { x.DeviceId, x.KioskId }).ReadListAsync(ct))
            .ToDictionary(x => x.DeviceId, x => (Guid?)x.KioskId);
        var kioskIds = devices.Select(d => d.KioskId).Concat(agents.Values).OfType<Guid>()
            .Concat(kioskAlerts.Select(IdOf)).Distinct().ToArray();
        Dictionary<Guid, FarmKiosk> kiosks = kioskIds.Length == 0 ? [] : (await uow.FarmKiosks.Query().AsNoTracking()
            .Where(k => kioskIds.Contains(k.Id) && k.Status != "Revoked" && k.Status != "Created")
            .Select(k => new FarmKiosk { Id = k.Id, Code = k.Code, FarmingAreaId = k.FarmingAreaId,
                LastSeenAt = k.LastSeenAt, Status = k.Status }).ReadListAsync(ct)).ToDictionary(k => k.Id);
        var policy = await DeviceConnectionPolicy.LoadAsync(uow, [.. ids, .. kioskIds], ct);
        var losses = devices.Any(d => d.FirmwareVersion == "waterbench-wifi-onboarding")
            ? await DeviceConnectionPolicy.PeerLossesAsync(uow.ControllerEvents.Query(), devices, ct) : [];
        var stations = kioskIds.Length == 0 || !devices.Any(d => BoardOf(d) != null) ? [] :
            await uow.WaterBenchStations.Query().Where(w => w.RevokedAt == null && kioskIds.Contains(w.KioskId))
                .Select(w => new { w.KioskId, w.MasterHardwareId, w.SlaveHardwareId }).ReadListAsync(ct);
        foreach (var a in alerts)
        {
            if (a.SourceType != "Device" || !byId.TryGetValue(IdOf(a), out var row))
            {
                result[a.Id] = new("verify", a.FarmingAreaId, Reason: "source_not_found");
                continue;
            }
            var d = row.Device;
            if (a.FarmingAreaId is not Guid area || (d.FarmingAreaId ?? row.RowArea) != area ||
                d.FarmingRowId.HasValue && row.RowArea != area || d.EdgeState is not ("Approved" or "Online"))
            {
                result[a.Id] = new("verify", a.FarmingAreaId);
                continue;
            }
            var board = BoardOf(d);
            var kioskId = row.Camera ? agents.GetValueOrDefault(d.Id) : d.KioskId;
            var kiosk = kiosks.GetValueOrDefault(kioskId ?? Guid.Empty);
            var upstream = kiosk?.FarmingAreaId == area ? policy.KioskStatus(kiosk, now) : null;
            var loss = losses.GetValueOrDefault(d.Id);
            var timeout = DeviceConnectionPolicy.IsBenchCamera(d) ? policy.DeviceTimeout(d) :
                policy.Timeout(row.Camera ? "camera" : "controller", d.Id);
            var status = DeviceConnectionPolicy.Status(d, now, timeout, loss);
            bool? linked = board == null ? null : upstream != null && stations.Any(w => w.KioskId == kioskId &&
                d.DeviceCode.Equals(board == "Master" ? "waterbench-master-" + w.MasterHardwareId :
                    "waterbench-slave-" + w.SlaveHardwareId, StringComparison.OrdinalIgnoreCase));
            result[a.Id] = new(board == null ? "device" : "waterbench", area,
                string.IsNullOrWhiteSpace(d.Name) ? d.DeviceCode : d.Name, d.LastSeenAt, board, d.FarmingRowId,
                d.Id, status, DeviceConnectionPolicy.Reason(status, upstream, d, loss, now), linked);
        }
        foreach (var a in kioskAlerts)
        {
            if (a.SourceType != "Kiosk" || !kiosks.TryGetValue(IdOf(a), out var k) || a.FarmingAreaId != k.FarmingAreaId)
            {
                result[a.Id] = new("verify", a.FarmingAreaId);
                continue;
            }
            var status = policy.KioskStatus(k, now);
            result[a.Id] = new("kiosk", k.FarmingAreaId, k.Code, k.LastSeenAt, VerifiedId: k.Id, Status: status,
                Reason: status == "Offline" ? "heartbeat_timeout" : status == "Unknown" ? "no_verified_heartbeat" : null);
        }
    }

    private static string? BoardOf(Device device) =>
        device.DeviceCode.StartsWith("waterbench-master-", StringComparison.OrdinalIgnoreCase) ? "Master" :
        device.DeviceCode.StartsWith("waterbench-slave-", StringComparison.OrdinalIgnoreCase) ? "Slave" : null;

    private sealed record Equipment(Guid Id, Guid? AreaId, string Code, Guid? RowId, Guid? BoxId = null);

    private static async Task ResolveEquipmentAsync(IUnitOfWork uow, Alert[] alerts,
        Dictionary<Guid, AlertSource> result, CancellationToken ct)
    {
        // The rail service records capture failures against boxes and AI failures against media.
        foreach (var group in alerts.GroupBy(a => a.IncidentType switch
        {
            "rail_capture_failed" => "Box",
            "rail_ai_failed" => "MediaAsset",
            _ => Category(a) == "tank" ? "RasComponent" : "CameraRail"
        }))
        {
            var ids = group.Select(IdOf).Where(id => id != Guid.Empty).Distinct().ToArray();
            var query = group.Key switch
            {
                "RasComponent" => from c in uow.RasComponents.Query()
                                  join w in uow.WaterSystems.Query() on c.WaterSystemId equals w.Id
                                  where ids.Contains(c.Id)
                                  select new Equipment(c.Id, w.FarmingAreaId, c.Code, null, null),
                "Box" => from b in uow.Boxes.Query()
                         join row in uow.FarmingRows.Query() on b.FarmingRowId equals row.Id
                         where ids.Contains(b.Id)
                         select new Equipment(b.Id, row.FarmingAreaId, b.Code, row.Id, b.Id),
                "MediaAsset" => from m in uow.MediaAssets.Query()
                                join b in uow.Boxes.Query() on m.BoxId equals (Guid?)b.Id
                                join row in uow.FarmingRows.Query() on b.FarmingRowId equals row.Id
                                where ids.Contains(m.Id)
                                select new Equipment(m.Id, row.FarmingAreaId, b.Code, row.Id, b.Id),
                _ => uow.CameraRails.Query().Where(r => ids.Contains(r.Id) && r.IsEnabled)
                    .Select(r => new Equipment(r.Id, r.FarmingAreaId, r.Code, r.FarmingRowId, null))
            };
            var byId = (await query.ReadListAsync(ct)).ToDictionary(e => e.Id);
            foreach (var a in group)
                result[a.Id] = a.SourceType == group.Key && byId.TryGetValue(IdOf(a), out var source)
                    && source.AreaId.HasValue && source.AreaId == a.FarmingAreaId
                    ? new(Category(a), source.AreaId, source.Code, RowId: source.RowId, VerifiedId: source.Id, BoxId: source.BoxId)
                    : new("verify", a.FarmingAreaId);
        }
    }

    private static async Task ResolveSensorsAsync(IUnitOfWork uow, Alert[] alerts,
        Dictionary<Guid, AlertSource> result, DateTime now, CancellationToken ct)
    {
        var ids = alerts.Select(a => a.SensorId ?? IdOf(a)).Distinct().ToArray();
        var sensors = await uow.Sensors.Query().AsNoTracking().Where(s => ids.Contains(s.Id)).ReadListAsync(ct);
        var byId = sensors.ToDictionary(s => s.Id);
        var deviceIds = sensors.Select(s => s.DeviceId).OfType<Guid>().Distinct().ToArray();
        var devices = deviceIds.Length == 0 ? new List<Device>() : await uow.Devices.Query()
            .Where(d => deviceIds.Contains(d.Id) && d.EdgeState != "Revoked" && d.EdgeState != "Rejected"
                && d.EdgeState != "Pending" && d.EdgeState != "Unprovisioned")
            .Select(d => new Device { Id = d.Id, FarmingAreaId = d.FarmingAreaId, FarmingRowId = d.FarmingRowId })
            .ReadListAsync(ct);
        var parent = devices.ToDictionary(d => d.Id);
        var rowIds = sensors.Select(s => s.FarmingRowId).Concat(devices.Select(d => d.FarmingRowId))
            .OfType<Guid>().Distinct().ToArray();
        Dictionary<Guid, Guid?> rows = rowIds.Length == 0 ? [] : (await uow.FarmingRows.Query()
            .Where(r => rowIds.Contains(r.Id)).Select(r => new { r.Id, r.FarmingAreaId }).ReadListAsync(ct))
            .ToDictionary(r => r.Id, r => (Guid?)r.FarmingAreaId);
        var componentIds = sensors.Select(s => s.RasComponentId).OfType<Guid>().Distinct().ToArray();
        Dictionary<Guid, Guid?> components = componentIds.Length == 0 ? [] : (await uow.RasComponents.Query()
            .Where(r => componentIds.Contains(r.Id)).Select(r => new { r.Id, r.WaterSystemId }).ReadListAsync(ct))
            .ToDictionary(r => r.Id, r => (Guid?)r.WaterSystemId);
        var systemIds = sensors.Select(s => s.WaterSystemId).Concat(components.Values).OfType<Guid>().Distinct().ToArray();
        Dictionary<Guid, Guid?> systems = systemIds.Length == 0 ? [] : (await uow.WaterSystems.Query()
            .Where(w => systemIds.Contains(w.Id)).Select(w => new { w.Id, w.FarmingAreaId }).ReadListAsync(ct))
            .ToDictionary(w => w.Id, w => w.FarmingAreaId);

        foreach (var a in alerts)
        {
            result[a.Id] = new("verify", a.FarmingAreaId);
            if (!byId.TryGetValue(a.SensorId ?? IdOf(a), out var sensor) || !sensor.IsActive
                || (a.SourceType != null && a.SourceType != "Sensor")
                || (a.SourceId != null && IdOf(a) != sensor.Id)) continue;
            var location = await SensorHistoryScope.ResolveFromSnapshotAsync(sensor,
                parent.GetValueOrDefault(sensor.DeviceId ?? Guid.Empty),
                id => rows.GetValueOrDefault(id), id => systems.GetValueOrDefault(id),
                id => components.GetValueOrDefault(id));
            var area = a.FarmingAreaId ?? systems.GetValueOrDefault(sensor.WaterSystemId ?? Guid.Empty);
            if (location != null && location.AreaId == area)
                result[a.Id] = new(Category(a), area, sensor.SensorCode, sensor.LastSeenAt, RowId: location.RowId,
                    VerifiedId: sensor.Id, Status: DeviceConnectionPolicy.Fresh(sensor.LastSeenAt,
                        now, sensor.DisconnectTimeoutSeconds ?? 900));
        }
    }
}
