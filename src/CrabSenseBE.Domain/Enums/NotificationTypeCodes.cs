namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Mã loại thông báo dùng chung BE ↔ client. Mỗi mã tương ứng 1 dòng NotificationRule.
/// </summary>
public static class NotificationTypeCodes
{
    public const string SensorThreshold = "sensor_threshold";
    public const string SensorDisconnect = "sensor_disconnect";
    public const string DeviceDisconnect = "device_disconnect";
    public const string KioskDisconnect = "kiosk_disconnect";
    public const string RailCaptureFailed = "rail_capture_failed";
    public const string RailAiFailed = "rail_ai_failed";
    public const string RasRelayOn = "ras_relay_on";
    public const string RasRelayOff = "ras_relay_off";
    public const string TankOverflow = "tank_overflow";
    public const string TankEmpty = "tank_empty";
    public const string AssignmentAssigned = "assignment_assigned";                 // Staff có nhiệm vụ mới
    public const string AssignmentChanged = "assignment_changed";                   // Staff có nhiệm vụ bị thay đổi
    public const string CrabLotStockingShortfallReported = "crab_lot_stocking_shortfall_reported";
    public const string CrabLotStockingProgressUpdated = "crab_lot_stocking_progress_updated";
    public const string CrabLotStockingStarted = "crab_lot_stocking_started";
    public const string CrabLotStockingShortfallApproved = "crab_lot_stocking_shortfall_approved";
    public const string CrabLotStockingOverdue = "crab_lot_stocking_overdue";
    public const string CrabLotStockingCompleted = "crab_lot_stocking_completed";
    public const string AssignmentCompleted = "assignment_completed";               // Manager nhận thông báo Staff đã hoàn thành nhiệm vụ
    public const string CrabLotAreaInspectionOverdue = "crab_lot_area_inspection_overdue";
    public const string CrabLotInspectionReportSubmitted = "crab_lot_inspection_report_submitted";
    public const string CrabLotInspectionReportApproved = "crab_lot_inspection_report_approved";
    public const string CrabLotInspectionReportRejected = "crab_lot_inspection_report_rejected";
    public const string MortalityPending = "mortality_pending";                     // Manager xác nhận báo cáo cua chết
    public const string MortalityRecorded = "mortality_recorded";
    public const string DirectHarvestRecorded = "direct_harvest_recorded";
    public const string HarvestInboundPending = "harvest_inbound_pending";           // Manager duyệt nhập kho
    public const string OutboundPendingApproval = "outbound_pending_approval";       // Manager duyệt xuất kho
    public const string HarvestInboundApproved = "harvest_inbound_approved";         // Staff nhận thông báo Manager đã duyệt nhập kho
    public const string HarvestInboundRejected = "harvest_inbound_rejected";
    public const string OutboundApproved = "outbound_approved";                      // Staff nhận thông báo Manager đã duyệt xuất kho
    public const string OutboundRejected = "outbound_rejected";                      // Staff nhận thông báo Manager đã từ chối xuất kho
    public const string OutboundCompletedManager = "outbound_completed_manager";     // Manager nhận thông báo Staff đã hoàn thành xuất kho
    public const string OutboundCompletedStaff = "outbound_completed_staff";         // Staff nhận thông báo Manager đã hoàn thành xuất kho
    public const string CrabMolting = "crab_molting";

    /// <summary>Loại mặc định khi caller không truyền mã.</summary>
    public const string System = "system";

    /// <summary>Cảnh báo vận hành — chịu NotificationPrefs.WarningsEnabled.</summary>
    public static readonly IReadOnlyList<string> EquipmentDisconnectTypes =
        Array.AsReadOnly(new[] { SensorDisconnect, DeviceDisconnect, KioskDisconnect });

    public static readonly IReadOnlyList<string> FarmAdminOnlyDeviceAlertTypes =
        Array.AsReadOnly(new[] { SensorDisconnect, DeviceDisconnect, KioskDisconnect, RailCaptureFailed, RailAiFailed });

    public static bool IsWarningType(string? typeCode) => typeCode is
        SensorThreshold or TankOverflow or TankEmpty or RailCaptureFailed or RailAiFailed;
}
