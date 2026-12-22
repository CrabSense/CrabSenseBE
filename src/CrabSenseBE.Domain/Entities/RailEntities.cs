using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Một khung ray trong một khu nuôi. Không có bảng farms.
/// Giới hạn hiện tại nằm trên dòng này. Lịch sử đổi giới hạn ghi OperationLog.
/// </summary>
public class CameraRail : BaseEntity
{
    public const string Hardware = "Hardware";
    public const string Simulation = "Simulation";
    public string OperationMode { get; set; } = Hardware;
    // Local rack axes: right, towards the aisle, up. These are not machine stops.
    public decimal OffsetXmm { get; set; }
    public decimal OffsetYmm { get; set; }
    public decimal OffsetZmm { get; set; }
    public string CalibrationStatus { get; set; } = "Unverified";
    public Guid FarmingAreaId { get; set; }
    public Guid? FarmingRowId { get; set; }
    public Guid? ControllerDeviceId { get; set; }
    public Guid? KioskId { get; set; }
    public string Code { get; set; } = string.Empty;
    // 2026-11-30 23:39 (+07): quản trị hệ thống cho trại dùng khung hay tạm khóa.
    public bool IsEnabled { get; set; } = true;
    // 2026-11-29 20:15 (+07): camera gắn trên khung, và vị trí mạch báo gần nhất.
    public Guid? CameraDeviceId { get; set; }
    public decimal? PositionXmm { get; set; }
    public decimal? PositionZmm { get; set; }
    public int TierCount { get; set; } = 3;
    public int ColumnCount { get; set; } = 2;
    // 2026-11-30 22:47 (+07): tốc độ đặt theo phần trăm mức tối đa của từng trục. Cột mm/s cũ giữ lại để lùi bản được.
    public int SpeedMmPerSec { get; set; } = 40;
    public int SpeedPercent { get; set; } = 20;
    // 2026-11-30 22:47 (+07): mạch báo đang chỉnh tay (động cơ nhả lực).
    public bool MotorsReleased { get; set; }
    public bool? LimitsEnabled { get; set; }
    public int? LimitOpen { get; set; }
    public string? FaultReason { get; set; }
    public int SettleMs { get; set; } = 300;
    public bool UseIrLamp { get; set; }
    public int CaptureRetries { get; set; } = 2;
    public string? JogAxis { get; set; }
    public decimal? JogDistanceMm { get; set; }
    // 2026-12-01 10:33 (+07): điểm đến của lệnh "đưa camera tới điểm" đang chờ.
    public decimal? TargetXmm { get; set; }
    public decimal? TargetZmm { get; set; }
    public bool IsHomed { get; set; }
    public bool InError { get; set; }
    public bool SchedulePaused { get; set; }
    // 2026-11-29 19:25 (+07): ghi rõ định dạng mới của chuỗi.
    /// <summary>Khóa cụm lịch đang theo, thêm "|số phút" khi cụm không dài đúng 15 phút.
    /// Tiền tố gap: nghĩa là cụm đó đã đóng khi hết giờ.</summary>
    public string? ScheduleRound { get; set; }
    /// <summary>Lần về gốc gần nhất. Lượt chạy trước mốc này không tính cho vòng lịch.</summary>
    public DateTime? LastHomedAt { get; set; }
    /// <summary>Lúc việc hiện tại chuyển sang stopped. Hết hạn ảnh tính từ đây.</summary>
    public DateTime? CurrentStoppedAt { get; set; }
    public decimal MaxXmm { get; set; }
    public decimal MaxZmm { get; set; }
    public string? CurrentKind { get; set; }
    public Guid? CurrentBoxId { get; set; }
    public string? CurrentPhase { get; set; }
    public DateTime? CurrentLeasedAt { get; set; }
    public int CurrentAttempts { get; set; }
    public bool CurrentGap { get; set; }
}

/// <summary>Ô trên khung ray, trỏ tới hộp đang có.</summary>
public class RailBoxSlot : BaseEntity
{
    public Guid CameraRailId { get; set; }
    public Guid BoxId { get; set; }
    public int Tier { get; set; }
    public int Column { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Paused { get; set; }
    public string? PauseReason { get; set; }
    public decimal? StopXmm { get; set; }
    public decimal? StopZmm { get; set; }
    public string StopStatus { get; set; } = "missing";
}

/// <summary>Yêu cầu chụp ngay. Ảnh và phiên chụp chưa lưu ở đây.</summary>
public class RailCaptureRequest : BaseEntity
{
    public Guid CameraRailId { get; set; }
    public Guid BoxId { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string Status { get; set; } = "waiting";
}

/// <summary>Một mốc mở cửa sổ. Cửa sổ dài 15 phút và có thể qua nửa đêm.</summary>
public class RailCaptureSchedule : BaseEntity
{
    public Guid CameraRailId { get; set; }
    public int MinuteOfDay { get; set; }
    public string Days { get; set; } = "1111111";
    public bool Enabled { get; set; } = true;
}

/// <summary>Một lần chạy. Ảnh gắn MediaAsset khi đã có file.</summary>
public class RailCaptureRun : BaseEntity
{
    public Guid CameraRailId { get; set; }
    public Guid? BoxId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Phase { get; set; } = "moving";
    public int Attempts { get; set; }
    public bool Gap { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    public Guid? MediaAssetId { get; set; }
    // 2026-11-29 20:15 (+07): lý do lỗi hoặc hụt ảnh.
    public string? Reason { get; set; }
}
