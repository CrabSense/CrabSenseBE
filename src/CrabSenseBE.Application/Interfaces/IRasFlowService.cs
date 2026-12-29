using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Domain;

namespace CrabSenseBE.Application.Interfaces;

public interface IRasFlowService
{
    Task<ApiResponse<RasFlowDiagramDto>> GetDiagramByAreaAsync(Guid areaId, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> AddNodeAsync(Guid areaId, CreateRasFlowNodeRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> UpdateNodeAsync(Guid areaId, Guid nodeId, UpdateRasFlowNodeRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> CreateFromTemplateAsync(Guid areaId, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> SaveEquipmentAsync(Guid areaId, Guid nodeId, Guid? equipmentId,
        RasEquipmentSpec req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> DeleteEquipmentAsync(Guid areaId, Guid nodeId, Guid equipmentId,
        CancellationToken ct = default);
    Task<ApiResponse<IReadOnlyList<RasControllerDto>>> ListEquipmentControllersAsync(
        Guid areaId, CancellationToken ct = default);
    Task<ApiResponse<RasEquipmentStatusDto>> GetEquipmentStatusAsync(Guid areaId, Guid waterSystemId,
        CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> SetSharedControllerAsync(Guid areaId,
        SetRasControllerRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> SelectFarmControllerAsync(Guid areaId,
        SelectFarmRasControllerRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> SetWiringAsync(Guid areaId,
        SetRasWiringRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> SetFarmWiringAsync(Guid areaId,
        SetRasWiringRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> UpdateNodeRelayAsync(
        Guid areaId, Guid nodeId, UpdateRasFlowNodeRelayRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> ReorderAsync(Guid areaId, ReorderRasFlowRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> AddFlowAsync(Guid areaId, CreateWaterFlowRequest req, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> DeleteFlowAsync(Guid areaId, Guid flowId, CancellationToken ct = default);
    Task<ApiResponse> DeleteNodeAsync(Guid areaId, Guid nodeId, CancellationToken ct = default);
    Task<ApiResponse<RasFlowDiagramDto>> CommandAsync(
        Guid areaId, Guid nodeId, RasFlowCommandRequest req, Guid? actorId = null, CancellationToken ct = default);

    Task<ApiResponse<IReadOnlyList<RasComponentDto>>> ListComponentsAsync(Guid waterSystemId, CancellationToken ct = default);
    Task<ApiResponse<IReadOnlyList<WaterFlowDto>>> ListFlowsAsync(Guid waterSystemId, CancellationToken ct = default);
    Task ApplyAutoRelaysAsync(Guid deviceId, CancellationToken ct = default);
}
