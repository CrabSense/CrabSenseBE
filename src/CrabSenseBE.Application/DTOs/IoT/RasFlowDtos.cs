using System.Text.Json.Serialization;
using CrabSenseBE.Domain;

namespace CrabSenseBE.Application.DTOs.IoT;

public record RasControllerDto(Guid Id, string DeviceCode, string? Name, string DeviceType)
{
    public IReadOnlyList<RasOutputDto>? Outputs { get; init; }
    public IReadOnlyList<RasOutputDto>? Inputs { get; init; }
}

public record RasOutputDto(Guid Id, string Code, int Channel, int ConfigVersion,
    bool? ReportedOn = null, DateTime? LastReportedAt = null);

public record SetRasWiringRequest(Guid ControllerDeviceId, Guid? ExpectedControllerDeviceId,
    IReadOnlyList<RasEquipmentWiring> Equipment, IReadOnlyList<RasTankFloatWiring> Tanks);
public record RasEquipmentWiring(Guid EquipmentId, Guid? PortId, Guid? ExpectedPortId);
public record RasTankFloatWiring(Guid ComponentId, Guid? BottomPortId, Guid? TopPortId,
    Guid? ExpectedBottomPortId, Guid? ExpectedTopPortId);
public record RasMachineState(Guid EquipmentId, Guid ControllerDeviceId, Guid? PortId, int? ConfigVersion,
    string State, DateTime? ReportedAt = null, int? ValidForMs = null)
{
    public int? Channel { get; init; }
    public string Control { get; init; } = "unavailable";
    public RasOutputCommand? LastCommand { get; init; }
    [JsonIgnore] internal string DeviceCode { get; init; } = "";
}

public record RasOutputCommand(Guid Id, string Target, string Status, DateTime CreatedAt);

// The client confirms its view of the wiring. Only persisted bindings select the relay.
public record RasEquipmentCommandRequest(Guid WaterSystemId, Guid ControllerDeviceId, Guid PortId,
    int ConfigVersion, string Command, Guid RequestId);
public record RasEquipmentStatusDto(Guid AreaId, Guid WaterSystemId, IReadOnlyList<RasMachineState> Equipment);

// Explicit null detaches. An omitted field must never detach a controller by accident.
public record SetRasControllerRequest(
    [property: JsonRequired] Guid? ControllerDeviceId,
    [property: JsonRequired] IReadOnlyList<RasEquipmentBinding> Equipment);

public record SelectFarmRasControllerRequest(Guid KioskId, Guid ControllerDeviceId,
    Guid? ExpectedControllerDeviceId);

public record RasEquipmentBinding(Guid EquipmentId, [property: JsonRequired] Guid? ExpectedControllerDeviceId,
    Guid? ObservationPortId = null, int? ObservationConfigVersion = null,
    Guid? ExpectedObservationPortId = null, int? ExpectedObservationConfigVersion = null);

public record RasEquipmentDto(Guid Id, Guid RasComponentId, string Code, string Name, string Type,
    int? SpeedLevels)
{
    public Guid? CatalogItemId { get; init; }
    public string? ControllerGroup { get; init; }
    public Guid? ObservationPortId { get; init; }
    public int? ObservationConfigVersion { get; init; }
    public Guid? ControllerDeviceId { get; init; }
    public Guid? ControlPortId { get; init; }
    public int? ControlConfigVersion { get; init; }
    public RasControllerDto? Controller { get; init; }
}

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
    public Guid? BottomFloatPortId { get; init; }
    public Guid? TopFloatPortId { get; init; }
    public int? FloatConfigVersion { get; init; }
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
    public Guid? BottomFloatPortId { get; init; }
    public Guid? TopFloatPortId { get; init; }
    public int? FloatConfigVersion { get; init; }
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
    public Guid? ControllerDeviceId { get; init; }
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

public record UpdateRasFlowNodeRequest(string DisplayLabel, decimal? Capacity, string? Description);

public record CreateWaterFlowRequest(Guid FromComponentId, Guid ToComponentId);

public record UpdateRasFlowNodeRelayRequest(
    Guid? RelayDeviceId,
    string? RelayChannel,
    string? RelayDeviceCode = null,
    string? ParamDefaultsJson = null);

public record RasFlowCommandRequest(string Command);
