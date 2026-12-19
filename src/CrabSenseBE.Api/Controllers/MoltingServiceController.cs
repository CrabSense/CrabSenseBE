using System.Security.Claims;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

// 2026-12-04 13:50 (+07): trang "Thiết lập AI cua lột" của quản trị hệ thống kiểm tra BE đã nối được dịch vụ AI chưa.
// 2026-12-04 13:56 (+07): thêm PUT/DELETE settings để nhập/xóa địa chỉ và khóa ngay trên FE, không cần vào VPS.
[ApiController]
[Authorize(Roles = AppRoles.SystemAdministrator)]
[Route("api/ai/molting-service")]
public sealed class MoltingServiceController(
    ICrabMoltingDetectionClient client,
    IMoltingServiceSettingsStore settings,
    IHarvestAssignmentService harvestAssignments,
    AppDbContext db) : ControllerBase
{
    public sealed record MoltingServiceSettingsRequest(string? BaseUrl, string? ApiKey);

    private sealed record MoltingPreview(CrabMoltingDetectionResult Result, string? AnnotationBase64);

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<CrabMoltingServiceStatus>.Ok(await client.CheckAsync(ct)));
    }

    // Lưu địa chỉ + khóa đã mã hóa vào DB; sau đó trả trạng thái kiểm tra kết nối mới.
    [HttpPut("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] MoltingServiceSettingsRequest request, CancellationToken ct)
    {
        if (!MoltingServiceEndpoint.TryParseBaseUrl(request.BaseUrl, out var uri))
            throw new AppException("Địa chỉ dịch vụ AI phải là https://, hoặc http://127.0.0.1 khi chạy local (không có userinfo, query, fragment).", 400);
        if (!MoltingServiceEndpoint.IsValidApiKey(request.ApiKey) || request.ApiKey!.Length > MoltingServiceEndpoint.MaxApiKeyLength)
            throw new AppException("Khóa API phải có từ 32 đến 128 ký tự.", 400);

        var userId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) ? id : (Guid?)null;
        await settings.SaveAsync(uri.GetLeftPart(UriPartial.Authority), request.ApiKey!.Trim(), userId, ct);
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<CrabMoltingServiceStatus>.Ok(await client.CheckAsync(ct)));
    }

    // Xóa cấu hình đã lưu; BE quay lại dùng biến môi trường (nếu có).
    [HttpDelete("settings")]
    public async Task<IActionResult> ClearSettings(CancellationToken ct)
    {
        await settings.ClearAsync(ct);
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<CrabMoltingServiceStatus>.Ok(await client.CheckAsync(ct)));
    }

    // 2026-12-04 21:40 (+07): thử một ảnh trên trang Thiết lập; không ghi cảnh báo, không sửa cua.
    [HttpPost("detect")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> Detect(IFormFile? image, CancellationToken ct, [FromForm] bool includeAnnotation = false)
    {
        if (image is null || image.Length <= 0)
            throw new AppException("Chọn một ảnh JPEG, PNG hoặc WebP.", 400);
        if (image.Length > 10L * 1024 * 1024)
            throw new AppException("Ảnh tối đa 10 MB.", 400);
        var type = (image.ContentType ?? "").Trim();
        if (!type.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase)
            && !type.Equals("image/png", StringComparison.OrdinalIgnoreCase)
            && !type.Equals("image/webp", StringComparison.OrdinalIgnoreCase))
            throw new AppException("Chỉ nhận JPEG, PNG hoặc WebP.", 400);

        await using var stream = image.OpenReadStream();
        var result = await client.DetectAsync(stream, image.FileName, type, ct);
        Response.Headers.CacheControl = "no-store";
        if (!includeAnnotation)
            return Ok(ApiResponse<CrabMoltingDetectionResult>.Ok(result, "Dịch vụ AI đã trả kết quả."));

        string? annotationBase64 = null;
        try
        {
            var annotation = await client.GetAnnotationAsync(result.AnnotatedImageUrl, ct);
            annotationBase64 = Convert.ToBase64String(annotation);
        }
        catch (AppException)
        {
            // Preserve the detection result if the temporary image is unavailable.
        }

        return Ok(ApiResponse<MoltingPreview>.Ok(new(result, annotationBase64), "Dịch vụ AI đã trả kết quả."));
    }

    /// <summary>Danh sách khu để lọc lịch sử AI cua lột.</summary>
    [HttpGet("areas")]
    public async Task<IActionResult> Areas(CancellationToken ct)
    {
        var rows = await db.FarmingAreas.AsNoTracking()
            .OrderBy(area => area.Code)
            .Select(area => new { farmingAreaId = area.Id, code = area.Code, name = area.Name })
            .ToListAsync(ct);
        return Ok(ApiResponse<object>.Ok(rows));
    }

    /// <summary>Lịch sử AI cua lột theo khu, ngày và kết quả xác nhận — System Administrator.</summary>
    [HttpGet("history")]
    public async Task<IActionResult> History(
        [FromQuery] Guid farmingAreaId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? outcome,
        [FromQuery] string? search,
        CancellationToken ct = default)
        => Ok(await harvestAssignments.GetMoltingHistoryAsync(
            farmingAreaId, from, to, outcome, search, ct));
}
