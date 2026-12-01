using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/crab-lots")]
[Authorize(Roles = AppRoles.FarmPortal)]
[Tags("05. CRUD — Crab Lots")]
[Produces("application/json")]
public class CrabLotsController : ControllerBase
{
    private readonly IFarmLotService _service;
    public CrabLotsController(IFarmLotService service) => _service = service;

    /// <summary>[READ] List all crab lots</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
        => Ok(await _service.GetLotsAsync(ct));

    /// <summary>[READ] Next LOT-yyyyMMdd-001</summary>
    [HttpGet("next-code")]
    public async Task<IActionResult> NextCode([FromQuery] DateTime? importDate, CancellationToken ct)
        => Ok(await _service.GetNextLotCodeAsync(importDate, ct));

    /// <summary>[READ] Get crab lot by id</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        => Ok(await _service.GetLotByIdAsync(id, ct));

    /// <summary>[CREATE] Tạo lô cua — Farm Manager, trong khu được phân công.</summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Create([FromBody] CreateCrabLotRequest req, CancellationToken ct)
        => Ok(await _service.CreateLotAsync(req, ct));


    /// <summary>
    /// [WF-01] Performs a direct Farm Manager inspection
    /// of an inbound crab lot.
    /// </summary>
    /// <remarks>
    /// The authenticated Farm Manager must be active and authorized
    /// to manage every farming area associated with the crab lot.
    ///
    /// The crab lot must be pending, open, and unstocked.
    ///
    /// A successful inspection is accepted immediately.
    /// A Good result transitions the lot to Allocating.
    /// A Bad result transitions the lot to Cancelled.
    ///
    /// Accepted inspection evidence cannot be modified or resubmitted.
    /// </remarks>
    [HttpPost("{id:guid}/inspections/direct")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [Consumes("application/json")]
    [ProducesResponseType(
        typeof(ApiResponse<CrabLotInspectionDto>),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> CreateDirectInspection(
        [FromRoute] Guid id,
        [FromBody] CreateDirectCrabLotInspectionRequest request,
        [FromServices] ICrabLotInspectionService inspectionService,
        CancellationToken ct)
    {
        var response =
            await inspectionService.CreateDirectInspectionAsync(
                id,
                request,
                ct);

        return Ok(response);
    }


    /// <summary>[UPDATE] Sửa thông tin lô — Farm Manager, trong khu được phân công.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateCrabLotRequest req, CancellationToken ct)
        => Ok(await _service.UpdateLotAsync(id, req, ct));

    /// <summary>[CREATE] Upload ảnh lô nhập lên Google Drive — CrabLots/{mã lô}/. URL ghi vào ImageUrlsJson.</summary>
    [HttpPost("{id:guid}/images")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [RequestSizeLimit(30_000_000)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadImages(
        Guid id,
        [FromForm] List<IFormFile>? files,
        IFormFile? file,
        CancellationToken ct = default)
        => Ok(await _service.UploadImagesAsync(id, ToImageFiles(files, file), TryGetUserId(), ct));

    /// <summary>[READ] Stream 1 ảnh lô (Drive). Desktop dùng kèm Bearer.</summary>
    [HttpGet("{id:guid}/photos/{index:int}")]
    public async Task<IActionResult> GetPhoto(Guid id, int index, CancellationToken ct)
    {
        var photo = await _service.GetPhotoAsync(id, index, ct);
        if (photo is null) return NotFound();
        return File(photo.Data, photo.ContentType);
    }

    /// <summary>[ACTION] Kết thúc vòng đời lô. Còn cua chưa lột thì phải ghi phương án xử lý.</summary>
    [HttpPost("{id:guid}/close")]
    [Authorize(Roles = AppRoles.FarmManager)]
    [HarvestMutation]
    public async Task<IActionResult> Close(Guid id, [FromBody] CloseCrabLotRequest? req, CancellationToken ct)
        => Ok(await _service.CloseLotAsync(id, req ?? new CloseCrabLotRequest(), ct));

    /// <summary>[DELETE] Xóa hoặc hủy lô theo quy định — Farm Manager.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => Ok(await _service.DeleteLotAsync(id, ct));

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
        var raw = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
        return raw is not null && Guid.TryParse(raw, out var id) && id != Guid.Empty ? id : null;
    }
}
