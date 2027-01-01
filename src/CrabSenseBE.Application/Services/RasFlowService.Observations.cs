using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CrabSenseBE.Application.Services;

public partial class RasFlowService
{
    private async Task<ILookup<Guid, RasOutputDto>> InputPortsAsync(Guid areaId, Guid[] ids, CancellationToken ct)
    {
        var ports = await (from port in _uow.ControllerPorts.Query()
                           join device in _uow.Devices.Query() on port.DeviceId equals device.Id
                           where device.FarmingAreaId == areaId && ids.Contains(device.Id)
                               && port.ConfigVersion > 0 && port.ConfigVersion == device.CapabilityVersion
                               && port.IsPresent && port.PortType == "DIGITAL_INPUT"
                               && port.Channel >= 1 && port.Channel <= 32 && port.CommissioningStatus != "Disabled"
                           orderby port.Channel
                           select new { device.Id, PortId = port.Id, port.PortCode, port.SensorCode,
                               Channel = port.Channel!.Value, port.ConfigVersion }).ToListAsync(ct);
        var sensors = await _uow.Sensors.FindAsync(s => s.DeviceId.HasValue && ids.Contains(s.DeviceId.Value)
            && s.IsActive, ct);
        var latest = await _uow.WaterMeasurements.LatestBySensorAsync(sensors.Select(s => s.Id), ct);
        var now = DateTime.UtcNow;
        return ports.Select(p =>
        {
            var matching = sensors.Where(s => s.DeviceId == p.Id &&
                (s.ControllerPortId == p.PortId || s.ControllerPortId == null &&
                    p.SensorCode != null && s.SensorCode == p.SensorCode)).ToArray();
            var reading = matching.Length == 1 ? latest.GetValueOrDefault(matching[0].Id) : null;
            var at = reading?.MeasuredAt;
            // Preserve the last measured contact state when a float has not
            // changed or its next scheduled sample is delayed. Clients use
            // LastReportedAt to distinguish a current value from a last-known one.
            bool? on = at.HasValue && at.Value <= now.AddSeconds(5) &&
                reading!.DataQuality is not ("Backfill" or "Unknown") ? reading.Value >= 0.5m : null;
            return new { p.Id, Input = new RasOutputDto(p.PortId, p.PortCode, p.Channel,
                p.ConfigVersion, on, at) };
        }).ToLookup(x => x.Id, x => x.Input);
    }

    // These are read-only taps on the Edge V2 inventory. A pending output may
    // report state without being commissioned for commands.
    private async Task<ILookup<Guid, RasOutputDto>> ObservationPortsAsync(
        Guid areaId, Guid[] ids, CancellationToken ct)
    {
        var ports = await (from port in _uow.ControllerPorts.Query()
                           join device in _uow.Devices.Query() on port.DeviceId equals device.Id
                           where device.FarmingAreaId == areaId && ids.Contains(device.Id)
                               && port.ConfigVersion > 0 && port.ConfigVersion == device.CapabilityVersion
                               && port.IsPresent && port.PortType == "DIGITAL_OUTPUT"
                               && port.Channel >= 1 && port.Channel <= 32 && port.CommissioningStatus != "Disabled"
                           orderby port.Channel
                           select new { device.Id, Output = new RasOutputDto(port.Id, port.PortCode,
                               port.Channel!.Value, port.ConfigVersion, null, null) }).ToListAsync(ct);
        return ports.ToLookup(x => x.Id, x => x.Output);
    }

    private async Task ValidateObservationPortsAsync(Guid areaId, SetRasControllerRequest request,
        IReadOnlyDictionary<Guid, RasEquipment> machines, CancellationToken ct)
    {
        if (!request.Equipment.Any(e => e.ObservationPortId.HasValue || e.ObservationConfigVersion.HasValue)) return;
        if (request.ControllerDeviceId is not Guid controllerId)
            throw AppException.BadRequest("Cổng theo dõi phải thuộc bộ điều khiển đã chọn.");

        var ports = (await ObservationPortsAsync(areaId, [controllerId], ct))[controllerId].ToDictionary(p => p.Id);
        var used = new HashSet<Guid>();
        // One signal for the whole Drum, even though it has two separate meshes.
        foreach (var group in request.Equipment.GroupBy(e =>
        {
            var machine = machines[e.EquipmentId];
            return machine.Type is "DRUM_MOTOR" or "WASH_PUMP" ? machine.RasComponentId : machine.Id;
        }))
        {
            var first = group.First();
            if (group.Any(e => e.ObservationPortId != first.ObservationPortId ||
                               e.ObservationConfigVersion != first.ObservationConfigVersion))
                throw AppException.BadRequest("Drum dùng chung một cổng theo dõi cho mô-tơ và bơm rửa.");
            if (first.ObservationPortId is null && first.ObservationConfigVersion is null) continue;
            if (first.ObservationPortId is not Guid id || !ports.TryGetValue(id, out var output) ||
                first.ObservationConfigVersion != output.ConfigVersion)
                throw AppException.Conflict("Cổng theo dõi không khả dụng hoặc đã đổi cấu hình. Hãy chọn lại cổng.");
            if (!used.Add(id))
                throw AppException.BadRequest("Cổng theo dõi đã được chọn cho máy khác.");
        }
    }

