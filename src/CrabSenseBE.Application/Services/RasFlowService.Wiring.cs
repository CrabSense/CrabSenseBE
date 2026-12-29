using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public partial class RasFlowService
{
    private static bool CanHaveFloats(string type) => type is
        "SOURCE_TANK" or "SETTLING_TANK" or "BIOFILTER" or "CORAL_TANK" or
        "FILTER" or "DRAIN_TANK" or "SKIMMER";

    // An explicit physical map. Merely observing an output never makes an actuator controllable.
    public Task<ApiResponse<RasFlowDiagramDto>> SetWiringAsync(Guid areaId, SetRasWiringRequest request,
        CancellationToken ct = default) => SetWiringCoreAsync(areaId, request, technical: true, ct);

    public Task<ApiResponse<RasFlowDiagramDto>> SetFarmWiringAsync(Guid areaId, SetRasWiringRequest request,
        CancellationToken ct = default) => SetWiringCoreAsync(areaId, request, technical: false, ct);

    private Task<ApiResponse<RasFlowDiagramDto>> SetWiringCoreAsync(Guid areaId, SetRasWiringRequest request,
        bool technical, CancellationToken ct) => ChangeStructureAsync(areaId, async (system, token) =>
    {
        if (request.ControllerDeviceId == Guid.Empty || request.Equipment is null || request.Tanks is null ||
            request.Equipment.GroupBy(x => x.EquipmentId).Any(g => g.Key == Guid.Empty || g.Count() != 1) ||
            request.Tanks.GroupBy(x => x.ComponentId).Any(g => g.Key == Guid.Empty || g.Count() != 1))
            throw AppException.BadRequest("Danh sách thiết bị hoặc bể không hợp lệ.");
        if (system.ControllerDeviceId != request.ExpectedControllerDeviceId)
            throw AppException.Conflict("Controller của hệ RAS đã thay đổi. Hãy tải lại.");
        if (!technical && system.ControllerDeviceId != request.ControllerDeviceId)
            throw AppException.Conflict("Hãy chọn Controller của hệ RAS trước khi đổi vị trí SSR và phao.");
        if ((await EquipmentControllersAsync(areaId, [request.ControllerDeviceId], token)).Count != 1)
            throw AppException.Conflict("Controller không khả dụng trong khu này.");
        if (await _uow.WaterSystems.AnyAsync(w => w.Id != system.Id &&
            w.ControllerDeviceId == request.ControllerDeviceId, token))
            throw AppException.Conflict("Controller đã thuộc hệ RAS khác.");

        var nodes = await _uow.RasComponents.Query().AsTracking()
            .Where(n => n.WaterSystemId == system.Id).ToListAsync(token);
        var nodeIds = nodes.Select(n => n.Id).ToArray();
        var machines = await _uow.RasEquipment.Query().AsTracking()
            .Where(e => nodeIds.Contains(e.RasComponentId)).ToListAsync(token);
        if (nodes.Count == 0 || machines.Count == 0 ||
            !await _uow.WaterFlows.AnyAsync(f => f.WaterSystemId == system.Id, token) ||
            request.Equipment.Count != machines.Count ||
            request.Equipment.Any(e => !machines.Any(m => m.Id == e.EquipmentId)) ||
            request.Tanks.Count != nodes.Count(n => CanHaveFloats(n.Type)) ||
            request.Tanks.Any(t => !nodes.Any(n => n.Id == t.ComponentId && CanHaveFloats(n.Type))))
            throw AppException.BadRequest("Hãy hoàn thành hệ RAS và tải lại danh sách trước khi gán kênh.");

        var board = await _uow.Devices.GetByIdAsync(request.ControllerDeviceId, token)
            ?? throw AppException.NotFound("Controller");
        if (!technical && (board.KioskId is not Guid kioskId ||
            !await _uow.FarmKiosks.AnyAsync(k => k.Id == kioskId &&
                k.FarmingAreaId == areaId && k.Status != "Revoked", token)))
            throw AppException.Conflict("Controller chưa được gắn vào Kiosk hợp lệ của khu.");
        var ports = await _uow.ControllerPorts.Query().AsTracking()
            .Where(p => p.DeviceId == board.Id && p.IsPresent &&
                p.ConfigVersion == board.CapabilityVersion && p.CommissioningStatus != "Disabled")
            .ToListAsync(token);
        var byId = ports.ToDictionary(p => p.Id);
        var used = new HashSet<Guid>();
        ControllerPort? Pick(Guid? id, string type)
        {
            if (id is null) return null;
            if (!byId.TryGetValue(id.Value, out var port) || port.PortType != type ||
                port.Channel is null or < 1 or > 32)
                throw AppException.Conflict("Kênh không còn thuộc cấu hình Controller. Hãy chọn lại.");
            if (!used.Add(port.Id)) throw AppException.BadRequest("Một kênh chỉ được gán cho một vị trí.");
            return port;
        }

        var equipmentById = machines.ToDictionary(e => e.Id);
        foreach (var entry in request.Equipment)
        {
            var machine = equipmentById[entry.EquipmentId];
            if (machine.ControlPortId != entry.ExpectedPortId)
                throw AppException.Conflict("Kênh thiết bị đã thay đổi. Hãy tải lại.");
            var port = Pick(entry.PortId, "DIGITAL_OUTPUT");
            if (port is not null && machine.CatalogItemId is null)
                throw AppException.BadRequest("Hãy chọn thiết bị vật lý trong danh mục trước khi gán SSR.");
            if (port is not null && await _uow.RasComponents.AnyAsync(n =>
                n.ControllerPortId == port.Id, token))
                throw AppException.Conflict("SSR đang được dùng bởi cấu hình cũ. Hãy gỡ liên kết cũ trước.");
            if (machine.ControlPortId != port?.Id && port is not null && port.CommissioningStatus == "Verified")
            {
                port.CommissioningStatus = "Pending";
                _uow.ControllerPorts.Update(port);
            }
            machine.ControllerDeviceId = board.Id;
            machine.ControlPortId = port?.Id;
            machine.ControlConfigVersion = port?.ConfigVersion;
            machine.ObservationPortId = port?.Id;
            machine.ObservationConfigVersion = port?.ConfigVersion;
        }

        var nodeById = nodes.ToDictionary(n => n.Id);
        foreach (var entry in request.Tanks)
        {
            var tank = nodeById[entry.ComponentId];
            if (tank.BottomFloatPortId != entry.ExpectedBottomPortId ||
                tank.TopFloatPortId != entry.ExpectedTopPortId)
                throw AppException.Conflict("Kênh phao đã thay đổi. Hãy tải lại.");
            var bottom = Pick(entry.BottomPortId, "DIGITAL_INPUT");
            var top = Pick(entry.TopPortId, "DIGITAL_INPUT");
            tank.BottomFloatPortId = bottom?.Id;
            tank.TopFloatPortId = top?.Id;
            tank.FloatConfigVersion = bottom?.ConfigVersion ?? top?.ConfigVersion;
        }

        var actor = await _areas.CurrentUserAsync(token);
        if (actor is not null)
            await _uow.OperationLogs.AddAsync(new OperationLog
            {
                UserId = actor.Id, Action = "SetRasPhysicalWiring", EntityType = "WaterSystem", EntityId = system.Id,
                Details = $"area={areaId:N} controller={board.Id:N} outputs={request.Equipment.Count(e => e.PortId.HasValue)} floats={request.Tanks.Sum(t => (t.BottomPortId.HasValue ? 1 : 0) + (t.TopPortId.HasValue ? 1 : 0))}"
            }, token);
        system.ControllerDeviceId = board.Id;
        _uow.WaterSystems.Update(system);
    }, ct, technical: technical);
}
