using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

public sealed record SensorDiagnosticRequest(int Schema,Guid StationId,string Peer,long Boot,long Sequence,int AgeMs,
    DateTimeOffset ObservedAt,int? PhPinMv,int? TdsPinMv,int? RtdRaw,int? RtdFault,bool Calibrated);

internal static class SensorDiagnosticPolicy
{
    internal static bool Valid(SensorDiagnosticRequest r,DateTime now)=>
        r.Schema==1&&!r.Calibrated&&r.StationId!=Guid.Empty&&WaterBenchConfiguration.HardwareId(r.Peer)&&
        r.Boot is >0 and <=uint.MaxValue&&r.Sequence is >0 and <=uint.MaxValue&&r.AgeMs is >=0 and <5000&&
        r.PhPinMv is null or >=0 and <3000&&r.TdsPinMv is null or >=0 and <3000&&
        ((r.RtdRaw is null&&r.RtdFault is null)||(r.RtdRaw is >=0 and <=32767&&r.RtdFault is >=0 and <=255))&&
        r.ObservedAt.UtcDateTime<=now.AddMilliseconds(500)&&
        (now-r.ObservedAt.UtcDateTime).TotalMilliseconds+r.AgeMs<5000;
    internal static object View(WaterBenchSensorDiagnostic? row,DateTime now)
    {
        double age=row is null?double.MaxValue:row.AgeMs+Math.Max(0,(now-row.ObservedAt).TotalMilliseconds);
        bool fresh=row is not null&&age<5000;
        return new{schema=1,source="slave_adc1",quality="uncalibrated_diagnostic",calibrated=false,
            fresh,observedAt=row?.ObservedAt,receivedAt=row?.ReceivedAt,boot=row?.Boot,sequence=row?.Sequence,
            ageMs=fresh?(int?)Math.Ceiling(age):null,
            phPinMv=fresh?row?.PhPinMv:null,tdsPinMv=fresh?row?.TdsPinMv:null,
            rtdRaw=fresh?row?.RtdRaw:null,rtdFault=fresh?row?.RtdFault:null,
            ph=(double?)null,tdsPpm=(double?)null,temperatureC=(double?)null,liveHardwareVerified=false};
    }
}

[ApiController]
[Route("api/edge/water-bench/sensor-diagnostics")]
public sealed class WaterBenchEdgeSensorDiagnosticController(AppDbContext db,IKioskProvisioningService kiosks):ControllerBase
{
    [AllowAnonymous]
    [HttpPost]
    [RequestSizeLimit(2048)]
    public async Task<IActionResult> Post(SensorDiagnosticRequest request,CancellationToken ct)
    {
        var session=await kiosks.GetSessionAsync(Request.Headers["X-Kiosk-Key"].FirstOrDefault()??"",ct);
        var id=session.Data?.KioskId??throw AppException.Unauthorized("Kiosk credential required.");
        var kiosk=await db.FarmKiosks.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.Status!="Revoked",ct)
            ??throw AppException.Unauthorized("Kiosk revoked.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await WaterBenchConfiguration.LockArea(db,kiosk.FarmingAreaId,ct);
        var station=await db.WaterBenchStations.AsNoTracking().SingleOrDefaultAsync(x=>x.KioskId==id&&x.RevokedAt==null,ct)
            ??throw AppException.NotFound("Active WaterBench station");
        if(station.Id!=request.StationId||station.SlaveHardwareId!=request.Peer)
            throw AppException.BadRequest("Diagnostic station or peer mismatch.");
        var now=DateTime.UtcNow;
        if(!SensorDiagnosticPolicy.Valid(request,now))throw AppException.BadRequest("Invalid or stale raw diagnostic.");
        var latest=await db.WaterBenchSensorDiagnostics.Where(x=>x.StationId==station.Id)
            .OrderByDescending(x=>x.ReceivedAt).ThenByDescending(x=>x.Boot).FirstOrDefaultAsync(ct);
        var row=await db.WaterBenchSensorDiagnostics.FindAsync(new object[]{station.Id,request.Boot},ct);
        if(row!=null&&(latest?.Boot!=row.Boot||request.Sequence<row.Sequence))
            throw AppException.Conflict("Retired boot or sequence.");
        if(row!=null&&request.Sequence==row.Sequence)
        {
            if(row.PhPinMv!=request.PhPinMv||row.TdsPinMv!=request.TdsPinMv||row.RtdRaw!=request.RtdRaw||row.RtdFault!=request.RtdFault)
                throw AppException.Conflict("Sequence payload changed.");
            return Ok(ApiResponse<object>.Ok(new{duplicate=true,request.Boot,request.Sequence}));
        }
        if(row==null)
        {
            row=new(){StationId=station.Id,Boot=request.Boot};
            db.WaterBenchSensorDiagnostics.Add(row);
        }
        row.Sequence=request.Sequence;row.AgeMs=request.AgeMs;row.ObservedAt=request.ObservedAt.UtcDateTime;
        row.ReceivedAt=now;row.PhPinMv=request.PhPinMv;row.TdsPinMv=request.TdsPinMv;row.RtdRaw=request.RtdRaw;row.RtdFault=request.RtdFault;
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return Ok(ApiResponse<object>.Ok(new{duplicate=false,request.Boot,request.Sequence}));
    }
}

[ApiController]
[Route("api/areas/{areaId:guid}/water-bench/sensor-diagnostics")]
[Authorize(Roles=AppRoles.FarmWrite)]
public sealed class WaterBenchSensorDiagnosticController(AppDbContext db,IUnitOfWork uow,ICurrentUserService user):ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid areaId,CancellationToken ct)
    {
        await new FarmAreaScope(uow,user).EnsureAsync(areaId,false,ct);
        var station=await WaterBenchConfiguration.Active(db,areaId).AsNoTracking().SingleOrDefaultAsync(ct);
        var row=station is null?null:await db.WaterBenchSensorDiagnostics.AsNoTracking().Where(x=>x.StationId==station.Id)
            .OrderByDescending(x=>x.ReceivedAt).ThenByDescending(x=>x.Boot).FirstOrDefaultAsync(ct);
        Response.Headers.CacheControl="no-store";
        return Ok(ApiResponse<object>.Ok(SensorDiagnosticPolicy.View(row,DateTime.UtcNow)));
    }
}
