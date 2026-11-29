using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Một khung ray trong một khu nuôi. Không có bảng farms.
/// Giới hạn hiện tại nằm trên dòng này. Lịch sử đổi giới hạn ghi OperationLog.
/// </summary>
public class CameraRail : BaseEntity
{
    public Guid FarmingAreaId { get; set; }
    public Guid? FarmingRowId { get; set; }
    public Guid ControllerDeviceId { get; set; }
    public Guid? KioskId { get; set; }
    public string Code { get; set; } = string.Empty;
    public int TierCount { get; set; } = 3;
    public int ColumnCount { get; set; } = 2;
    public int SpeedMmPerSec { get; set; } = 40;
    public int SettleMs { get; set; } = 300;
    public bool UseIrLamp { get; set; }
    public int CaptureRetries { get; set; } = 2;
    public string? JogAxis { get; set; }
    public decimal? JogDistanceMm { get; set; }
    public bool IsHomed { get; set; }
    public bool InError { get; set; }
    public bool SchedulePaused { get; set; }
    /// <summary>Cửa sổ lịch đang chạy và hộp vừa lấy. Đổi cửa sổ thì đi lại từ đầu.</summary>
    public string? ScheduleRound { get; set; }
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

/// <summary>Một mốc giờ trong ngày. Cửa sổ 15 phút, không bọc qua nửa đêm.</summary>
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
}
