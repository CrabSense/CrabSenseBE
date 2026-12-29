using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/areas")]
[Authorize]
[Tags("08. IoT — RAS flow")]
[Produces("application/json")]
public class AreaRasFlowController : ControllerBase
{
    private readonly IRasFlowService _service;
    public AreaRasFlowController(IRasFlowService service) => _service = service;

    /// <summary>[READ] Sơ đồ tuần hoàn theo khu. Không tạo WaterSystem hay pipeline mặc định.</summary>
    [HttpGet("{areaId:guid}/ras-flow")]
    [Authorize(Roles = AppRoles.RasView)]
    public async Task<IActionResult> Get(Guid areaId, CancellationToken ct)
        => Ok(await _service.GetDiagramByAreaAsync(areaId, ct));

    /// <summary>[UPDATE] Đổi thứ tự hiển thị. Không dùng để dựng ống nước.</summary>
    [HttpPost("{areaId:guid}/ras-flow/reorder")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Reorder(Guid areaId, [FromBody] ReorderRasFlowRequest req, CancellationToken ct)
        => Ok(await _service.ReorderAsync(areaId, req, ct));

    /// <summary>[CREATE] Ống nước từ node này sang node khác. Không xếp lại thành một hàng.</summary>
    [HttpPost("{areaId:guid}/ras-flow/flows")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> AddFlow(Guid areaId, [FromBody] CreateWaterFlowRequest req, CancellationToken ct)
        => Ok(await _service.AddFlowAsync(areaId, req, ct));

    /// <summary>[DELETE] Gỡ một ống nước. Các ống khác giữ nguyên.</summary>
    [HttpDelete("{areaId:guid}/ras-flow/flows/{flowId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> DeleteFlow(Guid areaId, Guid flowId, CancellationToken ct)
        => Ok(await _service.DeleteFlowAsync(areaId, flowId, ct));

    /// <summary>[CREATE] Thêm RASComponent (Type suy ra từ nodeCode).</summary>
    [HttpPost("{areaId:guid}/ras-flow/nodes")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> AddNode(Guid areaId, [FromBody] CreateRasFlowNodeRequest req, CancellationToken ct)
        => Ok(await _service.AddNodeAsync(areaId, req, ct));

    [HttpPut("{areaId:guid}/ras-flow/nodes/{nodeId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> UpdateNode(Guid areaId, Guid nodeId,
        [FromBody] UpdateRasFlowNodeRequest req, CancellationToken ct)
        => Ok(await _service.UpdateNodeAsync(areaId, nodeId, req, ct));

    /// <summary>Khởi tạo hệ tuần hoàn theo mẫu 3D cho khu chưa có thành phần.</summary>
    [HttpPost("{areaId:guid}/ras-flow/template")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> CreateFromTemplate(Guid areaId, CancellationToken ct)
        => Ok(await _service.CreateFromTemplateAsync(areaId, ct));

    [HttpPost("{areaId:guid}/ras-flow/nodes/{nodeId:guid}/equipment")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> AddEquipment(Guid areaId, Guid nodeId, [FromBody] RasEquipmentSpec req, CancellationToken ct)
        => Ok(await _service.SaveEquipmentAsync(areaId, nodeId, null, req, ct));

    [HttpPut("{areaId:guid}/ras-flow/nodes/{nodeId:guid}/equipment/{equipmentId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> UpdateEquipment(Guid areaId, Guid nodeId, Guid equipmentId,
        [FromBody] RasEquipmentSpec req, CancellationToken ct)
        => Ok(await _service.SaveEquipmentAsync(areaId, nodeId, equipmentId, req, ct));

    [HttpDelete("{areaId:guid}/ras-flow/nodes/{nodeId:guid}/equipment/{equipmentId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> DeleteEquipment(Guid areaId, Guid nodeId, Guid equipmentId, CancellationToken ct)
        => Ok(await _service.DeleteEquipmentAsync(areaId, nodeId, equipmentId, ct));

    [HttpGet("{areaId:guid}/ras-flow/controllers")]
    [Authorize(Roles = AppRoles.RasView)]
    public async Task<IActionResult> EquipmentControllers(Guid areaId, CancellationToken ct)
        => Ok(await _service.ListEquipmentControllersAsync(areaId, ct));

    [HttpGet("{areaId:guid}/ras-flow/equipment-status")]
    [Authorize(Roles = AppRoles.RasView)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> EquipmentStatus(Guid areaId, [FromQuery] Guid waterSystemId, CancellationToken ct)
        => Ok(await _service.GetEquipmentStatusAsync(areaId, waterSystemId, ct));

    [HttpPost("{areaId:guid}/ras-flow/equipment/{equipmentId:guid}/command")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> CommandEquipment(Guid areaId, Guid equipmentId,
        [FromBody] RasEquipmentCommandRequest request, [FromServices] IEdgeCommandService commands, CancellationToken ct)
        => Ok(await commands.EnqueueRasEquipmentAsync(areaId, equipmentId, request, ct));

    [HttpPut("{areaId:guid}/ras-flow/controller")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> SetSharedController(Guid areaId, [FromBody] SetRasControllerRequest req,
        CancellationToken ct)
        => Ok(await _service.SetSharedControllerAsync(areaId, req, ct));

    [HttpPut("{areaId:guid}/ras-flow/farm-controller")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> SelectFarmController(Guid areaId,
        [FromBody] SelectFarmRasControllerRequest req, CancellationToken ct)
        => Ok(await _service.SelectFarmControllerAsync(areaId, req, ct));

    [HttpPut("{areaId:guid}/ras-flow/wiring")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> SetWiring(Guid areaId, [FromBody] SetRasWiringRequest req,
        CancellationToken ct)
        => Ok(await _service.SetWiringAsync(areaId, req, ct));

    [HttpPut("{areaId:guid}/ras-flow/farm-wiring")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> SetFarmWiring(Guid areaId, [FromBody] SetRasWiringRequest req,
        CancellationToken ct)
        => Ok(await _service.SetFarmWiringAsync(areaId, req, ct));

    [HttpPut("{areaId:guid}/ras-flow/nodes/{nodeId:guid}/relay")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> UpdateRelay(
        Guid areaId, Guid nodeId, [FromBody] UpdateRasFlowNodeRelayRequest req, CancellationToken ct)
        => Ok(await _service.UpdateNodeRelayAsync(areaId, nodeId, req, ct));

    /// <summary>[DELETE] Xóa node + các WaterFlow liên quan.</summary>
    [HttpDelete("{areaId:guid}/ras-flow/nodes/{nodeId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> DeleteNode(Guid areaId, Guid nodeId, CancellationToken ct)
        => Ok(await _service.DeleteNodeAsync(areaId, nodeId, ct));

    /// <summary>[UPDATE] Bật/tắt relay trên node (on/off/toggle).</summary>
    [HttpPost("{areaId:guid}/ras-flow/nodes/{nodeId:guid}/command")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Command(
        Guid areaId, Guid nodeId, [FromBody] RasFlowCommandRequest req, CancellationToken ct)
        => Ok(await _service.CommandAsync(areaId, nodeId, req, TryGetUserId(), ct));

    private Guid? TryGetUserId()
    {
        var raw = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
        return raw is not null && Guid.TryParse(raw, out var id) && id != Guid.Empty ? id : null;
    }
}

[ApiController]
[Route("api/water-systems/{waterSystemId:guid}")]
[Authorize]
[Tags("08. IoT — RAS flow")]
[Produces("application/json")]
public class WaterSystemRasController : ControllerBase
{
    private readonly IRasFlowService _service;
    public WaterSystemRasController(IRasFlowService service) => _service = service;

    [HttpGet("components")]
    [Authorize(Roles = AppRoles.RasView)]
    public async Task<IActionResult> Components(Guid waterSystemId, CancellationToken ct)
        => Ok(await _service.ListComponentsAsync(waterSystemId, ct));

    [HttpGet("flows")]
    [Authorize(Roles = AppRoles.RasView)]
    public async Task<IActionResult> Flows(Guid waterSystemId, CancellationToken ct)
        => Ok(await _service.ListFlowsAsync(waterSystemId, ct));
}
