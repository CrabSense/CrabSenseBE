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
    public bool IsHomed { get; set; }
    public bool InError { get; set; }
    public bool SchedulePaused { get; set; }
    public decimal MaxXmm { get; set; }
    public decimal MaxZmm { get; set; }
    public string? CurrentKind { get; set; }
    public Guid? CurrentBoxId { get; set; }
    public string? CurrentPhase { get; set; }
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
