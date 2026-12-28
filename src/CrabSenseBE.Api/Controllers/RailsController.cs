using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Media;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/rails")]
[Authorize]
[Tags("10. Rail camera")]
public sealed class RailsController : ControllerBase
{
    private readonly RailDesk _desk;
    private readonly IConfiguration _configuration;

    private const long MaxImageRequestBytes = 21L * 1024 * 1024;

    public RailsController(RailDesk desk, IConfiguration configuration)
    {
        _desk = desk;
        _configuration = configuration;
    }

    private async Task<IActionResult?> CheckRailCredentialAsync(string deviceCode, CancellationToken ct)
    {
        var kioskSecret = Request.Headers["X-Kiosk-Key"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(kioskSecret))
            return EdgeKeyGuard.Check(Request, _configuration);

        var kiosks = HttpContext.RequestServices.GetRequiredService<IKioskProvisioningService>();
        var session = await kiosks.GetSessionAsync(kioskSecret, ct);
        await _desk.EnsureKioskDeviceAsync(deviceCode, session.Data?.KioskId ?? Guid.Empty, ct);
        return null;
    }

    // 2026-11-30 23:39 (+07): quản trị hệ thống chỉ thêm, nối, cho dùng hoặc khóa, gỡ. Quản trị viên trại thiết lập và
    // điều khiển. Quản lý trại dùng. RailDesk còn lọc theo khu được giao.
    private const string FarmReaders = AppRoles.FarmManage + "," + AppRoles.FarmManager;

