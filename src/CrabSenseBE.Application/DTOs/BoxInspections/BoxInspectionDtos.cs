namespace CrabSenseBE.Application.DTOs.BoxInspections;

// 2026-12-01 10:03 (+07): dữ liệu việc kiểm tra hộp. Không kèm báo cáo AI.
public record CreateBoxInspectionRequest(
    Guid BoxId,
    Guid AssignedToUserId,
    DateTime DueAt,
    string? Instructions);

public record CompleteBoxInspectionRequest(string? ResultNote);

public record CancelBoxInspectionRequest(string? Reason);

public record BoxInspectionDto(
    Guid Id,
    Guid FarmingAreaId,
    string AreaName,
    Guid BoxId,
    string BoxCode,
    string? RowCode,
    IReadOnlyList<string> CrabCodes,
    Guid AssignedToUserId,
    string AssignedToName,
    Guid AssignedByUserId,
    string AssignedByName,
    DateTime DueAt,
    string Instructions,
    string Status,
    bool IsOverdue,
    DateTime CreatedAt,
    DateTime? AcceptedAt,
    DateTime? CompletedAt,
    string? CompletedByName,
    string? ResultNote,
    DateTime? CancelledAt,
    string? CancelReason);
