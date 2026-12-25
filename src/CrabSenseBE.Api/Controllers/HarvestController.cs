using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace CrabSenseBE.Api.Controllers;

/// <summary>
/// Quản lý phiếu thu hoạch và thống kê sản lượng.
/// </summary>
[ApiController]
[Route("api/harvest-vouchers")]
[Authorize(Roles = AppRoles.FarmPortal)]
[Tags("20. CRUD — Harvest")]
[Produces("application/json")]
public class HarvestController : ControllerBase
{
    private readonly IHarvestService _harvestService;
    private readonly ICrabImageService _images;

    private readonly IHarvestAssignmentService _assignmentService;

    public HarvestController(IHarvestService harvestService, ICrabImageService images, IHarvestAssignmentService assignmentService)
    {
        _harvestService = harvestService;
        _images = images;
        _assignmentService = assignmentService;
    }

    /// <summary>
    /// [CREATE] Upload ảnh cho phiếu thu hoạch vào {khu}/ThuHoach/{mã phiếu}.
    /// Gọi SAU khi tạo phiếu (cần id để biết thư mục). Form field: files (nhiều file).
    /// Ảnh được append vào photoUrls của phiếu và album của các con cua trong phiếu.
    /// </summary>
    [HttpPost("{id:guid}/images")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [RequestSizeLimit(30_000_000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadImages(
        Guid id,
        [FromForm] List<IFormFile>? files,
        IFormFile? file,
        [FromForm] bool replace = false,
        CancellationToken ct = default)
    {
        _ = await _harvestService.GetByIdAsync(id, ct);
        return Ok(await _images.UploadAsync(
            ToImageFiles(files, file), null, id, TryGetUserId(), ct, replace));
    }

    /// <summary>
    /// [READ] Lấy danh sách phiếu thu hoạch.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetAll(
        [FromQuery] Guid? farmingAreaId,
        CancellationToken ct, [FromQuery] Guid? boxId = null,
        [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null,
        [FromQuery] string? qualityGrade = null, [FromQuery] int page = 1, [FromQuery] int? limit = null)
    {
        var result = await _harvestService.GetAllAsync(farmingAreaId, ct,
            new HarvestQuery(boxId, startDate, endDate, qualityGrade, page, limit));

        return Ok(result);
    }

    /// <summary>[READ] KPI thu hoạch: có thể thu, hôm nay, chờ bán.</summary>
    [HttpGet("overview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Overview(
        [FromQuery] Guid? farmingAreaId,
        CancellationToken ct)
        => Ok(await _harvestService.GetOverviewAsync(farmingAreaId, ct));

    /// <summary>
    /// [READ] Lấy chi tiết một phiếu thu hoạch.
    /// </summary>
    /// <param name="id">ID phiếu thu hoạch.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(
        Guid id,
        CancellationToken ct)
    {
        var result = await _harvestService.GetByIdAsync(id, ct);

        return Ok(result);
    }

    /// <summary>
    /// [CREATE] Tạo phiếu thu hoạch mới.
    /// </summary>
    /// <remarks>
    /// Backend tự tính:
    /// - Tổng số lượng
    /// - Tổng khối lượng
    /// - Số lượng cua lột
    /// - Tỷ lệ cua lột
    ///
    /// CreatedBy được lấy từ JWT, không truyền trong request body.
    /// </remarks>
    [HttpPost]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [HarvestMutation]
    public async Task<IActionResult> Create(
        [FromBody] CreateHarvestVoucherRequest request,
        CancellationToken ct)
    {
        var result = await _harvestService.CreateAsync(request, ct);

        return Ok(result);
    }

    /// <summary>[DECISION] FM duyệt yêu cầu thu hoạch.</summary>
    [HttpPost("{id:guid}/approve")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Approve(
        Guid id, [FromBody] ApproveHarvestRequest? request, CancellationToken ct)
        => Ok(await _harvestService.ApproveAsync(id, request ?? new ApproveHarvestRequest(), ct));

    /// <summary>[DECISION] FM từ chối yêu cầu thu hoạch.</summary>
    [HttpPost("{id:guid}/reject")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Reject(
        Guid id, [FromBody] RejectHarvestRequest request, CancellationToken ct)
        => Ok(await _harvestService.RejectAsync(id, request, ct));

    /// <summary>[EXECUTE] FS nhập cân nặng, số lượng và hoàn thành thao tác thực tế.</summary>
    [HttpPost("{id:guid}/execute")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [HarvestMutation]
    public async Task<IActionResult> Execute(
        Guid id, [FromBody] ExecuteHarvestRequest request, CancellationToken ct)
        => Ok(await _harvestService.ExecuteAsync(id, request, ct));

    /// <summary>[ADJUSTMENT] Yêu cầu thay đổi danh sách đã duyệt; FM phải duyệt lại trước khi thực hiện.</summary>
    [HttpPost("{id:guid}/adjustment-request")]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    [HarvestMutation]
    public async Task<IActionResult> RequestAdjustment(
        Guid id, [FromBody] RequestHarvestAdjustmentRequest request, CancellationToken ct)
        => Ok(await _harvestService.RequestAdjustmentAsync(id, request, ct));

    /// <summary>[DECISION] FM xác nhận kết quả cuối sau khi FS thực hiện.</summary>
    [HttpPost("{id:guid}/confirm")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Confirm(
        Guid id, [FromBody] ConfirmHarvestRequest? request, CancellationToken ct)
        => Ok(await _harvestService.ConfirmAsync(id, request ?? new ConfirmHarvestRequest(), ct));

    /// <summary>
    /// [DELETE] Xóa phiếu thu hoạch.
    /// </summary>
    /// <param name="id">ID phiếu thu hoạch.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <remarks>
    /// Chỉ cho phép xóa phiếu có trạng thái Planned hoặc Cancelled
    /// và chưa được sử dụng để tạo lô cấp đông.
    /// </remarks>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [HarvestMutation]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken ct)
    {
        var result = await _harvestService.DeleteAsync(id, ct);

        return Ok(result);
    }

    /// <summary>
    /// [READ] Thống kê thu hoạch theo ngày, tuần hoặc tháng.
    /// </summary>
    /// <param name="from">
    /// Thời điểm bắt đầu, bao gồm trong kết quả.
    /// </param>
    /// <param name="to">
    /// Thời điểm kết thúc, không bao gồm trong kết quả.
    /// </param>
    /// <param name="period">
    /// Kiểu nhóm dữ liệu: day, week hoặc month.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <param name="farmingAreaId">ID khu nuôi cần thống kê, nếu có.</param>
    /// <example>
    /// GET /api/harvest-vouchers/statistics
    /// ?from=2026-07-01T00:00:00Z
    /// &amp;to=2026-08-01T00:00:00Z
    /// &amp;period=day
    /// </example>
    [HttpGet("statistics")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetStatistics(
        [FromQuery] DateTime from,
        [FromQuery] DateTime to,
        [FromQuery] string period = "day",
        CancellationToken ct = default, [FromQuery] Guid? farmingAreaId = null)
    {
        var result = await _harvestService.GetStatisticsAsync(
            from,
            to,
            period,
            ct, farmingAreaId);

        return Ok(result);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Box ↔ Harvest link
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// [READ] Danh sách box tham chiếu trong phiếu thu hoạch.
    /// </summary>
    /// <param name="id">ID phiếu thu hoạch.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <remarks>
    /// Trả về danh sách box (BoxId, BoxCode) đã được ghi nhận trong các dòng
    /// thu hoạch, kèm số lượng cua và tổng khối lượng từng box.
    /// </remarks>
    [HttpGet("{id:guid}/boxes")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBoxesByVoucher(
        Guid id,
        CancellationToken ct)
    {
        var result = await _harvestService.GetBoxesByVoucherAsync(id, ct);

        return Ok(result);
    }

    /// <summary>
    /// [READ] Danh sách phiếu thu hoạch tham chiếu đến một box.
    /// </summary>
    /// <param name="boxId">ID box nuôi.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <remarks>
    /// Trả về tất cả phiếu thu hoạch đã ghi nhận cua từ box này,
    /// kèm số lượng cua và tổng khối lượng từng phiếu.
    /// </remarks>
    [HttpGet("~/api/boxes/{boxId:guid}/harvest-vouchers")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetVouchersByBox(
        Guid boxId,
        CancellationToken ct)
    {
        var result = await _harvestService.GetVouchersByBoxAsync(boxId, ct);

        return Ok(result);
    }

    [HttpGet("~/api/harvest-assignments/rearing-limit")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> ListDueCrabs([FromQuery] Guid farmingAreaId, CancellationToken ct)
        => Ok(await _assignmentService.ListDueCrabsAsync(farmingAreaId, ct));

    //Manager tạo task
    [HttpPost("~/api/harvest-assignments")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> CreateAssignment(
    [FromBody] CreateHarvestAssignmentRequest request,
    CancellationToken ct)
    => Ok(await _assignmentService.CreateAssignmentAsync(request, ct));


    // Người được giao gửi kết quả xử lý nhiệm vụ.
    [HttpPost("~/api/harvest-assignments/{id:guid}/results")]
    [Authorize(Roles = AppRoles.FarmStaff + "," + AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> SubmitAssignmentResults(
        Guid id,
        [FromBody] SubmitHarvestAssignmentResultsRequest request,
        CancellationToken ct)
        => Ok(await _assignmentService.SubmitAssignmentResultsAsync(id, request, ct));

    //Manager thấy task trong khu được phân công; Staff chỉ thấy task giao cho mình
    [HttpGet("~/api/harvest-assignments")]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    public async Task<IActionResult> GetAssignments(
    [FromQuery] Guid? farmingAreaId,
    CancellationToken ct,
    [FromQuery] int? page = null,
    [FromQuery] int? pageSize = null,
    [FromQuery] bool? finished = null,
    [FromQuery] string? search = null)
    => Ok(await _assignmentService.GetAssignmentsAsync(farmingAreaId, ct, page, pageSize, finished, search));

    //Manager xem task trong khu của mình; Staff chỉ xem task được giao cho mình (theo ID)
    [HttpGet("~/api/harvest-assignments/{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager + "," + AppRoles.FarmStaff)]
    public async Task<IActionResult> GetAssignmentById(
        Guid id,
        CancellationToken ct)
        => Ok(await _assignmentService.GetAssignmentByIdAsync(id, ct));

    // Người được giao bắt đầu nhiệm vụ.
    [HttpPost("~/api/harvest-assignments/{id:guid}/accept")]
    [Authorize(Roles = AppRoles.FarmStaff + "," + AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> AcceptAssignment(Guid id, CancellationToken ct)
    => Ok(await _assignmentService.AcceptAssignmentAsync(id, ct));

    // Người được giao hoàn tất nhiệm vụ và tạo phiếu từ các cua đã thu hoạch.
    [HttpPost("~/api/harvest-assignments/{id:guid}/complete")]
    [Authorize(Roles = AppRoles.FarmStaff + "," + AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> CompleteAssignment(
        Guid id,
        [FromBody] CompleteHarvestAssignmentRequest request,
        CancellationToken ct)
        => Ok(await _assignmentService.CompleteAssignmentAsync(id, request, ct));

    [HttpPost("~/api/harvest-assignments/{id:guid}/cancel")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> CancelAssignment(Guid id, [FromBody] ReviewHarvestAssignmentRequest request, CancellationToken ct)
        => Ok(await _assignmentService.CancelAssignmentAsync(id, request, ct));

    [HttpPost("~/api/harvest-assignments/{id:guid}/reassign")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> ReassignAssignment(Guid id, [FromBody] ReassignHarvestAssignmentRequest request, CancellationToken ct)
        => Ok(await _assignmentService.ReassignAssignmentAsync(id, request, ct));

    [HttpPost("~/api/harvest-assignments/{id:guid}/take-over")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> TakeOverAssignment(Guid id, [FromBody] TakeOverHarvestAssignmentRequest request, CancellationToken ct)
        => Ok(await _assignmentService.TakeOverAssignmentAsync(id, request, ct));

    [HttpPost("~/api/harvest-assignments/{id:guid}/lines/{lineId:guid}/skip")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> SkipAssignmentLine(Guid id, Guid lineId, [FromBody] SkipHarvestAssignmentLineRequest request, CancellationToken ct)
        => Ok(await _assignmentService.SkipAssignmentLineAsync(id, lineId, request, ct));

    /// <summary>
    /// Manager lấy nhân viên thuộc khu được chọn.
    /// </summary>
    [HttpGet("~/api/harvest-assignments/staff")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> GetStaffForArea(
        [FromQuery] Guid farmingAreaId,
        CancellationToken ct)
        => Ok(await _assignmentService.GetStaffForAreaAsync(farmingAreaId, ct));
    /// <summary>
    /// Manager lấy danh sách cua được AI gợi ý thu hoạch, chưa có trong bất kỳ Assignment nào đang mở, statusCrab = Alive.
    /// </summary>
    [HttpGet("~/api/harvest-assignments/ai-candidates")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> GetAiHarvestCandidates(
    [FromQuery] Guid farmingAreaId,
    [FromQuery] Guid? boxId = null,
    [FromQuery] int take = 100,
    CancellationToken ct = default)
    => Ok(await _assignmentService.GetAiCandidatesAsync(
        farmingAreaId, boxId, take, ct));

    private static IReadOnlyList<CrabImageFile> ToImageFiles(List<IFormFile>? files, IFormFile? file)
    {
        var list = new List<IFormFile>();
        if (files is { Count: > 0 })
            list.AddRange(files.Where(f => f is { Length: > 0 }));
        if (file is { Length: > 0 } && list.All(f => f != file))
            list.Add(file);
        return list
            .Select(f => new CrabImageFile(
                f.OpenReadStream(), f.FileName, f.ContentType ?? "application/octet-stream"))
            .ToList();
    }

    private Guid? TryGetUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
        return raw is not null && Guid.TryParse(raw, out var id) && id != Guid.Empty ? id : null;
    }
}
