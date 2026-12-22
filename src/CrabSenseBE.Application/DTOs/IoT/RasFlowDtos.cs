using CrabSenseBE.Domain;

namespace CrabSenseBE.Application.DTOs.IoT;

public record RasEquipmentDto(Guid Id, Guid RasComponentId, string Code, string Name, string Type,
    int? SpeedLevels);

public record RasComponentDto(
    Guid Id,
    Guid WaterSystemId,
    string Code,
    string Name,
    string Type,
    string Status,
    int Position,
    decimal? Capacity,
    string? Description,
    string? NodeType,
    string? IconKey,
    Guid? RelayDeviceId,
    string? RelayChannel,
    string? ParamDefaultsJson,
    bool HasRelay,
    bool? IsOn,
    string? ControlMode,
    DateTime? LastReportedAt = null)
{
    public IReadOnlyList<RasEquipmentDto> Equipment { get; init; } = [];
}

public record WaterFlowDto(
    Guid Id,
    Guid WaterSystemId,
    Guid FromComponentId,
    Guid ToComponentId,
    decimal? FlowRate,
    string Status,
    int SortOrder);

public record RasFlowNodeDto(
    Guid Id,
    string NodeCode,
    string DisplayLabel,
    int SortOrder,
    string NodeType,
    string? RelayDeviceId,
    string? RelayChannel,
    string? ParamDefaultsJson,
    string? IconKey,
    string MetricLabel,
    string? SecondaryMetric,
    bool HasRelay,
    bool? IsOn,
    bool? IsOnline,
    string ConnectionLabel,
    string? ControlMode,
    string? AlertMessage,
    decimal? PowerW,
    decimal? CurrentA,
    decimal? VoltageV,
    decimal? FlowLpm,
    decimal? FlowLph,
    decimal? TempC,
    decimal? LevelPercent,
    string Type,
    string Status,
    decimal? Capacity,
    DateTime? LastCommandAt = null,
    DateTime? RunStartedAt = null,
    bool? DesiredIsOn = null,
    string? CommandStatus = null,
    Guid? CommandId = null,
    DateTime? LastReportedAt = null,
    Guid? ControllerPortId = null,
    string? PortCode = null,
    string? CommissioningStatus = null,
    bool? PortPresent = null)
{
    public IReadOnlyList<RasEquipmentDto> Equipment { get; init; } = [];
}

public record RasFlowDiagramDto(
    Guid AreaId,
    string AreaCode,
    string AreaName,
    Guid WaterSystemId,
    string WaterSystemName,
    string? FlowStatus,
    IReadOnlyList<RasFlowNodeDto> Nodes,
    IReadOnlyList<WaterFlowDto> Flows,
    decimal TotalPowerW,
    int RunningCount,
    int ControllableCount,
    int OnlineCount,
    int OffCount = 0,
    int FaultCount = 0,
    IReadOnlyList<RasControlEventDto>? Activity = null,
    bool HardwareControlDisabled = true)
{
    public RasTemplate SimulationTemplate => RasComponentCatalog.SimulationTemplate;
}

public record RasControlEventDto(
    DateTime At,
    string Kind,
    string Title,
    string? Detail = null);

public record CreateRasFlowNodeRequest(
    string NodeCode,
    string DisplayLabel,
    int SortOrder = 0,
    string? NodeType = "equipment",
    string? Type = null,
    string? RelayChannel = null,
    Guid? RelayDeviceId = null,
    object? ParamDefaults = null,
    string? ParamDefaultsJson = null,
    decimal? Capacity = null,
    string? Description = null);

public record ReorderRasFlowRequest(IReadOnlyList<Guid> NodeIds);

public record CreateWaterFlowRequest(Guid FromComponentId, Guid ToComponentId);

public record UpdateRasFlowNodeRelayRequest(
    Guid? RelayDeviceId,
    string? RelayChannel,
    string? RelayDeviceCode = null,
    string? ParamDefaultsJson = null);

public record RasFlowCommandRequest(string Command);
