using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Domain;
using CrabSenseBE.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

public partial class RasFlowService
{
    public Task<ApiResponse<RasFlowDiagramDto>> UpdateNodeAsync(Guid areaId, Guid nodeId,
        UpdateRasFlowNodeRequest req, CancellationToken ct = default)
        => ChangeStructureAsync(areaId, async (ws, token) =>
        {
            var name = req.DisplayLabel?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 128 ||
                req.Capacity is <= 0 or > 9999999999.99m ||
                req.Capacity is decimal capacity && decimal.Round(capacity, 2) != capacity)
                throw AppException.BadRequest("Kiểm tra tên và dung tích bể RAS.");
            var node = await _uow.RasComponents.FirstOrDefaultAsync(
                n => n.Id == nodeId && n.WaterSystemId == ws.Id, token)
                ?? throw AppException.NotFound("Thành phần RAS");
            node.Name = name;
            node.Capacity = req.Capacity;
            node.Description = req.Description?.Trim();
            _uow.RasComponents.Update(node);
        }, ct);

    // Include the empty-system check in the transaction. Concurrent first adds or
    // template requests must not produce two water systems or a partial circuit.
    private async Task<ApiResponse<RasFlowDiagramDto>> ChangeStructureAsync(Guid areaId,
        Func<WaterSystem, CancellationToken, Task> change, CancellationToken ct, bool technical = false)
    {
        try
        {
            var (area, ws) = await _uow.ExecuteSerializableAsync(async token =>
            {
                if (technical) await _areas.EnsureReadAsync(areaId, token);
                else await _areas.EnsureAsync(areaId, manage: true, token);
                var area = await RequireAreaAsync(areaId, token);
                var system = await EnsureSystemAsync(area, token);
                await change(system, token);
                await _uow.SaveChangesAsync(token);
                return (area, system);
            }, ct);
            return ApiResponse<RasFlowDiagramDto>.Ok(await BuildDiagramAsync(area, ws, ct));
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("Cấu hình RAS vừa thay đổi. Hãy tải lại trước khi lưu.");
        }
        catch (DbUpdateException ex) when (ex.Entries.Any(e => e.Entity is RasEquipment))
        {
            throw AppException.Conflict("Không thể lưu thiết bị. Hãy kiểm tra thành phần và mã thiết bị.");
        }
    }

    public Task<ApiResponse<RasFlowDiagramDto>> CreateFromTemplateAsync(Guid areaId, CancellationToken ct = default)
        => ChangeStructureAsync(areaId, AddTemplateAsync, ct);

    private async Task AddTemplateAsync(WaterSystem ws, CancellationToken ct)
    {
        if (await _uow.RasComponents.AnyAsync(c => c.WaterSystemId == ws.Id, ct) ||
            await _uow.WaterFlows.AnyAsync(f => f.WaterSystemId == ws.Id, ct))
            throw AppException.Conflict("Chỉ có thể tạo theo mẫu khi hệ RAS của khu còn trống.");

        var template = RasComponentCatalog.SimulationTemplate;
        var ids = new Dictionary<string, Guid>();
        foreach (var part in template.Nodes)
        {
            var node = new RasComponent
            {
                WaterSystemId = ws.Id, Code = part.Code, Name = part.Name, Type = part.Type,
                Capacity = part.Capacity, IconKey = part.Code, Position = ids.Count,
                NodeType = part.Type == RasComponentCatalog.SourceTank ? "source" : "equipment"
            };
            ids.Add(part.Code, node.Id);
            await _uow.RasComponents.AddAsync(node, ct);
            foreach (var spec in part.Equipment)
            {
                var equipment = new RasEquipment { RasComponentId = node.Id };
                SetEquipment(equipment, spec);
                await _uow.RasEquipment.AddAsync(equipment, ct);
            }
        }

        for (var i = 0; i < template.Flows.Count; i++)
        {
            var flow = template.Flows[i];
            await _uow.WaterFlows.AddAsync(new WaterFlow
            {
                WaterSystemId = ws.Id, FromComponentId = ids[flow.From],
                ToComponentId = ids[flow.To], SortOrder = i
            }, ct);
        }
    }

    public Task<ApiResponse<RasFlowDiagramDto>> SaveEquipmentAsync(Guid areaId, Guid nodeId, Guid? equipmentId,
        RasEquipmentSpec req, CancellationToken ct = default)
        => ChangeStructureAsync(areaId, async (ws, token) =>
        {
            var component = await RequireComponentAsync(ws, nodeId, token);
            var item = equipmentId is Guid id
                ? await RequireEquipmentAsync(nodeId, id, token)
                : new RasEquipment { RasComponentId = nodeId };
            var previousType = item.Type;
            if (!equipmentId.HasValue && req.CatalogItemId is null)
                throw AppException.BadRequest("Chọn thiết bị đã được khai báo trong danh mục RAS.");
            var spec = req;
            if (req.CatalogItemId is Guid catalogId)
            {
                var catalog = await _uow.RasEquipmentCatalog.FirstOrDefaultAsync(
                    c => c.Id == catalogId && c.IsActive, token)
                    ?? throw AppException.NotFound("Thiết bị trong danh mục RAS");
                if (await _uow.RasEquipment.AnyAsync(
                    e => e.CatalogItemId == catalogId && e.Id != item.Id, token))
                    throw AppException.Conflict("Thiết bị vật lý đã được bố trí trong một bể RAS khác.");
                spec = req with { Type = catalog.Type, SpeedLevels = catalog.SpeedLevels };
                item.CatalogItemId = catalogId;
            }
            SetEquipment(item, spec);
            if (previousType != item.Type)
            {
                item.ControlPortId = null;
                item.ControlConfigVersion = null;
                item.ObservationPortId = null;
                item.ObservationConfigVersion = null;
            }
            // A renamed machine stays linked. Reclassifying it as a valve, for
            // example, must not leave it controlled by the shared RAS board.
            if (item.ControllerDeviceId.HasValue && ControllerGroup(component.Type, item.Type) is null &&
                item.ControlPortId is null)
            {
                item.ControllerDeviceId = null;
                item.ObservationPortId = null;
                item.ObservationConfigVersion = null;
            }
            if (await _uow.RasEquipment.AnyAsync(e =>
                e.RasComponentId == nodeId && e.Id != item.Id && e.Code == item.Code, token))
                throw AppException.Conflict("Mã thiết bị đã được dùng trong thành phần này.");
            if (equipmentId.HasValue) _uow.RasEquipment.Update(item);
            else await _uow.RasEquipment.AddAsync(item, token);
        }, ct);

    public Task<ApiResponse<RasFlowDiagramDto>> DeleteEquipmentAsync(Guid areaId, Guid nodeId, Guid equipmentId,
        CancellationToken ct = default)
        => ChangeStructureAsync(areaId, async (ws, token) =>
        {
            await RequireComponentAsync(ws, nodeId, token);
            var item = await RequireEquipmentAsync(nodeId, equipmentId, token);
            _uow.RasEquipment.Remove(item);
        }, ct);

    private async Task<RasComponent> RequireComponentAsync(WaterSystem ws, Guid nodeId, CancellationToken ct) =>
        await _uow.RasComponents.FirstOrDefaultAsync(c => c.Id == nodeId && c.WaterSystemId == ws.Id, ct)
            ?? throw AppException.NotFound("Thành phần RAS");

    private async Task<RasEquipment> RequireEquipmentAsync(Guid nodeId, Guid id, CancellationToken ct) =>
        await _uow.RasEquipment.FirstOrDefaultAsync(e => e.Id == id && e.RasComponentId == nodeId, ct)
            ?? throw AppException.NotFound("Thiết bị trong thành phần RAS");

    private static void SetEquipment(RasEquipment item, RasEquipmentSpec spec)
    {
        var code = spec.Code?.Trim().ToUpperInvariant();
        var name = spec.Name?.Trim();
        var type = spec.Type?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code) || code.Length > 64 || string.IsNullOrEmpty(name) || name.Length > 128)
            throw AppException.BadRequest("Mã thiết bị cần từ 1 đến 64 ký tự, tên thiết bị từ 1 đến 128 ký tự.");
        if (type is not (RasComponentCatalog.Pump or "AIR_PUMP" or "WASH_PUMP" or "SKIMMER_PUMP" or
            "DRUM_MOTOR" or "INLET_VALVE" or "DRAIN_VALVE" or RasComponentCatalog.Valve or
            RasComponentCatalog.Uv or RasComponentCatalog.Heater or RasComponentCatalog.Ozone or "OTHER"))
            throw AppException.BadRequest("Loại thiết bị không hợp lệ.");
        if (spec.SpeedLevels is not null && (spec.SpeedLevels <= 0 ||
            type is not (RasComponentCatalog.Pump or "AIR_PUMP" or "WASH_PUMP" or "SKIMMER_PUMP" or "DRUM_MOTOR")))
            throw AppException.BadRequest("Số cấp tốc độ phải là số nguyên dương và chỉ dùng cho bơm, máy sủi hoặc động cơ.");
        item.Code = code;
        item.Name = name;
        item.Type = type;
        item.SpeedLevels = spec.SpeedLevels;
    }

    private async Task<ILookup<Guid, RasEquipmentDto>> EquipmentByComponentAsync(
        Guid? areaId, IEnumerable<RasComponent> components, CancellationToken ct)
    {
        var componentTypes = components.ToDictionary(c => c.Id, c => c.Type);
        var ids = componentTypes.Keys.ToArray();
        var items = ids.Length == 0 ? Array.Empty<RasEquipment>() :
            await _uow.RasEquipment.FindAsync(e => ids.Contains(e.RasComponentId), ct);
        var controllerIds = items.Where(e => e.ControllerDeviceId.HasValue)
            .Select(e => e.ControllerDeviceId!.Value).Distinct().ToArray();
        var controllers = areaId.HasValue && controllerIds.Length > 0
            ? (await EquipmentControllersAsync(areaId.Value, controllerIds, ct)).ToDictionary(d => d.Id)
            : new Dictionary<Guid, RasControllerDto>();
        return items.OrderBy(e => e.CreatedAt).ThenBy(e => e.Code)
            .Select(e => new RasEquipmentDto(e.Id, e.RasComponentId, e.Code, e.Name, e.Type, e.SpeedLevels)
            {
                CatalogItemId = e.CatalogItemId,
                ControllerGroup = ControllerGroup(componentTypes[e.RasComponentId], e.Type),
                ControllerDeviceId = e.ControllerDeviceId,
                ObservationPortId = e.ObservationPortId,
                ObservationConfigVersion = e.ObservationConfigVersion,
                ControlPortId = e.ControlPortId,
                ControlConfigVersion = e.ControlConfigVersion,
                Controller = e.ControllerDeviceId is Guid id ? controllers.GetValueOrDefault(id) : null
            })
            .ToLookup(e => e.RasComponentId);
    }
}