    public async Task<ApiResponse<RasEquipmentStatusDto>> GetEquipmentStatusAsync(
        Guid areaId, Guid waterSystemId, CancellationToken ct = default)
    {
        await _areas.EnsureReadAsync(areaId, ct);
        if (!await _uow.WaterSystems.AnyAsync(w => w.Id == waterSystemId && w.FarmingAreaId == areaId, ct))
            throw AppException.NotFound("Hệ thống tuần hoàn");

        var result = await RasEquipmentSignals.ReadAsync(_uow, _configuration, areaId, waterSystemId, ct);
        return ApiResponse<RasEquipmentStatusDto>.Ok(new RasEquipmentStatusDto(areaId, waterSystemId, result));
    }
}

// The picker is observational. Control additionally requires the physical mapping
// made by the platform administrator on exactly this RAS component.
internal static class RasEquipmentSignals
{
    internal static async Task<RasMachineState[]> ReadAsync(IUnitOfWork _uow, IConfiguration? configuration,
        Guid areaId, Guid waterSystemId, CancellationToken ct, bool includeCommands = true)
    {
        var rows = await (from machine in _uow.RasEquipment.Query()
                          join node in _uow.RasComponents.Query() on machine.RasComponentId equals node.Id
                          join system in _uow.WaterSystems.Query() on node.WaterSystemId equals system.Id
                          join board in _uow.Devices.Query() on machine.ControllerDeviceId equals (Guid?)board.Id
                          join output in _uow.ControllerPorts.Query()
                              on new { Board = board.Id, Id = machine.ObservationPortId }
                              equals new { Board = output.DeviceId, Id = (Guid?)output.Id } into matches
                          from p in matches.DefaultIfEmpty()
                          where node.WaterSystemId == waterSystemId && board.FarmingAreaId == areaId
                              && system.FarmingAreaId == areaId
                          select new
                          {
                              machine.Id, Controller = board.Id, board.Status, board.EdgeState, board.CapabilityVersion,
                              machine.ObservationPortId, machine.ObservationConfigVersion,
                              machine.ControlPortId, machine.ControlConfigVersion,
                              MachineType = machine.Type, ComponentType = node.Type, node.HasRelay,
                              node.RelayDeviceId, node.RelayChannel, node.ControllerPortId, node.ControlMode,
                              board.DeviceCode, Channel = p == null ? null : p.Channel,
                              Verified = p != null && (p.CommissioningStatus == "Verified" ||
                                  board.DeviceCode == "CrabSense-SIM1" && board.HardwareModel == "ESP32-V1-SIM" &&
                                  p.CommissioningStatus == "Simulated"),
                              ValidPort = p != null && p.IsPresent && p.ConfigVersion == board.CapabilityVersion &&
                                  p.PortType == "DIGITAL_OUTPUT" && p.Channel >= 1 && p.Channel <= 32 &&
                                  p.CommissioningStatus != "Disabled",
                              On = p == null ? null : p.ReportedOn,
                              Seen = p == null ? null : (DateTime?)p.LastReportedAt
                          }).ToListAsync(ct);
        var codes = rows.Where(r => r.ValidPort && (r.HasRelay || r.ControlPortId.HasValue))
            .Select(r => r.DeviceCode).Distinct().ToArray();
        var recent = includeCommands && codes.Length > 0
            ? await RecentCommandsAsync(_uow, codes, ct) : [];
        var now = DateTime.UtcNow;
        var ttl = TimeSpan.FromSeconds(Math.Clamp(configuration?.GetValue("RasAutomation:RelayStateTimeoutSeconds", 30) ?? 30, 5, 300));
        var tolerance = TimeSpan.FromSeconds(Math.Clamp(configuration?.GetValue("RasAutomation:FutureTimestampToleranceSeconds", 5) ?? 5, 0, 60));
        return rows.Select(r =>
        {
            var reading = new RasMachineState(r.Id, r.Controller, r.ObservationPortId, r.ObservationConfigVersion, "unmapped")
                { DeviceCode = r.DeviceCode, Channel = r.Channel };
            if (r.EdgeState is not ("Approved" or "Online" or "Offline") || r.Status is DeviceStatus.Maintenance or DeviceStatus.Error)
                return reading with { State = "unavailable" };
            if (!r.ObservationPortId.HasValue) return reading;
            if (!r.ValidPort || r.ObservationConfigVersion != r.CapabilityVersion)
                return reading with { State = "config_changed" };
            if (r.Status != DeviceStatus.Online || r.EdgeState == "Offline")
                return reading with
                {
                    State = "offline",
                    // Display the last real observation without restoring a live on/off state.
                    ReportedAt = r.On.HasValue && r.Seen is DateTime observed && observed <= now + tolerance
                        ? observed : null
                };
            if (!r.On.HasValue || r.Seen is not DateTime at || at > now + tolerance)
                return reading with { State = "unknown" };
            var remaining = ttl - (now - at);
            if (remaining <= TimeSpan.Zero) return reading with { State = "stale", ReportedAt = at };
            var channel = r.Channel?.ToString(System.Globalization.CultureInfo.InvariantCulture);
            bool legacyBound = r.HasRelay && r.RelayDeviceId == r.Controller &&
                r.ControllerPortId == r.ObservationPortId && channel != null && r.RelayChannel == channel &&
                RasFlowService.ControllerGroup(r.ComponentType, r.MachineType) != null;
            bool equipmentBound = r.ControlPortId.HasValue && r.ControlPortId == r.ObservationPortId &&
                r.ControlConfigVersion == r.CapabilityVersion;
            bool bound = legacyBound || equipmentBound;
            var state = r.On.Value ? "on" : "off";
            var command = bound ? recent.FirstOrDefault(c => c.DeviceCode == r.DeviceCode &&
                (c.Channel == channel || c.Command == "alloff") && c.InventoryRevision == r.CapabilityVersion) : null;
            var last = command?.Describe(state, at, now, ttl);
            var control = HardwareControlGuard.IsRelayDisabled(configuration, r.DeviceCode) ? "locked" :
                !bound ? "unbound" : !r.Verified ? "unverified"
                : string.Equals(r.ControlMode, "auto", StringComparison.OrdinalIgnoreCase) ? "auto"
                : last?.Status is "pending" or "delivered" or "awaiting_report" ? "busy" : "ready";
            return reading with { State = state, ReportedAt = at, Control = control, LastCommand = last,
                ValidForMs = (int)Math.Min(ttl.TotalMilliseconds, remaining.TotalMilliseconds) };
        }).ToArray();
    }

