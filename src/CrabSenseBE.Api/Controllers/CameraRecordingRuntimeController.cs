using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/cameras/{deviceId:guid}/recording-runtime")]
public sealed class CameraRecordingRuntimeController(AppDbContext db, IConfiguration config) : ControllerBase
{
    public record StartRequest(Guid ExecutionId, Guid ScheduleId, int ScheduleVersion);
    public record FailureRequest(Guid ExecutionId, Guid ScheduleId, int ScheduleVersion, string Error);
    public record FinishRequest(string Status, string? Error, Guid? MediaAssetId);
    private static IActionResult Result(object value) => new OkObjectResult(ApiResponse<object>.Ok(value));
    private async Task Authenticate(Guid deviceId,CancellationToken ct)
    {
        var assignment=await db.CameraRecordingAgents.AsNoTracking().SingleOrDefaultAsync(x=>x.DeviceId==deviceId,ct);
        if(assignment!=null)
        {
            if(!assignment.Enabled||!assignment.KioskId.HasValue)throw AppException.Forbidden("Recording agent disabled.");
            var kiosk=await CameraRecordingKioskAuth.Require(db,Request,ct);
            if(kiosk.Id!=assignment.KioskId||!await db.Devices.AnyAsync(x=>x.Id==deviceId&&x.FarmingAreaId==kiosk.FarmingAreaId,ct))
                throw AppException.Forbidden("Camera not assigned to this Kiosk.");
            return;
        }
        // Legacy per-camera key only for cameras without a managed assignment.
        // Dedicated per-camera secret, provisioned outside the API; no shared fleet key or user JWT fallback.
        var expected=config[$"CameraRecording:AgentKeys:{deviceId:D}"];
        var actual=Request.Headers["X-Camera-Agent-Key"].FirstOrDefault();
        if(string.IsNullOrWhiteSpace(expected)||expected.Length<32||string.IsNullOrWhiteSpace(actual)||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected),Encoding.UTF8.GetBytes(actual)))
            throw AppException.Unauthorized();
    }
    private async Task<Device> Camera(Guid id,CancellationToken ct) =>
        await CameraRecordingLibrary.CameraDevices(db).SingleOrDefaultAsync(x=>x.Id==id,ct)
        ?? throw AppException.NotFound("Camera");
    private async Task<CameraSchedule?> Schedule(Guid id,CancellationToken ct) =>
        await (from a in db.CameraScheduleAssignments join s in db.CameraSchedules on a.ScheduleId equals s.Id
            where a.DeviceId==id&&!s.Deleted select s).SingleOrDefaultAsync(ct);
    private async Task<CameraRecordingExecution> Execution(Guid deviceId,Guid executionId,CancellationToken ct) =>
        await db.CameraRecordingExecutions.SingleOrDefaultAsync(x=>x.DeviceId==deviceId&&x.Id==executionId,ct)
        ?? throw AppException.NotFound("Recording execution");
    private async Task Save(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch(DbUpdateException){throw AppException.Conflict("Concurrent execution change; reload.");}
    }
    // 2026-12-01 11:20 (+07): cam hộp không ghi mp4. AI cua đã lột dùng ảnh khung ray.
    internal const string BoxVideoRetired = "BoxVideoRetired";
    private static AppException Retired() =>
        AppException.Conflict("Cam hộp không ghi video nữa. AI nhận diện cua đã lột dùng ảnh khung ray.");

    [AllowAnonymous]
    [HttpGet("configuration")]
    public async Task<IActionResult> Configuration(Guid deviceId,CancellationToken ct)
    {
        await Authenticate(deviceId,ct);var camera=await Camera(deviceId,ct);var s=await Schedule(deviceId,ct);
        var used=await CameraRecordingRetentionService.UsedBytes(db,deviceId,ct);
        return Result(new {
            deviceId, shouldRecord=false, reason=BoxVideoRetired,
            scheduleId=s?.Id, scheduleVersion=s?.Version, usedBytes=used,
            limitBytes=s is null ? null : CameraRecordingRetentionService.LimitBytes(s),
            streamUrl=CameraConfiguration.SafeUrl(camera.StreamUrl), monitorStream=false, leaseSeconds=90});
    }
    [AllowAnonymous]
    [HttpPost("executions")]
    public async Task<IActionResult> Start(Guid deviceId,StartRequest r,CancellationToken ct)
    {
        await Authenticate(deviceId,ct);
        _ = r;
        throw Retired();
    }
    [AllowAnonymous]
    [HttpPost("failures")]
    public async Task<IActionResult> Failure(Guid deviceId,FailureRequest r,CancellationToken ct)
    {
        await Authenticate(deviceId,ct);await Camera(deviceId,ct);
        if(r.ExecutionId==Guid.Empty||string.IsNullOrWhiteSpace(r.Error)||r.Error.Length>1000)
            throw AppException.BadRequest("Invalid failure report.");
        var existing=await db.CameraRecordingExecutions.SingleOrDefaultAsync(x=>x.Id==r.ExecutionId,ct);
        if(existing!=null)
        {
            if(existing.DeviceId!=deviceId||existing.ScheduleId!=r.ScheduleId||existing.ScheduleVersion!=r.ScheduleVersion)
                throw AppException.Conflict("Execution identity mismatch.");
            return Result(existing);
        }
        var s=await Schedule(deviceId,ct);
        if(s is null||s.Id!=r.ScheduleId||s.Version!=r.ScheduleVersion)
            throw AppException.Conflict("Schedule changed.");
        var now=DateTime.UtcNow;
        var row=new CameraRecordingExecution{Id=r.ExecutionId,DeviceId=deviceId,ScheduleId=s.Id,ScheduleVersion=s.Version,
            Status="Failed",StartedAt=now,EndedAt=now,LastHeartbeatAt=now,Error=r.Error.Trim()};
        db.CameraRecordingExecutions.Add(row);await Save(ct);return Result(row);
    }
    [AllowAnonymous]
    [HttpPost("executions/{executionId:guid}/heartbeat")]
    public async Task<IActionResult> Heartbeat(Guid deviceId,Guid executionId,CancellationToken ct)
    {
        await Authenticate(deviceId,ct);var camera=await Camera(deviceId,ct);var row=await Execution(deviceId,executionId,ct);
        var now=DateTime.UtcNow;
        if(row.Status!="Recording"||row.LastHeartbeatAt<now.AddSeconds(-90)) throw AppException.Conflict("Execution lease expired or closed.");
        var s=await Schedule(deviceId,ct);
        _ = (camera, s, now);
        return Result(new {executionId,shouldContinue=false,reason=BoxVideoRetired,leaseSeconds=90});
    }
    [AllowAnonymous]
    [HttpPost("executions/{executionId:guid}/captured")]
    public async Task<IActionResult> Captured(Guid deviceId,Guid executionId,CancellationToken ct)
    {
        await Authenticate(deviceId,ct);var row=await Execution(deviceId,executionId,ct);
        if(row.Status is "Uploading" or "Completed")return Result(row);
        if(row.Status!="Recording"&&!(row.Status=="Failed"&&row.Error=="Agent heartbeat expired."))throw AppException.Conflict("Execution already closed.");
        row.Status="Uploading";row.Error=null;row.EndedAt??=DateTime.UtcNow;await Save(ct);return Result(row);
    }
    [AllowAnonymous]
    [HttpPut("executions/{executionId:guid}/finish")]
    public async Task<IActionResult> Finish(Guid deviceId,Guid executionId,FinishRequest r,CancellationToken ct)
    {
        await Authenticate(deviceId,ct);var row=await Execution(deviceId,executionId,ct);
        if(r.Status is not ("Completed" or "Failed" or "Stopped")||r.Error?.Length>1000||
            (r.Status=="Completed"&&!r.MediaAssetId.HasValue)|| (r.Status=="Failed"&&string.IsNullOrWhiteSpace(r.Error)))
            throw AppException.BadRequest("Invalid execution outcome.");
        if(row.Status is not ("Recording" or "Uploading"))
        {
            if(row.Status==r.Status&&row.MediaAssetId==r.MediaAssetId) return Result(row);
            throw AppException.Conflict("Execution already closed.");
        }
        if(r.MediaAssetId.HasValue&&!await CameraRecordingLibrary.TechnicalImages(db).AnyAsync(x=>x.Id==r.MediaAssetId&&x.DeviceId==deviceId,ct))
            throw AppException.BadRequest("Image does not belong to this camera.");
        row.Status=r.Status;row.EndedAt??=DateTime.UtcNow;row.Error=r.Error;row.MediaAssetId=r.MediaAssetId;
        await Save(ct);return Result(row);
    }
    [AllowAnonymous]
    [HttpPost("executions/{executionId:guid}/video")]
    [RequestSizeLimit(60_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit=60_000_000)]
    public async Task<IActionResult> Upload(Guid deviceId,Guid executionId,IFormFile file,CancellationToken ct)
    {
        await Authenticate(deviceId,ct);
        _ = (executionId, file);
        throw Retired();
    }
    [Authorize(Roles=AppRoles.Platform)]
    [HttpGet("/api/cameras/{deviceId:guid}/recording-status")]
    public async Task<IActionResult> Status(Guid deviceId,CancellationToken ct)
    {
        await Camera(deviceId,ct);var s=await Schedule(deviceId,ct);
        var row=await db.CameraRecordingExecutions.AsNoTracking().Where(x=>x.DeviceId==deviceId).OrderByDescending(x=>x.StartedAt).FirstOrDefaultAsync(ct);
        var usedBytes=await CameraRecordingRetentionService.UsedBytes(db,deviceId,ct);
        var limitBytes=s is null?null:CameraRecordingRetentionService.LimitBytes(s);
        var agent=await db.CameraRecordingAgents.AsNoTracking().SingleOrDefaultAsync(x=>x.DeviceId==deviceId,ct);
        return Result(new {deviceId,scheduleId=s?.Id,scheduleName=s?.Name,scheduledNow=false,nextRecordingAt=(DateTime?)null,runtimeStatus=BoxVideoRetired,lastExecution=row,usedBytes,limitBytes,agentConfigured=agent is null?!string.IsNullOrWhiteSpace(config[$"CameraRecording:AgentKeys:{deviceId:D}"]):agent.Enabled&&agent.KioskId.HasValue,agentLastSeenAt=agent?.LastSeenAt,pendingClips=agent?.PendingClips,kioskId=agent?.KioskId});
    }
}
