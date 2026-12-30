using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CrabSenseBE.Application.Services;

public sealed class DashboardRasEquipmentService(IUnitOfWork uow, ICurrentUserService user,
    IConfiguration configuration)
{
    private sealed record Machine(Guid Id, Guid SystemId, Guid NodeId, string Location,
        string NodeType, string Type, string Name, Guid? Board, Guid? Port, int? Revision, string? PortCode)
    {
        public string? Group => RasFlowService.ControllerGroup(NodeType, Type);
    }

    private sealed record BoardInfo(string? Name, string Code, string Connection);
    private sealed record Incident(Guid Id, string? Kind, string? Source);

    public async Task<DashboardRasEquipmentDto> ReadAsync(Guid areaId, CancellationToken ct)
    {
        var scope = new FarmAreaScope(uow, user);
        if ((await scope.CurrentUserAsync(ct))?.Role != UserRole.FarmAdministrator)
            throw AppException.Forbidden();
        if (areaId == Guid.Empty)
            throw AppException.BadRequest("Chọn một khu nuôi để xem thiết bị RAS.");
        await scope.EnsureAsync(areaId, manage: true, ct);

        var systems = uow.WaterSystems.Query().Where(w => w.FarmingAreaId == areaId &&
            w.IsActive && w.Type != null && w.Type.ToUpper() == "RAS");
        var inventory = await (from system in systems
                               join node in uow.RasComponents.Query() on system.Id equals node.WaterSystemId
                               join machine in uow.RasEquipment.Query() on node.Id equals machine.RasComponentId
                               join output in uow.ControllerPorts.Query() on machine.ObservationPortId equals (Guid?)output.Id into ports
                               from port in ports.DefaultIfEmpty()
                               orderby system.Id, node.Position, node.Id, machine.Id
                               select new Machine(machine.Id, system.Id, node.Id, node.Name,
                                   node.Type, machine.Type, machine.Name, machine.ControllerDeviceId,
                                   machine.ObservationPortId, machine.ObservationConfigVersion,
                                   port != null && port.DeviceId == machine.ControllerDeviceId ? port.PortCode : null))
            .ToListAsync(ct);

        // Hidden equipment can still conflict with a pump's physical output.
        var sharedPorts = inventory.Where(m => m.Port.HasValue).GroupBy(m => m.Port)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var pumps = inventory.Where(m => m.Group is "SKIMMER" or "SOURCE_PUMP" or "SETTLING_PUMP").ToArray();
        var boardIds = pumps.Select(p => p.Board).OfType<Guid>().Distinct().ToArray();
        var boards = await BoardsAsync(areaId, boardIds, ct);
        var signals = new Dictionary<Guid, RasMachineState>();
        foreach (var id in pumps.Where(p => p.Board.HasValue).Select(p => p.SystemId).Distinct())
        {
            var readings = await RasEquipmentSignals.ReadAsync(uow, configuration, areaId, id, ct,
                includeCommands: false);
            foreach (var reading in readings) signals[reading.EquipmentId] = reading;
        }

        List<Incident> incidents = pumps.Length == 0 ? [] : await AlertService.Open(uow.Alerts.Query())
            .Where(a => a.FarmingAreaId == areaId && (
                (a.SourceType == "Device" && a.IncidentType == "device_disconnect") ||
                (a.SourceType == "RasComponent" && (a.IncidentType == "tank_empty" ||
                    a.IncidentType == "tank_overflow" || a.IncidentType == "tank_sensor_conflict"))))
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new Incident(a.Id, a.SourceType, a.SourceId)).ToListAsync(ct);
        var alerts = incidents.Where(a => Guid.TryParse(a.Source, out _))
            .ToLookup(a => (a.Kind, Guid.Parse(a.Source!)), a => a.Id);

        var rows = pumps.Select(p => Describe(p, signals.GetValueOrDefault(p.Id),
                p.Board is Guid boardId ? boards.GetValueOrDefault(boardId) : null,
                sharedPorts.Contains(p.Port), alerts))
            .OrderBy(r => r.State switch { "offline" => 0, "on" or "off" => 2, _ => 1 })
            .ThenBy(r => r.Group switch { "SKIMMER" => 0, "SOURCE_PUMP" => 1, _ => 2 })
            .ToArray();
        var on = rows.Count(r => r.State == "on");
        var off = rows.Count(r => r.State == "off");
        var offline = rows.Count(r => r.State == "offline");
        var configured = rows.Count(r => r.State is "on" or "off" or "offline" or "stale" or "unknown");
        var summary = new DashboardRasSummary(pumps.Length, rows.Length, configured,
            on, off, offline, rows.Length - on - off - offline);
        return new(areaId, inventory.Count > 0 || await systems.AnyAsync(ct), summary, rows)
            { AsOfUtc = DateTime.UtcNow };
    }

    private async Task<Dictionary<Guid, BoardInfo>> BoardsAsync(Guid areaId, Guid[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return [];
        var now = DateTime.UtcNow;
        var devices = await new FarmDeviceInventory(uow, [areaId], now).Scope()
            .Where(x => ids.Contains(x.Device.Id) && x.Device.FarmingAreaId == areaId &&
                (x.Device.EdgeState == "Approved" || x.Device.EdgeState == "Online" || x.Device.EdgeState == "Offline"))
            .Select(x => new Device
            {
                Id = x.Device.Id, Name = x.Device.Name, DeviceCode = x.Device.DeviceCode,
                EdgeState = x.Device.EdgeState, Status = x.Device.Status, LastSeenAt = x.Device.LastSeenAt,
                FirmwareVersion = x.Device.FirmwareVersion
            }).ToListAsync(ct);
        var policy = await DeviceConnectionPolicy.LoadAsync(uow, ids, ct);
        var losses = await DeviceConnectionPolicy.PeerLossesAsync(uow.ControllerEvents.Query(), devices, ct);
        return devices.ToDictionary(d => d.Id, d => new BoardInfo(d.Name, d.DeviceCode,
            DeviceConnectionPolicy.Status(d, now, policy.Timeout("controller", d.Id),
                losses.GetValueOrDefault(d.Id)).ToLowerInvariant()));
    }

    private static DashboardRasGroup Describe(Machine pump, RasMachineState? sample,
        BoardInfo? board, bool sharedPort, ILookup<(string?, Guid), Guid> alerts)
    {
        var tankAlerts = alerts[("RasComponent", pump.NodeId)];
        var related = board != null && pump.Board is Guid id
            ? tankAlerts.Concat(alerts[("Device", id)]).Distinct().ToArray() : tankAlerts.ToArray();
        DashboardRasGroup Row(string state, bool validPort = false) =>
            new(pump.Id, pump.Group!, pump.Name, pump.Location, state,
                validPort ? sample?.ReportedAt : null, state is "on" or "off" ? sample?.ValidForMs : null,
                board?.Name, board?.Code, validPort ? pump.PortCode : null, validPort ? sample?.Channel : null,
                board?.Connection ?? "unknown", related);

        if (!pump.Board.HasValue) return Row("unlinked");
        if (board == null || sample == null) return Row("unavailable");
        // Reject concurrent reassignment, invalid mappings and ports reused by another machine.
        if (sharedPort || sample.ControllerDeviceId != pump.Board || sample.PortId != pump.Port ||
            sample.ConfigVersion != pump.Revision || sample.State == "config_changed") return Row("config_changed");
        if (sample.State is "unmapped" or "unavailable") return Row(sample.State);
        if (board.Connection == "offline") return Row("offline", true);
        // A fresh heartbeat can precede the update of the board's cached status.
        // Wait for a usable output before claiming the pump is on or off again.
        if (board.Connection != "online" || sample.State == "offline") return Row("unknown", true);
        return Row(sample.State, true);
    }
}
