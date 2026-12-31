using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

// No image, area, device ID or actuator command is accepted from the network.
public sealed record WaterBenchCameraReport(Guid StationId, string MasterHardwareId,
    string SlaveHardwareId, DateTimeOffset CheckedAt, string Result);

[ApiController]
[Route("api/edge/water-bench/camera-status")]
public sealed class WaterBenchCameraController(AppDbContext db, IKioskProvisioningService kiosks) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Report(WaterBenchCameraReport report, CancellationToken ct)
    {
        var session = await kiosks.GetSessionAsync(Request.Headers["X-Kiosk-Key"].FirstOrDefault() ?? "", ct);
        var kioskId = session.Data?.KioskId ?? throw AppException.Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var kiosk = await db.FarmKiosks.AsNoTracking()
            .SingleOrDefaultAsync(k => k.Id == kioskId && k.Status != "Revoked" && k.Status != "Created", ct)
            ?? throw AppException.Unauthorized();
        await WaterBenchConfiguration.LockArea(db, kiosk.FarmingAreaId, ct);
        var stations = await WaterBenchConfiguration.Active(db, kiosk.FarmingAreaId)
            .AsNoTracking().Take(2).ToListAsync(ct);
        if (stations.Count != 1 || !Matches(stations[0], kioskId, report))
            throw AppException.Forbidden("Camera station or board pair mismatch.");

        var devices = await db.Devices.Where(d => d.FarmingAreaId == kiosk.FarmingAreaId &&
            d.DeviceCode == DeviceConnectionPolicy.WaterBenchCameraCode).Take(2).ToListAsync(ct);
        if (devices.Count != 1) throw AppException.Conflict("Unique station camera required.");
        var camera = devices[0];
        if (await db.CameraRecordingAgents.AnyAsync(a => a.Enabled && a.DeviceId == camera.Id, ct) ||
            await db.CameraRails.AnyAsync(r => r.CameraDeviceId == camera.Id, ct))
            throw AppException.Conflict("Camera already assigned.");
        var now = DateTime.UtcNow;
        Apply(camera, kiosk, report, now);
        await db.SaveChangesAsync(ct);
        var policy = new DeviceConnectionPolicy(await db.DeviceMonitoringPolicies.AsNoTracking()
            .Where(p => p.SourceType == "camera" && (p.SourceId == camera.Id || p.SourceId == Guid.Empty))
            .ToListAsync(ct));
        var state = DeviceConnectionPolicy.Status(camera, now, policy.DeviceTimeout(camera));
        await tx.CommitAsync(ct);
        return Ok(new { camera.DeviceCode, state, camera.CameraProbedAt, camera.LastSeenAt });
    }

    internal static bool Matches(WaterBenchStation station, Guid kioskId, WaterBenchCameraReport report) =>
        station.RevokedAt == null && station.KioskId == kioskId && station.Id == report.StationId &&
        WaterBenchConfiguration.HardwareId(report.MasterHardwareId) &&
        WaterBenchConfiguration.HardwareId(report.SlaveHardwareId) &&
        report.MasterHardwareId != report.SlaveHardwareId &&
        station.MasterHardwareId == report.MasterHardwareId && station.SlaveHardwareId == report.SlaveHardwareId;

    internal static void Apply(Device camera, FarmKiosk kiosk, WaterBenchCameraReport report, DateTime now)
    {
        if (!DeviceConnectionPolicy.IsBenchCamera(camera) || camera.FarmingAreaId != kiosk.FarmingAreaId ||
            camera.FarmingRowId.HasValue || (camera.KioskId.HasValue && camera.KioskId != kiosk.Id) ||
            (camera.WaterBenchCameraStationId.HasValue && camera.WaterBenchCameraStationId != report.StationId) ||
            camera.EdgeState is not ("Approved" or "Online") || camera.Status == DeviceStatus.Maintenance)
            throw AppException.Conflict("Camera not eligible for this station.");

        var at = report.CheckedAt.UtcDateTime;
        if (report.Result is not ("verified" or "failed") || at < now.AddSeconds(-30) || at > now.AddSeconds(5))
            throw AppException.BadRequest("Invalid camera result or timestamp.");
        if (at <= camera.CameraProbedAt || at <= camera.LastSeenAt)
            throw AppException.Conflict("Out-of-order camera check.");
        camera.WaterBenchCameraStationId = report.StationId;
        camera.CameraProbedAt = at;
        camera.Status = report.Result == "verified" ? DeviceStatus.Online : DeviceStatus.Error;
        if (report.Result == "verified") camera.LastSeenAt = at;
    }
}
