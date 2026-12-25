using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;

namespace CrabSenseBE.Application.Interfaces;

public interface IHarvestAssignmentService
{
    Task<ApiResponse<IReadOnlyList<HarvestDueCrabDto>>> ListDueCrabsAsync(Guid areaId, CancellationToken ct);

    Task<ApiResponse<HarvestAssignmentDto>> CreateAssignmentAsync(
        CreateHarvestAssignmentRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<HarvestAssignmentResultDto>> SubmitAssignmentResultsAsync(
        Guid assignmentId,
        SubmitHarvestAssignmentResultsRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<HarvestAssignmentListItemDto>>> GetAssignmentsAsync(
    Guid? farmingAreaId = null,
    CancellationToken ct = default,
    int? page = null,
    int? pageSize = null,
    bool? finished = null,
    string? search = null);

    Task<ApiResponse<HarvestAssignmentDetailDto>> GetAssignmentByIdAsync(
        Guid assignmentId,
        CancellationToken ct = default);

    Task<ApiResponse<HarvestAssignmentDto>> AcceptAssignmentAsync(
    Guid assignmentId,
    CancellationToken ct = default);

    Task<ApiResponse<HarvestAssignmentResultDto>> CompleteAssignmentAsync(
    Guid assignmentId,
    CompleteHarvestAssignmentRequest request,
    CancellationToken ct = default);

    Task<ApiResponse<HarvestAssignmentResultDto>> CancelAssignmentAsync(Guid assignmentId, ReviewHarvestAssignmentRequest request, CancellationToken ct = default);
    Task<ApiResponse<HarvestAssignmentResultDto>> ReassignAssignmentAsync(Guid assignmentId, ReassignHarvestAssignmentRequest request, CancellationToken ct = default);
    Task<ApiResponse<HarvestAssignmentResultDto>> TakeOverAssignmentAsync(Guid assignmentId, TakeOverHarvestAssignmentRequest request, CancellationToken ct = default);
    Task<ApiResponse<HarvestAssignmentResultDto>> SkipAssignmentLineAsync(Guid assignmentId, Guid lineId, SkipHarvestAssignmentLineRequest request, CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<HarvestAssignmentStaffDto>>> GetStaffForAreaAsync(
    Guid farmingAreaId,
    CancellationToken ct = default);
    Task<ApiResponse<IEnumerable<AiHarvestCandidateDto>>> GetAiCandidatesAsync(
    Guid farmingAreaId,
    Guid? boxId = null,
    int take = 100,
    CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<MoltingAiHistoryDto>>> GetMoltingHistoryAsync(
        Guid farmingAreaId,
        DateOnly? from,
        DateOnly? to,
        string? outcome,
        string? search,
        CancellationToken ct = default);
}
