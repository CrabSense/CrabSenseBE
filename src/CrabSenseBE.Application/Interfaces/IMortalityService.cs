using CrabSenseBE.Application.DTOs.Mortality;

namespace CrabSenseBE.Application.Interfaces;

/// <summary>
/// Service quản lý việc ghi nhận và truy vấn cua chết.
/// </summary>
public interface IMortalityService
{
    /// <summary>
    /// Staff ghi nhận cua chết và cập nhật trạng thái ngay, không qua bước Manager duyệt.
    /// </summary>
    Task<MortalityRecordDto> RecordMortalityAsync(
        Guid recordedBy,
        RecordMortalityRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lấy danh sách các bản ghi cua chết.
    /// </summary>
    Task<IReadOnlyList<MortalityRecordDto>>
        GetMortalityRecordsAsync(
            CancellationToken cancellationToken = default);

    /// <summary>Chỉ xử lý hồ sơ PendingDeath tạo bởi luồng cũ; không dùng cho ghi nhận mới.</summary>
    Task<MortalityRecordDto> ConfirmMortalityAsync(
        Guid id,
        Guid confirmedBy,
        ConfirmMortalityRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Chỉ xử lý hồ sơ PendingDeath tạo bởi luồng cũ; không dùng cho ghi nhận mới.</summary>
    Task<MortalityRecordDto> ConfirmPendingByCrabAsync(
        Guid crabId,
        Guid confirmedBy,
        ConfirmMortalityRequest request,
        CancellationToken cancellationToken = default);

}
