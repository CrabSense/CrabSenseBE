using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/edge/water-bench/twin")]
public sealed class WaterBenchEdgeTwinController(AppDbContext db, IKioskProvisioningService kiosks,
    WaterBenchTwinFeed feed) : ControllerBase
{
    [HttpPost, AllowAnonymous, RequestSizeLimit(8192)]
    public async Task<IActionResult> Post(TwinUpload request, CancellationToken ct)
    {
        var session=await kiosks.GetSessionAsync(Request.Headers["X-Kiosk-Key"].FirstOrDefault() ?? "",ct);
        var id=session.Data?.KioskId ?? throw AppException.Unauthorized("Kiosk credential required.");
        var station=await db.WaterBenchStations.AsNoTracking().SingleOrDefaultAsync(s=>
            s.Id==request.StationId && s.KioskId==id && s.RevokedAt==null &&
            db.FarmKiosks.Any(k=>k.Id==id && k.Status!="Revoked"),ct)
            ?? throw AppException.NotFound("Active station owned by this Kiosk");
        var snapshot=await db.WaterBenchControlSnapshots.AsNoTracking().SingleOrDefaultAsync(s=>s.StationId==station.Id,ct);
        if (snapshot is null || request.ConfigurationVersion!=station.ConfigurationVersion ||
            request.MasterHardwareId!=station.MasterHardwareId || request.SlaveHardwareId!=station.SlaveHardwareId ||
            request.ConnectionId!=snapshot.ConnectionId || request.BootId!=snapshot.BootId ||
            !WaterBenchTwinFeed.Matches(station,snapshot,DateTime.UtcNow))
            throw AppException.Conflict("Twin connection is not current.");
        if (!feed.Publish(new(station.Id,station.ConfigurationVersion,request.ConnectionId,request.BootId),
            request.Reading,DateTimeOffset.UtcNow)) throw AppException.BadRequest("Invalid or stale twin event.");
        return NoContent();
    }
}

[ApiController]
[Route("api/areas/{areaId:guid}/water-bench/twin")]
[Authorize(Roles=AppRoles.FarmManage)]
public sealed class WaterBenchTwinController(AppDbContext db, IUnitOfWork uow, ICurrentUserService user,
    WaterBenchTwinFeed feed) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid areaId, [FromQuery] long after, CancellationToken ct)
    {
        await new FarmAreaScope(uow,user).EnsureAsync(areaId,true,ct);
        Response.Headers.CacheControl="no-store";
        var station=await WaterBenchConfiguration.Active(db,areaId).AsNoTracking()
            .Where(s=>db.FarmKiosks.Any(k=>k.Id==s.KioskId && k.Status!="Revoked")).SingleOrDefaultAsync(ct);
        if (station is null) return Ok(ApiResponse<object>.Ok(new { state="unregistered" }));
        var snap=await db.WaterBenchControlSnapshots.AsNoTracking().SingleOrDefaultAsync(s=>s.StationId==station.Id,ct);
        if (snap is null || !WaterBenchTwinFeed.Matches(station,snap,DateTime.UtcNow))
            return Ok(ApiResponse<object>.Ok(new {state="unavailable",stationId=station.Id}));
        var scope=new TwinScope(station.Id,station.ConfigurationVersion,snap.ConnectionId,snap.BootId!);
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var reading=await feed.Next(scope,after,ct);
        timer.Stop();
        var now=DateTimeOffset.UtcNow;
        if (!WaterBenchOperatorPolicy.Fresh(snap,station.ConfigurationVersion,now.UtcDateTime)) reading=null;
        return Ok(ApiResponse<object>.Ok(new {
            state=reading is null ? "waiting" : reading.Linked ? "live" : "disconnected",
            stationId=station.Id, station.ConfigurationVersion, snap.ConnectionId, snap.BootId,
            serverTime=now, waitMs=timer.ElapsedMilliseconds, reading, physicalFlowMeasured=false
        }));
    }
}
