using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Entities;

// 2026-12-01 10:03 (+07): việc kiểm tra hộp (UC-19). Quản lý trại giao hộp kèm hạn và hướng dẫn; nhân viên nhận việc, xem ảnh
// hộp được giao và ghi kết quả. Không tạo quyết định thu.
public class BoxInspectionAssignment : BaseEntity
{
    public Guid FarmingAreaId { get; set; }
    public Guid BoxId { get; set; }
    public Guid AssignedToUserId { get; set; }
    public Guid AssignedByUserId { get; set; }
    public DateTime DueAt { get; set; }
    public string Instructions { get; set; } = string.Empty;
    public BoxInspectionStatus Status { get; set; } = BoxInspectionStatus.Assigned;

    public DateTime? AcceptedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public Guid? CompletedByUserId { get; set; }
    public string? ResultNote { get; set; }
    public DateTime? CancelledAt { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public string? CancelReason { get; set; }
}
