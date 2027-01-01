using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Entities;

/// <summary>Hệ thống nước RAS (Recirculating Aquaculture System) — tương đương RASSystem.</summary>
public class WaterSystem : BaseEntity
{
    public Guid? FarmingAreaId { get; set; }
    /// <summary>One shared controller for the area's RAS circuit.</summary>
    public Guid? ControllerDeviceId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Type { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>active | maintenance | stopped</summary>
    public string Status { get; set; } = "active";
    /// <summary>ok | low | stopped — trạng thái tuần hoàn.</summary>
    public string? FlowStatus { get; set; }
    public string? Description { get; set; }

    // Navigation
    public FarmingArea? FarmingArea { get; set; }
    public Device? ControllerDevice { get; set; }
    public ICollection<Sensor> Sensors { get; set; } = new List<Sensor>();
    public ICollection<WaterMeasurement> WaterMeasurements { get; set; } = new List<WaterMeasurement>();
    public ICollection<RasComponent> Components { get; set; } = new List<RasComponent>();
    public ICollection<WaterFlow> Flows { get; set; } = new List<WaterFlow>();
}

/// <summary>Cảm biến IoT — MOD-IOT</summary>
public class Sensor : BaseEntity
{
    public Guid? WaterSystemId { get; set; }
    public Guid? DeviceId { get; set; }
    public Guid? ControllerPortId { get; set; }
    public ControllerPort? ControllerPort { get; set; }
    /// <summary>Gắn cảm biến vào 1 thành phần RAS (drum, skimmer…); null = cả hệ thống.</summary>
    public Guid? RasComponentId { get; set; }
    public string SensorCode { get; set; } = string.Empty;
    public string SensorType { get; set; } = string.Empty; // pH, DO, Temperature, Salinity, etc.
    public string? Name { get; set; }
    public string? InstallationLocation { get; set; }
    public Guid? FarmingAreaId { get; set; }
    public int? SamplingIntervalSeconds { get; set; }
    public int? DisconnectTimeoutSeconds { get; set; }
    public string? SourceType { get; set; }
    public Guid? BusPortId { get; set; }
    public string? BusAddress { get; set; }
    public string? BusRegister { get; set; }
    public int ConfigurationVersion { get; set; }
    public int? AppliedConfigurationVersion { get; set; }
    public DateTime? LastConfigurationAppliedAt { get; set; }
    public string? Unit { get; set; }
    public decimal? MinThreshold { get; set; }
    public decimal? MaxThreshold { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Dãy mà cảm biến đo trực tiếp; null = cảm biến chung cho cả khu (các dãy kế thừa).
    /// Dùng cho "So sánh theo dãy" / "Thông số theo dãy" trên Chi tiết khu.
    /// </summary>
    public Guid? FarmingRowId { get; set; }

    /// <summary>Lần cuối nhận dữ liệu — dùng phát hiện mất kết nối cảm biến.</summary>
    public DateTime? LastSeenAt { get; set; }

    // Navigation
    public WaterSystem? WaterSystem { get; set; }
    public Device? Device { get; set; }
    public RasComponent? RasComponent { get; set; }
    public ICollection<WaterMeasurement> Measurements { get; set; } = new List<WaterMeasurement>();
}

/// <summary>
/// Một mắt xích trong sơ đồ tuần hoàn (Drum Filter, Skimmer, bể vi sinh…).
/// Dùng Type/Code — không tách bảng theo từng loại bể.
/// </summary>
public class RasComponent : BaseEntity
{
    public Guid WaterSystemId { get; set; }
    /// <summary>Mã UI / icon: drum, skimmer, bio, settling…</summary>
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>FILTER | DRAIN_TANK | BIOFILTER | SKIMMER | CORAL_TANK | SETTLING_TANK | CULTURE | PUMP | …</summary>
    public string Type { get; set; } = "FILTER";
    public string Status { get; set; } = "active";
    /// <summary>Thứ tự trên sơ đồ (0 = đầu dòng).</summary>
    public int Position { get; set; }
    public decimal? Capacity { get; set; }
    public string? Description { get; set; }
    public string? NodeType { get; set; } = "equipment";
    public string? IconKey { get; set; }
    public Guid? RelayDeviceId { get; set; }
    public string? RelayChannel { get; set; }
    public Guid? ControllerPortId { get; set; }
    public ControllerPort? ControllerPort { get; set; }
    public string? ParamDefaultsJson { get; set; }
    /// <summary>Logical input channels selected for the bottom and top floats of this tank.</summary>
    public Guid? BottomFloatPortId { get; set; }
    public Guid? TopFloatPortId { get; set; }
    public int? FloatConfigVersion { get; set; }
    public bool HasRelay { get; set; }
    public bool IsOn { get; set; }
    public string? ControlMode { get; set; }
    public DateTime? LastCommandAt { get; set; }
    public DateTime? RunStartedAt { get; set; }
    /// <summary>Last authenticated relay-state observation; null means unknown.</summary>
    public DateTime? LastReportedAt { get; set; }