    [HttpGet]
    [Authorize(Roles = FarmReaders)]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailStatus>>.Ok(await _desk.ListAsync(ct)));

    [HttpGet("platform")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> PlatformList(CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailPlatformView>>.Ok(await _desk.PlatformListAsync(ct)));

    [HttpPut("{id:guid}/enabled")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> SetRailEnabled(Guid id, [FromBody] EnabledBody body, CancellationToken ct)
    {
        await _desk.SetRailEnabledAsync(id, body.Enabled, ct);
        return Ok(ApiResponse.Ok());
    }

    // 2026-12-01 10:39 (+07): chọn khu mà khung chạy.
    [HttpPut("{id:guid}/area")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Area(Guid id, [FromBody] RailAreaBody body, CancellationToken ct)
    {
        await _desk.SetAreaAsync(id, body.FarmingAreaId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/row")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public async Task<IActionResult> Row(Guid id, [FromBody] RailRowBody body, CancellationToken ct)
    {
        await _desk.SetRowAsync(id, body.FarmingRowId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("simulations")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> CreateSimulation([FromBody] SimulationRailBody body, CancellationToken ct)
        => Ok(ApiResponse<Guid>.Ok(await _desk.CreateSimulationAsync(body.FarmingRowId, body.Code, body.Offset, ct)));

    [HttpGet("connections")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Connections(CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailConnection>>.Ok(await _desk.ConnectionsAsync(ct)));

    [HttpGet("{id:guid}/kiosks")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> KioskOptions(Guid id, CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailKioskOption>>.Ok(await _desk.KioskOptionsAsync(id, ct)));

    [HttpPut("{id:guid}/kiosk")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> ConnectKiosk(Guid id, RailKioskLink body, CancellationToken ct)
    {
        await _desk.ConnectKioskAsync(id, body, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpGet("{id:guid}/available-controllers")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> AvailableControllers(Guid id, CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailControllerChoice>>.Ok(await _desk.AvailableControllersAsync(id, ct)));

    [HttpPost("{id:guid}/pair-controller")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> PairController(Guid id, [FromBody] PairRailControllerBody body, CancellationToken ct)
    {
        await _desk.PairControllerAsync(id, body.ControllerDeviceId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/simulation-offset")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> UpdateSimulation(Guid id, [FromBody] RailOffset offset, CancellationToken ct)
    {
        await _desk.SetSimulationOffsetAsync(id, offset, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpDelete("{id:guid}/simulation")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> DeleteSimulation(Guid id, CancellationToken ct)
    {
        await _desk.DeleteSimulationAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpGet("layouts")]
    [Authorize(Roles = FarmReaders)]
    public async Task<IActionResult> Layouts([FromQuery] Guid? farmingAreaId, [FromQuery] Guid[]? farmingAreaIds,
        [FromQuery] int page = 1, [FromQuery] int? pageSize = null, CancellationToken ct = default)
    {
        if (pageSize is > 0)
            return Ok(ApiResponse<PagedResult<RailLayoutView>>.Ok(
                await _desk.LayoutPageAsync(farmingAreaId, farmingAreaIds, page, pageSize.Value, ct)));
        return Ok(ApiResponse<IReadOnlyList<RailLayoutView>>.Ok(
            await _desk.LayoutsAsync(farmingAreaId, ct, farmingAreaIds)));
    }

    // 2026-11-30 00:20 (+07): danh sách dãy của khu cho biểu mẫu khung ray.
    [HttpGet("rows")]
    [Authorize(Roles = AppRoles.FarmManageWithPlatform)]
    public async Task<IActionResult> Rows([FromQuery] Guid farmingAreaId, CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailRowView>>.Ok(await _desk.RowsAsync(farmingAreaId, ct)));

    [HttpGet("{id:guid}/slots")]
    [Authorize(Roles = FarmReaders)]
    public async Task<IActionResult> Slots(Guid id, CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailSlotView>>.Ok(await _desk.SlotsAsync(id, ct)));

    [HttpGet("{id:guid}")]
    [Authorize(Roles = FarmReaders)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken ct)
        => Ok(ApiResponse<RailStatus>.Ok(await _desk.StatusAsync(id, ct)));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<bool>>
        LimitWaiters = new(StringComparer.OrdinalIgnoreCase);

    [HttpGet("{id:guid}/limits/live")]
    [Authorize(Roles = FarmReaders)]
    public async Task<IActionResult> LiveLimits(Guid id, [FromQuery] int? open,
        [FromQuery] bool? enabled, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var status = await _desk.StatusAsync(id, ct);
        if (status.ControllerCode is not { Length: > 0 } code || !status.Online)
            return Ok(ApiResponse<RailStatus>.Ok(status));
        var waiter = LimitWaiters.GetOrAdd(code, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
        status = await ReadFresh();
        if (status.Online && status.ControllerCode == code
            && status.LimitOpen == open && status.LimitsEnabled == enabled)
        {
            try { await waiter.Task.WaitAsync(TimeSpan.FromSeconds(8), ct); }
            catch (TimeoutException) { }
            status = await ReadFresh();
        }
        return Ok(ApiResponse<RailStatus>.Ok(status));

        async Task<RailStatus> ReadFresh()
        {
            await using var scope = HttpContext.RequestServices.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<RailDesk>().StatusAsync(id, ct);
        }
    }

    [HttpPost]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Register([FromBody] RegisterRailBody body, CancellationToken ct)
    {
        var id = await _desk.RegisterAsync(
            body.FarmingAreaId, body.ControllerDeviceId, body.Code, body.KioskId, body.CameraDeviceId, ct,
            body.ControllerCode, body.MaxX, body.MaxZ);
        return Ok(ApiResponse<Guid>.Ok(id));
    }

    // 2026-11-29 20:15 (+07): sửa liên kết, xóa khung chưa dùng, gỡ hộp khỏi ô, xác nhận đã về gốc.
    [HttpPut("{id:guid}")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Update(Guid id, [FromBody] RailEditBody body, CancellationToken ct)
    {
        await _desk.UpdateRailAsync(
            id, body.ControllerDeviceId, body.Code, body.KioskId, body.CameraDeviceId, ct, body.ControllerCode,
            body.MaxX, body.MaxZ);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/platform-area")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> MovePlatformArea(Guid id, [FromBody] MovePlatformRailBody body, CancellationToken ct)
    {
        var movedId = await _desk.UpdateRailAsync(
            id, body.ControllerDeviceId, body.Code, body.KioskId, null, ct, body.ControllerCode,
            body.MaxX, body.MaxZ, body.FarmingAreaId);
        return Ok(ApiResponse<Guid>.Ok(movedId));
    }

    [HttpPost("{id:guid}/detach-controller")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> DetachController(Guid id, [FromBody] DetachRailControllerBody body, CancellationToken ct)
    {
        await _desk.DetachControllerAsync(id, body.ExpectedControllerId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _desk.DeleteRailAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpDelete("{id:guid}/slots/{boxId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> RemoveSlot(Guid id, Guid boxId, CancellationToken ct)
    {
        await _desk.RemoveSlotAsync(id, boxId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpGet("{id:guid}/status")]
    [Authorize(Roles = FarmReaders)]
    public async Task<IActionResult> Status(Guid id, [FromServices] RailCornerStore corners, CancellationToken ct)
    {
        var status = await _desk.StatusAsync(id, ct);
        // 2026-12-01 22:00 (+07): kèm bốn góc controller đang giữ.
        return Ok(ApiResponse<RailStatus>.Ok(status with { Corners = status.Online ? corners.Current(id) : null }));
    }

    // 2026-12-01 22:00 (+07): ghi bốn góc xuống controller (kiosk lấy ở lần hỏi việc kế tiếp).
    [HttpPut("{id:guid}/corners")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Corners(
        Guid id, [FromBody] CornersBody body, [FromServices] RailCornerStore corners, CancellationToken ct)
    {
        await _desk.RequireCornerWriteAsync(id, ct);
        if (!RailCornerStore.IsValid(body.Corners))
            return BadRequest(ApiResponse.Fail("Tọa độ 4 góc không đúng dạng."));
        if (!corners.Write(id, body.Corners))
            return Conflict(ApiResponse.Fail("Controller chưa báo 4 góc. Nạp lại controller và chạy lại Kiosk."));
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/calibration")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Calibration(Guid id, [FromBody] CalibrationBody body, CancellationToken ct)
    {
        await _desk.SetLimitsAsync(id, body.MaxX, body.MaxZ, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/calibration/grid")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> CalibrateGrid(Guid id, [FromBody] RailGridCalibration body, CancellationToken ct)
    {
        await _desk.CalibrateGridAsync(id, body, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/stops/{boxId:guid}/move")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> MoveToBox(Guid id, Guid boxId, CancellationToken ct)
    {
        await _desk.MoveToBoxAsync(id, boxId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/slots")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Slot(Guid id, [FromBody] SlotBody body, CancellationToken ct)
    {
        await _desk.AssignSlotAsync(id, body.BoxId, body.Tier, body.Column, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/stops/{boxId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Stop(Guid id, Guid boxId, [FromBody] StopBody body, CancellationToken ct)
    {
        await _desk.ConfirmStopAsync(id, boxId, body.X, body.Z, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpDelete("{id:guid}/stops/{boxId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> ClearStop(Guid id, Guid boxId, CancellationToken ct)
    {
        await _desk.ClearStopAsync(id, boxId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/preview-scan")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> StartPreview(Guid id, [FromBody] RailPreviewTarget target,
        [FromServices] RailPreviewStore preview, CancellationToken ct)
        => Ok(ApiResponse<RailPreviewStep>.Ok(await _desk.StartPreviewAsync(id, target, preview, ct)));

    [HttpGet("{id:guid}/preview-scan/{runId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ReadPreview(Guid id, Guid runId,
        [FromServices] RailPreviewStore preview, CancellationToken ct)
        => Ok(ApiResponse<RailPreviewStep>.Ok(await _desk.ReadPreviewAsync(id, runId, preview, ct)));

    [HttpGet("{id:guid}/preview-scan/ai")]
    [Authorize(Roles = AppRoles.FarmManage)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> PreviewAi(Guid id, [FromServices] ICrabMoltingDetectionClient detector, CancellationToken ct)
    {
        await _desk.EnsureSetupAsync(id, ct);
        var status = await detector.CheckAsync(ct);
        return Ok(ApiResponse<object>.Ok(new
        {
            ready = status.Ready && status.PreviewComparison,
            message = !status.Configured ? "Chưa cấu hình dịch vụ AI cua lột."
                : !status.Ready ? "Dịch vụ AI cua lột chưa sẵn sàng."
                : !status.PreviewComparison ? "Dịch vụ AI chưa hỗ trợ so sánh ảnh tạm." : null
        }));
    }

    [HttpPost("{id:guid}/preview-scan/compare")]
    [Authorize(Roles = AppRoles.FarmManage)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ComparePreviews(Guid id, [FromBody] RailPreviewPair pair,
        [FromServices] RailPreviewStore preview, [FromServices] ICrabMoltingDetectionClient detector, CancellationToken ct)
    {
        var result = await _desk.ComparePreviewsAsync(id, pair, preview, detector, ct);
        return Ok(ApiResponse<object>.Ok(new { pair.BoxId, pair.PreviousRunId, pair.CurrentRunId, result }));
    }

    [HttpDelete("{id:guid}/preview-scan/{runId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> EndPreview(Guid id, Guid runId,
        [FromServices] RailPreviewStore preview, CancellationToken ct)
    {
        await _desk.EndPreviewAsync(id, runId, preview, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/home")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Home(Guid id, CancellationToken ct)
    {
        await _desk.HomeAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    // 2026-11-30 17:07 (+07): đặt gốc tại vị trí hiện tại.
    [HttpPost("{id:guid}/set-zero")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> SetZero(Guid id, CancellationToken ct)
    {
        await _desk.SetZeroAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    // 2026-11-30 22:47 (+07): chế độ chỉnh tay: enabled = true nhả động cơ, false khóa lại.
    [HttpPost("{id:guid}/manual-mode")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> ManualMode(Guid id, [FromBody] ManualModeBody body, CancellationToken ct)
    {
        await _desk.SetManualModeAsync(id, body.Enabled, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/limit-switches")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> LimitSwitches(Guid id, [FromBody] LimitSwitchesBody body, CancellationToken ct)
    {
        if (body.Action is not ("on" or "off" or "reset"))
            return BadRequest(ApiResponse.Fail("Chỉ chấp nhận on, off hoặc reset."));
        await _desk.SetLimitSwitchesAsync(id, body.Action, ct);
        return Accepted(ApiResponse.Ok());
    }

    public sealed record LimitSwitchesBody(string Action);

    [HttpPost("{id:guid}/capture-requests")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Capture(Guid id, [FromBody] CaptureBody body, CancellationToken ct)
    {
        var requestId = await _desk.RequestCaptureAsync(id, body.BoxId, ct);
        return Accepted(ApiResponse<Guid>.Ok(requestId));
    }

    [HttpPut("{id:guid}/layout")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Layout(Guid id, [FromBody] LayoutBody body, CancellationToken ct)
    {
        await _desk.SetLayoutAsync(id, body.Tiers, body.Columns, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/capture-settings")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> CaptureSettings(Guid id, [FromBody] CaptureSettingsBody body, CancellationToken ct)
    {
        await _desk.SetCaptureAsync(id, body.SpeedPercent, body.SettleMs, body.UseIrLamp, body.Retries, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/slots/{boxId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Move(Guid id, Guid boxId, [FromBody] MoveBody body, CancellationToken ct)
    {
        await _desk.MoveSlotAsync(id, boxId, body.Tier, body.Column, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/slots/{boxId:guid}/enabled")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Enabled(Guid id, Guid boxId, [FromBody] EnabledBody body, CancellationToken ct)
    {
        await _desk.SetEnabledAsync(id, boxId, body.Enabled, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/stops/interpolate")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Interpolate(Guid id, CancellationToken ct)
    {
        await _desk.InterpolateAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/resume")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Resume(Guid id, CancellationToken ct)
    {
        await _desk.ResumeAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    // 2026-12-01 19:10 (+07): chạy lịch ngay và dừng lịch đang chạy.
    [HttpPost("{id:guid}/schedule/run-now")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> RunScheduleNow(Guid id, CancellationToken ct)
    {
        await _desk.RunScheduleNowAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/schedule/stop")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> StopSchedule(Guid id, CancellationToken ct)
    {
        await _desk.StopScheduleAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/jog")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Jog(Guid id, [FromBody] JogBody body, CancellationToken ct)
    {
        var runId = await _desk.JogAsync(id, body.Axis, body.DistanceMm, ct);
        return Ok(ApiResponse.Ok(new { runId }));
    }

    // 2026-12-01 10:33 (+07): đưa camera tới điểm X, Z.
    [HttpPost("{id:guid}/move")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> MoveTo(Guid id, [FromBody] MoveToBody body, CancellationToken ct)
    {
        await _desk.MoveToAsync(id, body.XMm, body.ZMm, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        await _desk.CancelAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/next")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Next(Guid id, CancellationToken ct)
        => Ok(ApiResponse<RailStatus>.Ok(await _desk.StartNextAsync(id, ct)));

    [HttpPost("{id:guid}/stopped")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Stopped(Guid id, CancellationToken ct)
    {
        await _desk.MarkStoppedAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/image")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Image(
        Guid id, [FromBody] CaptureBody body, [FromServices] RailAiQueue ai, CancellationToken ct)
    {
        await _desk.AcceptImageAsync(id, body.BoxId, body.MediaAssetId, ct);
        if (body.MediaAssetId is Guid media)
            await ai.TryQueueAsync(media, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/fail")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Fail(Guid id, CancellationToken ct)
    {
        await _desk.FailCaptureAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/fault")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Fault(Guid id, CancellationToken ct)
    {
        await _desk.MotionFaultAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/lost")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Lost(Guid id, CancellationToken ct)
    {
        await _desk.LostServerAsync(id, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("{id:guid}/schedules")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> AddSchedule(Guid id, [FromBody] ScheduleBody body, CancellationToken ct)
    {
        var scheduleId = await _desk.AddScheduleAsync(id, body.MinuteOfDay, body.Days, ct);
        return Ok(ApiResponse<Guid>.Ok(scheduleId));
    }

    [HttpGet("{id:guid}/schedules")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Schedules(Guid id, CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailScheduleView>>.Ok(await _desk.SchedulesAsync(id, ct)));

    [HttpPut("{id:guid}/schedules/{scheduleId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> UpdateSchedule(Guid id, Guid scheduleId, [FromBody] ScheduleEditBody body, CancellationToken ct)
    {
        await _desk.UpdateScheduleAsync(id, scheduleId, body.MinuteOfDay, body.Days, body.Enabled, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpDelete("{id:guid}/schedules/{scheduleId:guid}")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> DeleteSchedule(Guid id, Guid scheduleId, CancellationToken ct)
    {
        await _desk.DeleteScheduleAsync(id, scheduleId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpGet("{id:guid}/runs")]
    [Authorize(Roles = FarmReaders)]
    public async Task<IActionResult> Runs(
        Guid id,
        [FromQuery] Guid? boxId,
        [FromQuery] string? phase,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int? take,
        CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailRunView>>.Ok(
            await _desk.RunsAsync(id, ct, new RailRunFilter(boxId, phase, from, to, take))));

    [HttpGet("jobs")]
    [AllowAnonymous]
    public async Task<IActionResult> Job(
        [FromQuery] string deviceCode, [FromServices] RailPreviewStore preview,
        [FromQuery] string? corners, [FromServices] RailCornerStore cornerStore, CancellationToken ct)
    {
        var denied = await CheckRailCredentialAsync(deviceCode, ct);
        if (denied is not null)
            return denied;
        var job = await _desk.JobForDeviceAsync(deviceCode, ct);
        // 2026-12-01 22:00 (+07): nhận bốn góc controller đang giữ và trả góc mới ghi trên web.
        if (corners is not null
            && cornerStore.Exchange(await _desk.RailOfDeviceAsync(deviceCode, ct), corners) is { } write)
            Response.Headers[RailCornerStore.Header] = write;
        // 2026-11-30 23:00 (+07): có người đang xem camera của khung này thì nhắc kiosk gửi hình.
        if (preview.AnyWanted && preview.OnJobPoll(await _desk.RailOfDeviceAsync(deviceCode, ct), job == null))
            Response.Headers[RailPreviewStore.WantedHeader] = "1";
        return Ok(ApiResponse<RailJob?>.Ok(job));
    }

    // 2026-11-30 23:00 (+07): xem camera đang thấy gì khi chỉnh điểm dừng. Mỗi lần hỏi cũng là lời nhắc kiosk
    // gửi hình mới. Chưa có hình thì data để trống.
    [HttpGet("{id:guid}/preview")]
    [Authorize(Roles = AppRoles.FarmManage)]
    public async Task<IActionResult> Preview(
        Guid id, [FromServices] RailPreviewStore preview, CancellationToken ct)
    {
        await _desk.EnsureSetupAsync(id, ct);
        preview.Ask(id);
        var frame = preview.Latest(id);
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<RailPreviewView?>.Ok(frame is null
            ? null
            : new RailPreviewView(frame.TakenAt, Convert.ToBase64String(frame.Jpeg))));
    }

    // 2026-12-03 19:00 (+07): cùng hình camera cho quản trị hệ thống, dùng ở trang chụp ảnh huấn luyện.
    [HttpGet("{id:guid}/platform-preview")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> PlatformPreview(
        Guid id, [FromServices] RailPreviewStore preview, CancellationToken ct)
    {
        await _desk.EnsurePlatformAsync(id, ct);
        preview.Ask(id);
        var frame = preview.Latest(id);
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<RailPreviewView?>.Ok(frame is null
            ? null
            : new RailPreviewView(frame.TakenAt, Convert.ToBase64String(frame.Jpeg))));
    }

    [HttpPost("jobs/preview")]
    [AllowAnonymous]
    [RequestSizeLimit(RailPreviewStore.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> PreviewFrame(
        [FromForm] RailPreviewForm form, [FromServices] RailPreviewStore preview, CancellationToken ct)
    {
        var denied = await CheckRailCredentialAsync(form.DeviceCode, ct);
        if (denied is not null)
            return denied;
        if (form.File is not { Length: > 0 and <= RailPreviewStore.MaxBytes })
            return BadRequest(ApiResponse.Fail("Thiếu tệp ảnh hoặc ảnh quá lớn."));
        var rail = await _desk.RailOfDeviceAsync(form.DeviceCode, ct);
        await using var buffer = new MemoryStream();
        await form.File.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        if (!RailPreviewStore.IsJpeg(bytes))
            return BadRequest(ApiResponse.Fail("Hình xem trực tiếp phải là ảnh JPEG."));
        preview.Put(rail, bytes);
        return Ok(ApiResponse.Ok());
    }

    [HttpPost("jobs/report")]
    [AllowAnonymous]
    public async Task<IActionResult> Report(
        [FromBody] RailReportBody body, [FromServices] RailAiQueue ai, CancellationToken ct)
    {
        var denied = await CheckRailCredentialAsync(body.DeviceCode, ct);
        if (denied is not null)
            return denied;
        await _desk.ReportMachineAsync(new RailReport(
            body.DeviceCode, body.Event, body.BoxId, body.MediaAssetId,
            body.RunId, body.X, body.Z, body.Reason, body.LimitsEnabled, body.LimitOpen,
            body.MeasuredMaxX, body.MeasuredMaxZ), ct);
        if (string.Equals(body.Event, "limits", StringComparison.OrdinalIgnoreCase)
            && LimitWaiters.TryRemove(body.DeviceCode.Trim(), out var waiter))
            waiter.TrySetResult(true);
        if (body.MediaAssetId is Guid media && string.Equals(body.Event, "image", StringComparison.OrdinalIgnoreCase))
            await ai.TryQueueAsync(media, ct);
        return Ok(ApiResponse.Ok());
    }

    // 2026-11-29 20:15 (+07): CrabSenseKiosk gửi ảnh chụp lên bằng khóa trại. Ảnh chỉ được lưu khi
    // thuộc lượt đang dừng đúng hộp, hoặc lượt đã đóng đang thiếu ảnh. Gửi lại không tạo ảnh trùng.
    [HttpPost("jobs/image")]
    [AllowAnonymous]
    [RequestSizeLimit(MaxImageRequestBytes)]
    public async Task<IActionResult> Upload(
        [FromForm] RailImageForm form,
        [FromServices] IUnitOfWork uow,
        [FromServices] IMediaStorageService storage,
        [FromServices] RailAiQueue ai,
        CancellationToken ct)
    {
        var denied = await CheckRailCredentialAsync(form.DeviceCode, ct);
        if (denied is not null)
            return denied;
        if (form.File is not { Length: > 0 })
            return BadRequest(ApiResponse.Fail("Thiếu tệp ảnh."));
        if (form.CapturedAtUtc is null)
            return BadRequest(ApiResponse.Fail("Thiếu thời điểm chụp ảnh từ Kiosk."));
        var ticket = await _desk.PrepareImageAsync(form.DeviceCode, form.BoxId, form.RunId, ct, form.CapturedAtUtc?.UtcDateTime);
        if (ticket.ExistingMediaId is Guid existing)
            return Ok(ApiResponse<Guid>.Ok(existing));

        // 2026-11-29 23:04 (+07): ảnh đã lưu từ lần gửi trước thì chỉ gắn vào lượt.
        if (ticket.StoredMediaId is Guid stored)
        {
            await _desk.ReportMachineAsync(new RailReport(
                form.DeviceCode, "image", form.BoxId, stored, ticket.RunId, form.X, form.Z), ct);
            return Ok(ApiResponse<Guid>.Ok(stored));
        }

        // Gọi bằng khóa trại nên không có người dùng đăng nhập. Quyền đã kiểm ở trên.
        var media = new MediaService(uow, new RailPictureStore(storage), trustedEdge: true); // 2026-12-02 14:45 (+07): bỏ kiểm theo khu vì gọi bằng khóa trại
        await using var buffer = new MemoryStream();
        await form.File.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        var contentType = form.File.ContentType;
        var extension = contentType switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".jpg"
        };
        var saved = await media.UploadAsync(
            buffer,
            $"rail-{ticket.RunId:N}{extension}",
            contentType,
            new MediaUploadMeta(
                "image", form.BoxId, ticket.CrabId, ticket.DeviceId, null, null,
                RailDesk.RunMark(ticket.RunId), true)
            {
                // 2026-12-02 14:20 (+07): ảnh khung ray đi cùng đường với ảnh thu hoạch (thư mục công khai,
                // file nhỏ qua Apps Script), vì thư mục riêng tư cần Shared Drive còn VPS chưa có.
                CapturedAtUtc = form.CapturedAtUtc?.UtcDateTime,
                ServerFolder = ticket.DriveFolder,
                AllowPublicServerFolder = true
            },
            null,
            ct);
        var mediaId = saved.Data!.Id;
        try
        {
            // 2026-11-29 23:04 (+07): ảnh đã lưu thì gắn cho xong, kể cả khi kiosk ngắt kết nối.
            await _desk.ReportMachineAsync(new RailReport(
                form.DeviceCode, "image", form.BoxId, mediaId, ticket.RunId, form.X, form.Z),
                CancellationToken.None);
        }
        catch (AppException)
        {
            // Lượt đổi trạng thái giữa chừng: bỏ ảnh vừa lưu để không còn ảnh mồ côi.
            await media.DeleteAsync(mediaId, CancellationToken.None);
            throw;
        }
        return Ok(ApiResponse<Guid>.Ok(mediaId));
    }

    // 2026-11-29 23:04 (+07): đối soát ảnh khung ray có trong kho nhưng chưa có bản ghi.
    // GET chỉ liệt kê. POST gắn lại ảnh cho lượt đang thiếu ảnh. Không xóa tệp nào.
    [HttpGet("images/reconcile")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> CheckStoredImages(
        [FromServices] RailImageReconciler reconciler, CancellationToken ct)
        => Ok(ApiResponse<RailReconcileReport>.Ok(WithoutFarmData(await reconciler.RunAsync(false, ct))));

    [HttpPost("images/reconcile")]
    [Authorize(Roles = AppRoles.Platform)]
    public async Task<IActionResult> RecoverStoredImages(
        [FromServices] RailImageReconciler reconciler, [FromServices] RailAiQueue ai, CancellationToken ct)
    {
        var report = await reconciler.RunAsync(true, ct);
        foreach (var item in report.Items)
        {
            if (item.MediaAssetId is Guid media)
                await ai.TryQueueAsync(media, ct);
        }
        return Ok(ApiResponse<RailReconcileReport>.Ok(WithoutFarmData(report)));
    }

    // 2026-11-30 23:39 (+07): đối soát là việc kỹ thuật, không trả mã hộp và mã ảnh của trại.
    private static RailReconcileReport WithoutFarmData(RailReconcileReport report)
        => report with { Items = report.Items.Select(x => x with { BoxId = null, MediaAssetId = null }).ToList() };

    // 2026-11-30 01:00 (+07): danh sách yêu cầu chụp chưa kết thúc.
    [HttpGet("{id:guid}/capture-requests")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> OpenCaptures(Guid id, CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<RailCaptureView>>.Ok(await _desk.OpenCapturesAsync(id, ct)));

    [HttpGet("{id:guid}/capture-requests/{requestId:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> CaptureStatus(Guid id, Guid requestId, CancellationToken ct)
    {
        var view = await _desk.GetCaptureAsync(requestId, ct);
        if (view.RailId != id)
            return NotFound(ApiResponse.Fail("RailCaptureRequest"));
        return Ok(ApiResponse<RailCaptureView>.Ok(view));
    }

    [HttpDelete("{id:guid}/capture-requests/{requestId:guid}")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> CancelCapture(Guid id, Guid requestId, CancellationToken ct)
    {
        await _desk.CancelCaptureAsync(id, requestId, ct);
        return Ok(ApiResponse.Ok());
    }

    [HttpPut("{id:guid}/boxes/{boxId:guid}/pause")]
    [Authorize(Roles = AppRoles.FarmManager)]
    public async Task<IActionResult> Pause(Guid id, Guid boxId, [FromBody] PauseBody body, CancellationToken ct)
    {
        await _desk.PauseBoxAsync(id, boxId, body.Paused, body.Reason, ct);
        return Ok(ApiResponse.Ok());
    }
}

// 2026-11-29 23:04 (+07): kho lưu trục trặc (Google Drive lỗi, thiếu cấu hình) không phải do ảnh
// sai. Trả 503 để kiosk giữ ảnh và gửi lại, thay vì coi là ảnh bị từ chối.
internal sealed class RailPictureStore(IMediaStorageService inner) : IMediaStorageService
{
    public string ProviderName => inner.ProviderName;

    public async Task<MediaUploadResult> UploadAsync(
        Stream data, string fileName, string contentType, string category,
        CancellationToken ct = default, bool publicRead = false)
    {
        try
        {
            return await inner.UploadAsync(data, fileName, contentType, category, ct, publicRead);
        }
        catch (AppException ex)
        {
            throw new AppException("Kho lưu ảnh chưa ghi được: " + ex.Message, 503);
        }
    }

    public Task<Stream> DownloadAsync(string storageKey, CancellationToken ct = default)
        => inner.DownloadAsync(storageKey, ct);

    public Task EnsurePrivateAccessAsync(string storageKey, CancellationToken ct = default)
        => inner.EnsurePrivateAccessAsync(storageKey, ct);

    public Task<string> EnsureShareLinkAsync(string storageKey, CancellationToken ct = default)
        => inner.EnsureShareLinkAsync(storageKey, ct);

    public Task DeleteAsync(string storageKey, CancellationToken ct = default)
        => inner.DeleteAsync(storageKey, ct);
}

// 2026-12-01 10:25 (+07): gửi ControllerCode (mã bộ mạch) là đủ; ControllerDeviceId giữ cho bên gọi cũ.
public sealed record SimulationRailBody(Guid FarmingRowId, string? Code, RailOffset? Offset);
public sealed record PairRailControllerBody(Guid ControllerDeviceId);
public sealed record RegisterRailBody(
    Guid FarmingAreaId, Guid? ControllerDeviceId, string Code, Guid? KioskId = null,
    Guid? CameraDeviceId = null, string? ControllerCode = null, decimal? MaxX = null, decimal? MaxZ = null);
public sealed record RailEditBody(
    Guid? ControllerDeviceId, string Code, Guid? KioskId, Guid? CameraDeviceId, string? ControllerCode = null,
    decimal? MaxX = null, decimal? MaxZ = null);
public sealed record MovePlatformRailBody(Guid FarmingAreaId, Guid? ControllerDeviceId, string Code,
    Guid? KioskId, string? ControllerCode = null, decimal? MaxX = null, decimal? MaxZ = null);
public sealed record DetachRailControllerBody(Guid ExpectedControllerId);
public sealed record RailRowBody(Guid? FarmingRowId);
public sealed record CalibrationBody(decimal MaxX, decimal MaxZ);
public sealed record SlotBody(Guid BoxId, int Tier, int Column);
public sealed record StopBody(decimal X, decimal Z);
public sealed record CornersBody(string Corners);
public sealed record CaptureBody(Guid BoxId, Guid? MediaAssetId);
public sealed record PauseBody(bool Paused, string? Reason);
public sealed record LayoutBody(int Tiers, int Columns);
public sealed record CaptureSettingsBody(int SpeedPercent, int SettleMs, bool UseIrLamp, int Retries);
public sealed record ManualModeBody(bool Enabled);
public sealed record RailPreviewView(DateTime TakenAt, string JpegBase64);
public sealed class RailPreviewForm
{
    public string DeviceCode { get; set; } = string.Empty;
    public IFormFile? File { get; set; }
}
public sealed record MoveBody(int Tier, int Column);
public sealed record EnabledBody(bool Enabled);
public sealed record ScheduleBody(int MinuteOfDay, string Days);
public sealed record ScheduleEditBody(int MinuteOfDay, string Days, bool Enabled);
public sealed record JogBody(string Axis, decimal DistanceMm);
public sealed record MoveToBody(decimal XMm, decimal ZMm);
public sealed record RailAreaBody(Guid FarmingAreaId);
public sealed record RailReportBody(
    string DeviceCode, string Event, Guid? BoxId, Guid? MediaAssetId = null,
    Guid? RunId = null, decimal? X = null, decimal? Z = null, string? Reason = null,
    bool? LimitsEnabled = null, int? LimitOpen = null,
    decimal? MeasuredMaxX = null, decimal? MeasuredMaxZ = null);

public sealed class RailImageForm
{
    public DateTimeOffset? CapturedAtUtc { get; set; }
    public string DeviceCode { get; set; } = string.Empty;
    public Guid BoxId { get; set; }
    public Guid? RunId { get; set; }
    public decimal? X { get; set; }
    public decimal? Z { get; set; }
    public IFormFile? File { get; set; }
}
