using CrabSenseBE.Application.DTOs.FrozenStorage;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Authorize(Roles = AppRoles.FarmPortal)]
[Route("api/frozen-lots")]
[Tags("Frozen Storage")]
public class FrozenStorageController : ControllerBase
{
    private readonly IFrozenStorageService _service;

    [HttpPost("{id:guid}/dispose-expired")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> DisposeExpiredLot(
        Guid id, DisposeExpiredFrozenLotRequest request, CancellationToken ct)
        => Ok(await _service.DisposeExpiredLotAsync(id, request, ct));

    public FrozenStorageController(IFrozenStorageService service)
    {
        _service = service;
    }

    [HttpGet("~/api/frozen-cabinets")]
    public async Task<IActionResult> Cabinets([FromQuery] Guid farmingAreaId, CancellationToken ct)
        => Ok(await _service.GetCabinetsAsync(farmingAreaId, ct));

    [HttpPost("~/api/frozen-cabinets")]
    [HttpPut("~/api/frozen-cabinets/{id:guid}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public async Task<IActionResult> SaveCabinet([FromQuery] Guid farmingAreaId, Guid? id,
        SaveFrozenCabinet request, CancellationToken ct)
        => Ok(await _service.SaveCabinetAsync(farmingAreaId, id, request, ct));

    [HttpPost("~/api/frozen-cabinets/{cabinetId:guid}/bins")]
    [HttpPut("~/api/frozen-cabinets/{cabinetId:guid}/bins/{id:guid}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public async Task<IActionResult> SaveBin([FromQuery] Guid farmingAreaId, Guid cabinetId, Guid? id,
        SaveFrozenBin request, CancellationToken ct)
        => Ok(await _service.SaveBinAsync(farmingAreaId, cabinetId, id, request, ct));

    [HttpDelete("~/api/frozen-cabinets/{cabinetId:guid}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public async Task<IActionResult> DeleteCabinet([FromQuery] Guid farmingAreaId, Guid cabinetId, CancellationToken ct)
        => Ok(await _service.DeleteCabinetAsync(farmingAreaId, cabinetId, ct));

    [HttpDelete("~/api/frozen-cabinets/{cabinetId:guid}/bins/{binId:guid}")]
    [Authorize(Roles = AppRoles.FarmAdministrator)]
    public async Task<IActionResult> DeleteBin([FromQuery] Guid farmingAreaId, Guid cabinetId, Guid binId, CancellationToken ct)
        => Ok(await _service.DeleteBinAsync(farmingAreaId, cabinetId, binId, ct));
    [HttpPost("~/api/frozen-storage-transactions/release-placement")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> ReleasePlacement(ReleaseFrozenPlacementRequest request, CancellationToken ct)
        => Ok(await _service.ReleasePlacementAsync(request, ct));

    [HttpPost("~/api/frozen-dispatches/{id:guid}/scan")]
    [Authorize(Roles = AppRoles.FarmStaff + "," + AppRoles.FarmManager)]
    public async Task<IActionResult> ScanDispatch(Guid id, ScanFrozenDispatchRequest request, CancellationToken ct)
        => Ok(await _service.ScanDispatchAsync(id, request, ct));

    [HttpPost("~/api/frozen-dispatches")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> AssignDispatch(AssignFrozenDispatchRequest request, CancellationToken ct)
        => Ok(await _service.AssignDispatchAsync(request, ct));

    [HttpGet("~/api/frozen-dispatches")]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    public async Task<IActionResult> ListDispatches([FromQuery] Guid farmingAreaId, CancellationToken ct)
        => Ok(await _service.ListDispatchesAsync(farmingAreaId, ct));

    [HttpPost("~/api/frozen-dispatches/{id:guid}/cancel")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> CancelDispatch(Guid id, CancelFrozenDispatchRequest request, CancellationToken ct)
        => Ok(await _service.CancelDispatchAsync(id, request, ct));

    [HttpPost("~/api/frozen-dispatches/{id:guid}/reassign")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ReassignDispatch(Guid id, ReassignFrozenDispatchRequest request, CancellationToken ct)
        => Ok(await _service.ReassignDispatchAsync(id, request, ct));


    [HttpPost("~/api/frozen-dispatches/{id:guid}/reschedule")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> RescheduleDispatch(Guid id, RescheduleFrozenDispatchRequest request, CancellationToken ct)
        => Ok(await _service.RescheduleDispatchAsync(id, request, ct));

    [HttpPost("~/api/frozen-dispatches/{id:guid}/confirm")]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    public async Task<IActionResult> ConfirmDispatch(Guid id, ConfirmFrozenDispatchRequest request, CancellationToken ct)
        => Ok(await _service.ConfirmDispatchAsync(id, request, ct));

    /// <summary>Lấy toàn bộ lô cua cấp đông.</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct,
        [FromQuery] Guid? farmingAreaId = null, [FromQuery] bool? openForInbound = null,
        [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var filter = page.HasValue || pageSize.HasValue || farmingAreaId.HasValue || openForInbound.HasValue
            ? new FrozenLotListFilter(farmingAreaId, openForInbound, page ?? 1, pageSize ?? 20)
            : null;
        return Ok(await _service.GetAllAsync(ct, filter));
    }

    /// <summary>Lấy chi tiết một lô cua cấp đông.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(
        Guid id,
        CancellationToken ct)
    {
        return Ok(await _service.GetByIdAsync(id, ct));
    }

    /// <summary>Tạo một lô cua cấp đông.</summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Create(
        [FromBody] CreateFrozenLotRequest request,
        CancellationToken ct)
    {
        var response = await _service.CreateAsync(request, ct);

        return CreatedAtAction(
            nameof(GetById),
            new { id = response.Data!.Id },
            response);
    }

    /// <summary>Cập nhật một lô cua cấp đông.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateFrozenLotRequest request,
        CancellationToken ct)
    {
        return Ok(await _service.UpdateAsync(id, request, ct));
    }

    /// <summary>Xóa một lô cua cấp đông.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken ct)
    {
        return Ok(await _service.DeleteAsync(id, ct));
    }


    /// <summary>Lấy thống kê tổng hợp tồn kho cấp đông.</summary>
    [HttpGet("inventory-summary")]
    public async Task<IActionResult> GetInventorySummary(
        CancellationToken ct)
    {
        return Ok(await _service.GetInventorySummaryAsync(ct));
    }

    /// <summary>
    /// Lấy danh sách lô cấp đông kèm thời gian đã lưu
    /// và số ngày còn lại trước khi hết hạn.
    /// </summary>
    [HttpGet("storage-aging")]
    public async Task<IActionResult> GetStorageAging(
        CancellationToken ct)
    {
        return Ok(await _service.GetStorageAgingAsync(ct));
    }

    /// <summary>
    /// Lấy danh sách lô cấp đông sắp hết thời gian bảo quản.
    /// </summary>
    [HttpGet("expiring")]
    public async Task<IActionResult> GetExpiringLots(
        [FromQuery] int days = 30,
        CancellationToken ct = default)
    {
        return Ok(await _service.GetExpiringLotsAsync(days, ct));
    }

    /// <summary>
    /// Ghi nhận từng cua trong lô và tạo một barcode riêng cho mỗi cua.
    /// </summary>
    [HttpPost("{lotId:guid}/crab-items")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> RegisterCrabItems(
        Guid lotId,
        [FromBody] RegisterFrozenCrabItemsRequest request,
        CancellationToken ct)
        => Ok(await _service.RegisterCrabItemsAsync(lotId, request, ct));

    /// <summary>
    /// Tra cứu thông tin một cua cấp đông bằng barcode.
    /// Người gọi phải đăng nhập.
    /// </summary>
    [HttpGet("{lotId:guid}/crab-items")]
    public async Task<IActionResult> ListCrabItems(Guid lotId, CancellationToken ct)
        => Ok(await _service.ListCrabItemsAsync(lotId, ct));

    [HttpPost("{lotId:guid}/crab-items/reconcile")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ReconcileCrabItems(Guid lotId, [FromBody] ReconcileFrozenItemsRequest request, CancellationToken ct)
        => Ok(await _service.ReconcileCrabItemsAsync(lotId, request, ct));

    [HttpGet("crab-items/barcode/{barcodeValue}")]
    [Authorize]
    public async Task<IActionResult> GetCrabItemByBarcode(
        string barcodeValue,
        CancellationToken ct)
        => Ok(await _service.GetCrabItemByBarcodeAsync(barcodeValue, ct));

    /// <summary>
    /// Tạo ảnh PNG Code 128 để in barcode cho một cua cấp đông.
    /// Route này yêu cầu đăng nhập do controller có [Authorize].
    /// </summary>
    [HttpGet("crab-items/barcode/{barcodeValue}/image.png")]
    [Authorize]
    [Produces("image/png")]
    public async Task<IActionResult> GetCrabItemBarcodePng(
        string barcodeValue,
        CancellationToken ct)
    {
        var bytes = await _service.GetCrabItemBarcodePngAsync(barcodeValue, ct);

        // Trình duyệt tải về ảnh PNG để người dùng in tem.
        return File(bytes, "image/png", $"crab-{barcodeValue}.png");
    }

    /// <summary>Danh sách phiếu nhập/xuất kho trong khu được phân công.</summary>
    [HttpGet("~/api/frozen-storage-transactions")]
    public async Task<IActionResult> GetTransactions(CancellationToken ct,
        [FromQuery] Guid? farmingAreaId = null, [FromQuery] Guid? frozenLotId = null,
        [FromQuery] FrozenStorageTransactionType? type = null, [FromQuery] bool? openOnly = null,
        [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var filter = page.HasValue || pageSize.HasValue || farmingAreaId.HasValue || frozenLotId.HasValue || type.HasValue || openOnly.HasValue
            ? new FrozenTransactionListFilter(farmingAreaId, frozenLotId, type, openOnly, page ?? 1, pageSize ?? 20)
            : null;
        return Ok(await _service.GetTransactionsAsync(ct, filter));
    }

    [HttpGet("~/api/frozen-storage-transactions/{id:guid}")]
    public async Task<IActionResult> GetTransactionDetail(Guid id, CancellationToken ct)
        => Ok(await _service.GetTransactionDetailAsync(id, ct));

    /// <summary>FS lập phiếu nhập hoặc xuất kho; chưa cập nhật số tồn.</summary>
    [HarvestMutation]
    [HttpPost("~/api/frozen-storage-transactions")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> CreateTransaction(
        [FromBody] CreateFrozenStorageTransactionRequest request,
        CancellationToken ct)
        => Ok(await _service.CreateTransactionAsync(request, ct));

    /// <summary>
    /// FM duyệt phiếu. Nhập kho từ Harvest Voucher cập nhật tồn ngay;
    /// các giao dịch khác cần Staff thực hiện riêng.
    /// </summary>
    [HttpPost("~/api/frozen-storage-transactions/{id:guid}/approve")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ApproveTransaction(Guid id, CancellationToken ct)
        => Ok(await _service.ApproveTransactionAsync(id, ct));

    /// <summary>FM từ chối phiếu nhập/xuất.</summary>
    [HttpPost("~/api/frozen-storage-transactions/{id:guid}/reject")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> RejectTransaction(
        Guid id,
        [FromBody] RejectFrozenStorageTransactionRequest request,
        CancellationToken ct)
        => Ok(await _service.RejectTransactionAsync(id, request, ct));

    /// <summary>FS ghi số lượng/trọng lượng thực tế và cập nhật tồn kho đúng một lần.</summary>
    [HttpPost("~/api/frozen-storage-transactions/{id:guid}/execute")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> ExecuteTransaction(
        Guid id,
        [FromBody] ExecuteFrozenStorageTransactionRequest request,
        CancellationToken ct)
        => Ok(await _service.ExecuteTransactionAsync(id, request, ct));

    /// <summary>Nhật ký biến động tồn kho trong khu được phân công.</summary>
    [HttpGet("~/api/frozen-inventory-adjustments")]
    public async Task<IActionResult> GetAdjustments(
        [FromQuery] Guid? frozenLotId,
        CancellationToken ct)
        => Ok(await _service.GetAdjustmentsAsync(frozenLotId, ct));

    /// <summary>FA/FM xem số dư đầu kỳ; FA còn thấy hàng đợi legacy chưa xác định khu.</summary>
    [HttpGet("~/api/frozen-opening-balances")]
    [Authorize(Roles = AppRoles.FarmAdministrator + "," + AppRoles.FarmManager)]
    public async Task<IActionResult> GetOpeningBalances(CancellationToken ct)
        => Ok(await _service.GetOpeningBalancesAsync(ct));

    /// <summary>FM xác nhận số dư đầu kỳ; không làm thay đổi tồn hiện tại.</summary>
    [HttpPost("~/api/frozen-opening-balances/{id:guid}/verify")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> VerifyOpeningBalance(
        Guid id,
        [FromBody] VerifyFrozenOpeningBalanceRequest request,
        CancellationToken ct)
        => Ok(await _service.VerifyOpeningBalanceAsync(id, request, ct));

    /// <summary>FA/FM gán khu cho số dư legacy khi có bằng chứng lịch sử hợp lệ.</summary>
    [HttpPost("~/api/frozen-opening-balances/{id:guid}/assign-area")]
    [Authorize(Roles = AppRoles.FarmAdministrator + "," + AppRoles.FarmManager)]
    public async Task<IActionResult> AssignOpeningBalanceArea(
        Guid id,
        [FromBody] AssignFrozenOpeningBalanceAreaRequest request,
        CancellationToken ct)
        => Ok(await _service.AssignOpeningBalanceAreaAsync(id, request, ct));

    /// <summary>
    /// Staff xác nhận cua đã được đưa vào lot cấp đông.
    /// Backend tự tính số lượng và khối lượng từ Harvest Line/Barcode.
    /// </summary>
    [HttpPost("~/api/frozen-storage-transactions/confirm-harvest-voucher")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [HarvestMutation(Serializable = true)]
    public async Task<IActionResult> ConfirmHarvestVoucherInbound(
        [FromBody] ConfirmHarvestVoucherInboundRequest request,
        CancellationToken ct)
        => Ok(await _service.ConfirmHarvestVoucherInboundAsync(request, ct));
    /// <summary>Tạo ảnh barcode Code 128 cho mã lô cấp đông.</summary>
    [HttpGet("{id:guid}/barcode.png")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [Produces("image/png")]
    public async Task<IActionResult> GetFrozenLotBarcodePng(
        Guid id,
        CancellationToken ct)
    {
        var bytes = await _service.GetFrozenLotBarcodePngAsync(id, ct);

        return File(
            bytes,
            "image/png",
            $"frozen-lot-{id:N}-barcode.png");
    }

    /// <summary>Staff tra cứu lô cấp đông sau khi quét barcode FZ-...</summary>
    [HttpGet("barcode/{barcodeValue}")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    public async Task<IActionResult> GetLotByBarcode(
        string barcodeValue,
        CancellationToken ct)
        => Ok(await _service.GetLotByBarcodeAsync(barcodeValue, ct));

    /// <summary>Tra cứu nguồn gốc công khai của cua đông bằng barcode FC-...</summary>
    [HttpGet("~/api/public/frozen-crabs/barcode/{barcodeValue}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPublicCrabTraceability(
        string barcodeValue,
        CancellationToken ct)
        => Ok(await _service.GetPublicCrabTraceabilityByBarcodeAsync(
            barcodeValue, ct));
    /// <summary>FM hủy phiếu xuất đã duyệt nhưng chưa thực hiện và giải phóng giữ chỗ của lô.</summary>
    [HttpPost("~/api/frozen-storage-transactions/{id:guid}/cancel")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> CancelOutboundTransaction(
    Guid id,
    [FromBody] CancelFrozenOutboundRequest request,
    CancellationToken ct)
    => Ok(await _service.CancelOutboundTransactionAsync(id, request, ct));

}
