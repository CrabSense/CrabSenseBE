using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

// 2026-12-03 18:45 (+07): quản trị hệ thống chụp và quản lý ảnh gán nhãn (cua lột / không lột) để huấn luyện AI.
[ApiController]
[Authorize(Roles = AppRoles.SystemAdministrator)]
[Route("api/training-images")]
public sealed class TrainingImagesController(TrainingImageService service, AppDbContext db, ICrabMoltingDetectionClient detector) : ControllerBase
{
    public sealed class TrainingImageForm
    {
        public string? Label { get; set; }
        public string? Note { get; set; }
        public IFormFile? File { get; set; }
    }

    public sealed record RelabelBody(string? Label);
    public sealed record ModelStatus(bool Connected, string? Service, string? Version);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TrainingImageService.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> Upload([FromForm] TrainingImageForm form, CancellationToken ct)
    {
        if (form.File is not { Length: > 0 })
            return BadRequest(ApiResponse.Fail("Thiếu tệp ảnh."));
        await using var stream = form.File.OpenReadStream();
        return Ok(ApiResponse<TrainingImageDto>.Ok(await service.UploadAsync(form.Label, form.Note, stream, ct)));
    }

    [HttpGet]
    public async Task<IActionResult> List(string? label, int skip = 0, int take = 60, CancellationToken ct = default)
        => Ok(ApiResponse<IReadOnlyList<TrainingImageDto>>.Ok(await service.ListAsync(label, skip, take, ct)));

    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
        => Ok(ApiResponse<TrainingSummaryDto>.Ok(await service.SummaryAsync(ct)));

    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Content(Guid id, CancellationToken ct)
        => File(await service.OpenAsync(id, ct), "image/jpeg");

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Relabel(Guid id, RelabelBody body, CancellationToken ct)
        => Ok(ApiResponse<TrainingImageDto>.Ok(await service.RelabelAsync(id, body.Label, ct)));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await service.DeleteAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    // 2026-12-04 13:40 (+07): "Test model" dùng dịch vụ nhận diện cua lột (CrabMoltingDetection), không còn dùng worker cũ.
    [HttpGet("model")]
    public async Task<IActionResult> Model(CancellationToken ct)
    {
        var status = await detector.CheckAsync(ct);
        return Ok(ApiResponse<ModelStatus>.Ok(new ModelStatus(status.Ready, status.Ready ? "CrabMoltingDetectionAI" : null, null)));
    }

    [HttpPost("{id:guid}/predict")]
    public async Task<IActionResult> Predict(Guid id, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<TrainingPredictionDto>.Ok(await service.PredictAsync(id, detector, ct)));
    }
}
