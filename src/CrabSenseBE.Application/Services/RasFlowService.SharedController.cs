using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Domain;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public partial class RasFlowService
{
    // Farm administrators select the board that is already attached to a Kiosk in
    // their area. Port-to-machine wiring remains a separate platform operation.
    public Task<ApiResponse<RasFlowDiagramDto>> SelectFarmControllerAsync(
        Guid areaId, SelectFarmRasControllerRequest req, CancellationToken ct = default)
        => ChangeStructureAsync(areaId, async (ws, token) =>
        {
            if (req.KioskId == Guid.Empty || req.ControllerDeviceId == Guid.Empty)
                throw AppException.BadRequest("Chọn Kiosk và Controller trong khu.");
            if (ws.ControllerDeviceId != req.ExpectedControllerDeviceId)
                throw AppException.Conflict("Controller của hệ RAS đã thay đổi. Hãy tải lại.");
            var kiosk = await _uow.FarmKiosks.GetByIdAsync(req.KioskId, token);
            if (kiosk is null || kiosk.FarmingAreaId != areaId || kiosk.Status == "Revoked")
                throw AppException.Conflict("Kiosk không còn khả dụng trong khu này.");
            var board = await _uow.Devices.GetByIdAsync(req.ControllerDeviceId, token);
            if (board is null || board.FarmingAreaId != areaId || board.KioskId != kiosk.Id ||
                (await EquipmentControllersAsync(areaId, [board.Id], token)).Count != 1)
                throw AppException.Conflict("Controller chưa được gắn vào Kiosk đã chọn.");
            if (await _uow.WaterSystems.AnyAsync(
                system => system.Id != ws.Id && system.ControllerDeviceId == board.Id, token))
                throw AppException.Conflict("Controller đã thuộc hệ RAS khác.");

            var nodes = await _uow.RasComponents.Query().Where(n => n.WaterSystemId == ws.Id)
                .Select(n => n.Id).ToArrayAsync(token);
            var machines = await _uow.RasEquipment.Query().AsTracking()
                .Where(e => nodes.Contains(e.RasComponentId)).ToListAsync(token);
            if (machines.Any(e => e.ControlPortId.HasValue && e.ControllerDeviceId != board.Id))
                throw AppException.Conflict("Hệ đang có SSR gắn với Controller khác. Hãy gỡ kênh cũ trước.");
            if (ws.ControllerDeviceId == board.Id) return;
            foreach (var machine in machines)
            {
                machine.ControllerDeviceId = board.Id;
                if (machine.ControlPortId is null)
                {
                    machine.ObservationPortId = null;
                    machine.ObservationConfigVersion = null;
                }
            }
            ws.ControllerDeviceId = board.Id;
            _uow.WaterSystems.Update(ws);
            var actor = await _areas.CurrentUserAsync(token);
            if (actor is not null)
                await _uow.OperationLogs.AddAsync(new OperationLog
                {
                    UserId = actor.Id, Action = "SelectFarmRasController", EntityType = "WaterSystem",
                    EntityId = ws.Id, Details = $"area={areaId:N} kiosk={kiosk.Id:N} controller={board.Id:N}"
                }, token);
        }, ct);

    // One board for five RAS functions. Both Drum drives belong to the same group.
    // Never infer membership from labels, speed settings, or the order of the tanks.
    internal static string? ControllerGroup(string component, string equipment) => (component, equipment) switch
    {
        (RasComponentCatalog.SourceTank, RasComponentCatalog.Pump) => "SOURCE_PUMP",
        (RasComponentCatalog.SettlingTank, RasComponentCatalog.Pump) => "SETTLING_PUMP",
        (RasComponentCatalog.Biofilter, "AIR_PUMP") => "AERATION",
        (RasComponentCatalog.Skimmer, "SKIMMER_PUMP") => "SKIMMER",
        (RasComponentCatalog.Filter, "DRUM_MOTOR" or "WASH_PUMP") => "DRUM",
        _ => null
    };

    public async Task<ApiResponse<IReadOnlyList<RasControllerDto>>> ListEquipmentControllersAsync(
        Guid areaId, CancellationToken ct = default)
    {
        await _areas.EnsureReadAsync(areaId, ct);
        var boards = await EquipmentControllersAsync(areaId, null, ct);
        if (boards.Count == 0) return ApiResponse<IReadOnlyList<RasControllerDto>>.Ok(boards);
        var outputs = await ObservationPortsAsync(areaId, boards.Select(b => b.Id).ToArray(), ct);
        var inputs = await InputPortsAsync(areaId, boards.Select(b => b.Id).ToArray(), ct);
        return ApiResponse<IReadOnlyList<RasControllerDto>>.Ok(boards
            .Select(b => b with { Outputs = outputs[b.Id].ToArray(), Inputs = inputs[b.Id].ToArray() }).ToArray());
    }

    // The picker, submission and diagram use identical eligibility rules. Select only
    // inventory metadata, never credentials, addresses or camera URLs.
    private async Task<IReadOnlyList<RasControllerDto>> EquipmentControllersAsync(
        Guid areaId, Guid[]? ids, CancellationToken ct)
    {
        var rails = _uow.CameraRails.Query();
        var ports = _uow.ControllerPorts.Query();
        var devices = _uow.Devices.Query().AsNoTracking().Where(d => d.FarmingAreaId == areaId
            && (d.EdgeState == "Approved" || d.EdgeState == "Online" || d.EdgeState == "Offline")
            && (d.Status == DeviceStatus.Online || d.Status == DeviceStatus.Offline)
            && !string.IsNullOrWhiteSpace(d.DeviceCode)
            && string.IsNullOrWhiteSpace(d.StreamUrl) && string.IsNullOrWhiteSpace(d.SnapshotUrl)
            && !rails.Any(r => r.ControllerDeviceId == d.Id || r.CameraDeviceId == d.Id)
            && (d.CapabilityVersion == 0
                ? new[] { "esp32", "esp32-s3", "esp32-ras", "controller" }.Contains(d.DeviceType.ToLower())
                : ports.Any(p => p.DeviceId == d.Id && p.IsPresent && p.PortType == "DIGITAL_OUTPUT"
                    && p.ConfigVersion == d.CapabilityVersion)));
        if (ids is not null) devices = devices.Where(d => ids.Contains(d.Id));
        var candidates = await devices.OrderBy(d => d.DeviceCode).Select(d => new Device
        {
            Id = d.Id, DeviceCode = d.DeviceCode, DeviceType = d.DeviceType, Name = d.Name,
            HardwareModel = d.HardwareModel
        }).ToListAsync(ct);
        return candidates.Where(d => !CameraConfiguration.IsCamera(d) && !RailDesk.IsRailHardware(d))
            .Select(d => new RasControllerDto(d.Id, d.DeviceCode, d.Name, d.DeviceType)).ToArray();
    }

    // Observation links never commission ports, change relay state or enqueue commands.
    public Task<ApiResponse<RasFlowDiagramDto>> SetSharedControllerAsync(
        Guid areaId, SetRasControllerRequest req, CancellationToken ct = default)
        => ChangeStructureAsync(areaId, async (ws, token) =>
        {
            if (req.ControllerDeviceId == Guid.Empty || req.Equipment is not { Count: > 0 } ||
                req.Equipment.Any(e => e is null || e.EquipmentId == Guid.Empty) ||
                req.Equipment.Select(e => e.EquipmentId).Distinct().Count() != req.Equipment.Count)
                throw AppException.BadRequest("Danh sách thiết bị ghép bộ điều khiển không hợp lệ.");

            var rows = await (from item in _uow.RasEquipment.Query().AsTracking()
                              join node in _uow.RasComponents.Query() on item.RasComponentId equals node.Id
                              where node.WaterSystemId == ws.Id
                              select new { Item = item, Component = node.Type }).ToListAsync(token);
            var targets = rows.Where(r => ControllerGroup(r.Component, r.Item.Type) is not null)
                .ToDictionary(r => r.Item.Id, r => r.Item);
            if (targets.Count != req.Equipment.Count || req.Equipment.Any(e =>
                !targets.TryGetValue(e.EquipmentId, out var item) || item.ControllerDeviceId != e.ExpectedControllerDeviceId ||
                item.ObservationPortId != e.ExpectedObservationPortId ||
                item.ObservationConfigVersion != e.ExpectedObservationConfigVersion))
                throw AppException.Conflict("Cấu hình RAS vừa thay đổi. Hãy tải lại danh sách thiết bị trước khi ghép.");

            if (req.ControllerDeviceId is Guid id && (await EquipmentControllersAsync(areaId, [id], token)).Count != 1)
                throw AppException.Conflict("Bộ điều khiển không khả dụng trong khu này. Hãy tải lại danh sách.");
            if (req.ControllerDeviceId is Guid selectedId && await _uow.WaterSystems.AnyAsync(
                system => system.Id != ws.Id && system.ControllerDeviceId == selectedId, token))
                throw AppException.Conflict("Bộ điều khiển đã được gắn với hệ RAS khác.");

            await ValidateObservationPortsAsync(areaId, req, targets, token);
            var requested = req.Equipment.ToDictionary(e => e.EquipmentId);
            var changed = targets.Values.Where(e => e.ControllerDeviceId != req.ControllerDeviceId ||
                e.ObservationPortId != requested[e.Id].ObservationPortId ||
                e.ObservationConfigVersion != requested[e.Id].ObservationConfigVersion).ToList();
            if (changed.Count == 0 && ws.ControllerDeviceId == req.ControllerDeviceId) return;
            var previous = string.Join(",", changed.Select(e => e.ControllerDeviceId?.ToString("N") ?? "-").Distinct());
            foreach (var machine in changed)
            {
                machine.ControllerDeviceId = req.ControllerDeviceId;
                machine.ObservationPortId = requested[machine.Id].ObservationPortId;
                machine.ObservationConfigVersion = requested[machine.Id].ObservationConfigVersion;
            }

            var actor = await _areas.CurrentUserAsync(token);
            if (actor is not null)
                await _uow.OperationLogs.AddAsync(new OperationLog
                {
                    UserId = actor.Id, Action = "SetSharedRasController", EntityType = "WaterSystem", EntityId = ws.Id,
                    Details = $"area={areaId:N} old={previous} new={req.ControllerDeviceId?.ToString("N") ?? "-"} machines={changed.Count}"
                }, token);
            ws.ControllerDeviceId = req.ControllerDeviceId;
            _uow.WaterSystems.Update(ws);
        }, ct, technical: true);
}