    public WaterSystem? WaterSystem { get; set; }
    public Device? RelayDevice { get; set; }
    public ICollection<Sensor> Sensors { get; set; } = new List<Sensor>();
    public ICollection<WaterFlow> OutgoingFlows { get; set; } = new List<WaterFlow>();
    public ICollection<WaterFlow> IncomingFlows { get; set; } = new List<WaterFlow>();
}

/// <summary>Thiết bị lắp tại một thành phần RAS. Device là bộ điều khiển phần cứng riêng.</summary>
public class RasEquipment : BaseEntity
{
    public Guid RasComponentId { get; set; }
    public Guid? CatalogItemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public int? SpeedLevels { get; set; }

    /// <summary>Liên kết trong danh mục. Cổng rơ-le và lệnh vật lý vẫn thuộc RasComponent.</summary>
    public Guid? ControllerDeviceId { get; set; }

    // Read-only observation binding. A new manifest revision requires a fresh selection.
    public Guid? ObservationPortId { get; set; }
    public int? ObservationConfigVersion { get; set; }
    /// <summary>Explicit output selected for this actuator. Observation alone never grants control.</summary>
    public Guid? ControlPortId { get; set; }
    public int? ControlConfigVersion { get; set; }
    public RasEquipmentCatalogItem? CatalogItem { get; set; }
}

/// <summary>Technical equipment inventory maintained by the platform administrator.</summary>
public class RasEquipmentCatalogItem : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string? Model { get; set; }
    public decimal? VoltageV { get; set; }
    public decimal? RatedPowerW { get; set; }
    public decimal? RatedFlowLph { get; set; }
    public int? SpeedLevels { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Luồng nước giữa hai RASComponent.</summary>
public class WaterFlow : BaseEntity
{
    public Guid WaterSystemId { get; set; }
    public Guid FromComponentId { get; set; }
    public Guid ToComponentId { get; set; }
    /// <summary>L/h</summary>
    public decimal? FlowRate { get; set; }
    public string Status { get; set; } = "active";
    public int SortOrder { get; set; }

    public WaterSystem? WaterSystem { get; set; }
    public RasComponent? FromComponent { get; set; }
    public RasComponent? ToComponent { get; set; }
}

/// <summary>
/// Controller / ESP32 — mỗi board là 1 Device.
/// Sensor.DeviceId và RasComponent.RelayDeviceId trỏ về đây (nhiều ESP / khu).
/// </summary>
public class Device : BaseEntity
{
    public string DeviceCode { get; set; } = string.Empty;

    /// <summary>Tên hiển thị: ESP32 RAS Chính.</summary>
    public string? Name { get; set; }

    /// <summary>esp32 | esp32-s3 | camera | gateway | other</summary>
    public string DeviceType { get; set; } = "esp32";

    public string? MacAddress { get; set; }
    public string? IpAddress { get; set; }
    public Guid? FarmingAreaId { get; set; }

    /// <summary>Dãy camera/thiết bị quan sát; null = tổng quan cả khu.</summary>
    public Guid? FarmingRowId { get; set; }

    /// <summary>Camera: URL stream (rtsp:// | http MJPEG | .m3u8).</summary>
    public string? StreamUrl { get; set; }

    /// <summary>Camera: URL ảnh chụp tĩnh (ESP32 /capture) dùng khi stream lỗi.</summary>
    public string? SnapshotUrl { get; set; }

    /// <summary>Camera: độ phân giải khai báo, ví dụ "1080p", "720p".</summary>
    public string? Resolution { get; set; }

    /// <summary>Vị trí lắp đặt do người vận hành nhập (không phải IP/MAC).</summary>
    public string? InstallationLocation { get; set; }

    /// <summary>Ghi chú quản lý Controller. Tối đa 500 ký tự.</summary>
    public string? Notes { get; set; }

    public string? FirmwareVersion { get; set; }
    public int CapabilityVersion { get; set; }
    public string? CapabilityHash { get; set; }
    public string? HardwareModel { get; set; }
    // Last signed heartbeat monitoring fields; not control authorization.
    public bool? ControllerCommandStorageReady { get; set; }
    public bool? ControllerSensorReadSupported { get; set; }
    public int? ControllerRssiDbm { get; set; }
    public long? ControllerFreeHeapBytes { get; set; }
    public long? ControllerUptimeSeconds { get; set; }
    public DateTime? ControllerHealthAt { get; set; }
    public decimal? BatteryLevel { get; set; }
    public decimal? RssiDbm { get; set; }
    public DeviceStatus Status { get; set; } = DeviceStatus.Offline;
    public DateTime? LastSeenAt { get; set; }
    // For a station USB camera, LastSeenAt is the last verified frame, even after a failed check.
    public Guid? WaterBenchCameraStationId { get; set; }
    public DateTime? CameraProbedAt { get; set; }
    public string? ApiKey { get; set; } // API key for edge sync

    /// <summary>Kiosk đã duyệt controller này. Null = luồng cũ, chưa gắn kiosk.</summary>
    public Guid? KioskId { get; set; }

    /// <summary>Unprovisioned | Pending | Approved | Online | Offline | Revoked. Mặc định Approved để board đang chạy không bị chặn.</summary>
    public string EdgeState { get; set; } = "Approved";

    /// <summary>SHA-256 hex của credential controller. Không phải secret của Kiosk.</summary>
    public string? CredentialHash { get; set; }

    /// <summary>Secret một lần, Kiosk lấy rồi xóa. Không trả về Desktop.</summary>
    public string? PendingSecret { get; set; }

    // Navigation
    public FarmingArea? FarmingArea { get; set; }
    public ICollection<Sensor> Sensors { get; set; } = new List<Sensor>();
}

/// <summary>Dữ liệu đo nước từ IoT — MOD-IOT</summary>
public class WaterMeasurement : BaseEntity
{
    public Guid SensorId { get; set; }
    public Guid? WaterSystemId { get; set; }
    public decimal Value { get; set; }
    public string? Unit { get; set; }
    public DateTime MeasuredAt { get; set; }
    public string? Source { get; set; } // realtime, hdf5
    public string? EdgeEventKey { get; set; } // SHA-256 of edge event ID, scoped to SensorId
    public DateTime? ReceivedAt { get; set; }
    public string? DataQuality { get; set; }
    // Ingestion-time scope; null for legacy, backfill or ambiguous location.
    public Guid? ObservedAreaId { get; set; }
    public Guid? ObservedRowId { get; set; }
    public string? ObservedSensorType { get; set; }

    // Navigation
    public Sensor? Sensor { get; set; }
    public WaterSystem? WaterSystem { get; set; }
}

/// <summary>Upload file HDF5 từ Kiosk edge — Edge Sync</summary>
public class Hdf5Upload : BaseEntity
{
    public Guid? DeviceId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string StoragePath { get; set; } = string.Empty; // MinIO object key
    public string? Checksum { get; set; }
    public long FileSizeBytes { get; set; }
    public DateTime ChunkStartTime { get; set; }
    public DateTime ChunkEndTime { get; set; }
    public string Status { get; set; } = "pending"; // pending, processed, error

    // Navigation
    public Device? Device { get; set; }
}

public class ControllerPort : BaseEntity
{
    public Guid DeviceId { get; set; }
    public Device Device { get; set; } = null!;
    public string PortCode { get; set; } = "";
    public string PortType { get; set; } = "";
    public int? Channel { get; set; }
    public int? Gpio { get; set; }
    public int? SecondaryGpio { get; set; }
    public string? ActiveLevel { get; set; }
    public string? SensorCode { get; set; }
    public int ConfigVersion { get; set; }
    public bool IsPresent { get; set; }
    public bool? ReportedOn { get; set; }
    public string CommissioningStatus { get; set; } = "Pending";
    public DateTime LastReportedAt { get; set; }
}

public class SensorCalibration : BaseEntity
{
    public Guid SensorId { get; set; }
    public Guid ActorId { get; set; }
    public DateTime PerformedAt { get; set; }
    public decimal ReferenceValue { get; set; }
    public decimal ObservedValue { get; set; }
    public string Unit { get; set; } = "";
    public string Method { get; set; } = "";
    public string Result { get; set; } = "";
    public string? Note { get; set; }
}

public class SensorDiagnosticRun : BaseEntity
{
    public Guid SensorId { get; set; }
    public Guid DeviceId { get; set; }
    public Guid RequestedBy { get; set; }
    public int ConfigurationVersion { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime ExpiresAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? MeasuredAt { get; set; }
    public decimal? Value { get; set; }
    public string? Unit { get; set; }
    public string? ResultMessage { get; set; }
}
