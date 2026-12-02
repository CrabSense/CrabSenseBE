using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.BoxInspections;

namespace CrabSenseBE.Application.Interfaces;

// 2026-12-01 10:03 (+07): giao việc kiểm tra hộp (UC-19).
public interface IBoxInspectionService
{
    Task<ApiResponse<BoxInspectionDto>> CreateAsync(CreateBoxInspectionRequest request, CancellationToken ct = default);

    Task<ApiResponse<IReadOnlyList<BoxInspectionDto>>> ListAsync(
        Guid? farmingAreaId, Guid? boxId, string? status, CancellationToken ct = default);

    Task<ApiResponse<BoxInspectionDto>> AcceptAsync(Guid id, CancellationToken ct = default);

    Task<ApiResponse<BoxInspectionDto>> CompleteAsync(
        Guid id, CompleteBoxInspectionRequest request, CancellationToken ct = default);

    Task<ApiResponse<BoxInspectionDto>> CancelAsync(
        Guid id, CancelBoxInspectionRequest request, CancellationToken ct = default);
}