    // Limit frequent scene polls to in-flight commands and recent outcomes on
    // the linked board. Never download the command history or the lease data.
    private static async Task<List<RecentCommand>> RecentCommandsAsync(IUnitOfWork uow, string[] codes, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var cutoff = now.AddMinutes(-1);
        return await uow.EdgeCommands.Query().AsNoTracking()
            .Where(c => codes.Contains(c.DeviceCode) && (c.CreatedAt >= cutoff || c.AcknowledgedAt >= cutoff
                || ((c.Status == "pending" || c.Status == "delivered") && c.ExpiresAt > now)))
            .OrderByDescending(c => (c.Status == "pending" || c.Status == "delivered") && c.ExpiresAt > now)
            .ThenByDescending(c => c.CommandSequence).ThenByDescending(c => c.CreatedAt)
            .Select(c => new RecentCommand(c.DeviceCode, c.Channel, c.InventoryRevision, c.Id, c.Command,
                c.Status, c.CreatedAt, c.ExpiresAt, c.AcknowledgedAt)).ToListAsync(ct);
    }

    private record RecentCommand(string DeviceCode, string? Channel, long? InventoryRevision, Guid Id,
        string Command, string Status, DateTime CreatedAt, DateTime ExpiresAt, DateTime? AcknowledgedAt)
    {
        public RasOutputCommand Describe(string state, DateTime observed, DateTime now, TimeSpan timeout)
        {
            var target = Command == "alloff" ? "off" : Command;
            var outcome = Status switch
            {
                "pending" or "delivered" when ExpiresAt <= now => "timedout",
                "acknowledged" when observed < (AcknowledgedAt ?? CreatedAt)
                    => now - (AcknowledgedAt ?? CreatedAt) >= timeout ? "timedout" : "awaiting_report",
                "acknowledged" => state == target ? "confirmed" : "mismatch",
                _ => Status
            };
            return new RasOutputCommand(Id, target, outcome, CreatedAt);
        }
    }
}
