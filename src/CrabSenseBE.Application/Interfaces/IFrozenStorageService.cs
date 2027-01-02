using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.FrozenStorage;

namespace CrabSenseBE.Application.Interfaces;

public interface IFrozenStorageService
{
    Task<ApiResponse> DisposeExpiredLotAsync(Guid id, DisposeExpiredFrozenLotRequest request, CancellationToken ct);
    Task<ApiResponse<FrozenCabinetOverview>> GetCabinetsAsync(Guid area, CancellationToken ct);
    Task<ApiResponse> DeleteCabinetAsync(Guid area, Guid cabinetId, CancellationToken ct);
    Task<ApiResponse> DeleteBinAsync(Guid area, Guid cabinetId, Guid binId, CancellationToken ct);
    Task<ApiResponse<Guid>> SaveCabinetAsync(Guid area, Guid? id, SaveFrozenCabinet request, CancellationToken ct);
    Task<ApiResponse<Guid>> SaveBinAsync(Guid area, Guid cabinetId, Guid? id, SaveFrozenBin request, CancellationToken ct);
    Task<ApiResponse> ReleasePlacementAsync(ReleaseFrozenPlacementRequest request, CancellationToken ct);
    Task<ApiResponse> ScanDispatchAsync(Guid id, ScanFrozenDispatchRequest request, CancellationToken ct);
    Task<ApiResponse<Guid>> AssignDispatchAsync(AssignFrozenDispatchRequest request, CancellationToken ct);
    Task<ApiResponse<IReadOnlyList<FrozenDispatchDto>>> ListDispatchesAsync(Guid areaId, CancellationToken ct);
    Task<ApiResponse> CancelDispatchAsync(Guid id, CancelFrozenDispatchRequest request, CancellationToken ct);
    Task<ApiResponse> RescheduleDispatchAsync(Guid id, RescheduleFrozenDispatchRequest request, CancellationToken ct);
    Task<ApiResponse> ReassignDispatchAsync(Guid id, ReassignFrozenDispatchRequest request, CancellationToken ct);
    Task<ApiResponse> ConfirmDispatchAsync(Guid id, ConfirmFrozenDispatchRequest request, CancellationToken ct);

    Task<ApiResponse<IEnumerable<FrozenLotDto>>> GetAllAsync(
        CancellationToken ct = default, FrozenLotListFilter? filter = null);

    Task<ApiResponse<FrozenLotDto>> GetByIdAsync(
        Guid id,
        CancellationToken ct = default);

    Task<ApiResponse<FrozenLotDto>> CreateAsync(
        CreateFrozenLotRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<FrozenLotDto>> UpdateAsync(
        Guid id,
        UpdateFrozenLotRequest request,
        CancellationToken ct = default);

    Task<ApiResponse> DeleteAsync(
        Guid id,
        CancellationToken ct = default);

    Task<ApiResponse<FrozenInventorySummaryDto>> GetInventorySummaryAsync(
    CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<FrozenStorageAgingDto>>>
    GetStorageAgingAsync(
        CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<ExpiringFrozenLotDto>>> GetExpiringLotsAsync(
    int days,
    CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<FrozenCrabItemDto>>> RegisterCrabItemsAsync(
    Guid lotId,
    RegisterFrozenCrabItemsRequest request,
    CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<FrozenCrabItemDto>>> ListCrabItemsAsync(
        Guid lotId, CancellationToken ct = default);
    Task<ApiResponse<IEnumerable<FrozenCrabItemDto>>> ReconcileCrabItemsAsync(
        Guid lotId, ReconcileFrozenItemsRequest request, CancellationToken ct = default);

    Task<ApiResponse<FrozenCrabItemDto>> GetCrabItemByBarcodeAsync(
        string barcodeValue,
        CancellationToken ct = default);

    Task<byte[]> GetCrabItemBarcodePngAsync(
    string barcodeValue,
    CancellationToken ct = default);

    Task<ApiResponse<FrozenStorageTransactionDto>> GetTransactionDetailAsync(Guid id, CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<FrozenStorageTransactionDto>>> GetTransactionsAsync(
        CancellationToken ct = default, FrozenTransactionListFilter? filter = null);

    Task<ApiResponse<FrozenStorageTransactionDto>> CreateTransactionAsync(
        CreateFrozenStorageTransactionRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<FrozenStorageTransactionDto>> ApproveTransactionAsync(
        Guid id,
        CancellationToken ct = default);

    Task<ApiResponse<FrozenStorageTransactionDto>> RejectTransactionAsync(
        Guid id,
        RejectFrozenStorageTransactionRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<FrozenStorageTransactionDto>> ExecuteTransactionAsync(
        Guid id,
        ExecuteFrozenStorageTransactionRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<FrozenInventoryAdjustmentDto>>> GetAdjustmentsAsync(
        Guid? frozenLotId = null,
        CancellationToken ct = default);

    Task<ApiResponse<IEnumerable<FrozenInventoryOpeningBalanceDto>>> GetOpeningBalancesAsync(
        CancellationToken ct = default);

    Task<ApiResponse<FrozenInventoryOpeningBalanceDto>> VerifyOpeningBalanceAsync(
        Guid id,
        VerifyFrozenOpeningBalanceRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<FrozenInventoryOpeningBalanceDto>> AssignOpeningBalanceAreaAsync(
        Guid id,
        AssignFrozenOpeningBalanceAreaRequest request,
        CancellationToken ct = default);

    Task<ApiResponse<FrozenStorageTransactionDto>> ConfirmHarvestVoucherInboundAsync(
    ConfirmHarvestVoucherInboundRequest request,
    CancellationToken ct = default);

    Task<byte[]> GetFrozenLotBarcodePngAsync(
    Guid lotId,
    CancellationToken ct = default);
    Task<ApiResponse<FrozenLotDto>> GetLotByBarcodeAsync(
    string barcodeValue,
    CancellationToken ct = default);

    Task<ApiResponse<PublicFrozenCrabTraceabilityDto>>
        GetPublicCrabTraceabilityByBarcodeAsync(
            string barcodeValue,
            CancellationToken ct = default);
    Task<ApiResponse<FrozenStorageTransactionDto>>
    CancelOutboundTransactionAsync(
        Guid id,
        CancelFrozenOutboundRequest request,
        CancellationToken ct = default);
}
