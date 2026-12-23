using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.DTOs.Media;

namespace CrabSenseBE.Application.Interfaces;

/// <summary>CRUD lô cua.</summary>
public interface IFarmLotService
{
    Task<ApiResponse<IEnumerable<CrabLotDto>>> GetLotsAsync(CancellationToken ct = default);
    Task<ApiResponse<List<CrabLotAreaCapacityDto>>> GetImportCapacityAsync(IReadOnlyList<Guid> areaIds, Guid? lotId = null, CancellationToken ct = default);
    Task<ApiResponse<int>> GetStockingCapacityAsync(Guid lotId, Guid areaId, CancellationToken ct = default);
    Task<ApiResponse<CrabLotDto>> GetLotByIdAsync(Guid id, CancellationToken ct = default);
    Task<CrabLotActivityHistoryDto> GetActivityHistoryAsync(Guid id, int offset, CancellationToken ct = default);
    Task<ApiResponse<NextCrabLotCodeDto>> GetNextLotCodeAsync(DateTime? importDate = null, CancellationToken ct = default);
    Task<ApiResponse<Guid>> UploadTemporaryImageAsync(CrabImageFile file, CancellationToken ct = default);
    Task<ApiResponse> RemoveTemporaryImageAsync(Guid id, CancellationToken ct = default);
    Task<ApiResponse<CrabLotDto>> CreateLotIdempotentAsync(CreateCrabLotRequest req, string key, CancellationToken ct = default);
    Task<ApiResponse<CrabLotDto>> CreateLotAsync(CreateCrabLotRequest req, CancellationToken ct = default);
    Task<ApiResponse<CrabLotDto>> AdjustAreaPlanAsync(Guid id, AdjustCrabLotAreaPlanRequest req, CancellationToken ct = default);
    Task<ApiResponse<CrabLotDto>> UpdateLotAsync(Guid id, UpdateCrabLotRequest req, CancellationToken ct = default);
    Task<ApiResponse> DeleteLotAsync(Guid id, CancellationToken ct = default);
    Task<ApiResponse> SoftDeleteLotAsync(Guid id, string reason, CancellationToken ct = default);
    Task<ApiResponse<CrabLotDto>> CloseLotAsync(Guid id, CloseCrabLotRequest req, CancellationToken ct = default);
    Task<ApiResponse<IReadOnlyList<CrabImageDto>>> UploadImagesAsync(
        Guid lotId,
        IReadOnlyList<CrabImageFile> files,
        Guid? uploadedBy,
        CancellationToken ct = default);
    Task<CrabImageContent?> GetPhotoAsync(Guid lotId, int index, CancellationToken ct = default);
}
