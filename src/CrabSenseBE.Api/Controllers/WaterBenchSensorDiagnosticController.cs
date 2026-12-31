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

public sealed record WaterBenchFieldDisplay(DateTimeOffset ReferenceAt, decimal? TemperatureC, string TemperatureStatus,
    decimal? Ph, string PhStatus, decimal? TdsPpm, string TdsStatus);

public sealed record SensorDiagnosticRequest(int Schema,Guid StationId,string Peer,long Boot,long Sequence,int AgeMs,
    DateTimeOffset ObservedAt,int? PhPinMv,int? TdsPinMv,int? RtdRaw,int? RtdFault,bool Calibrated,
    string? MasterHardwareId = null, WaterBenchFieldDisplay? FieldComparison = null);

internal static class SensorDiagnosticPolicy
{
    internal static bool Valid(SensorDiagnosticRequest r,DateTime now)=>
        (r.Schema == 1 ? r.FieldComparison == null : r.Schema == 2 && ValidDisplay(r)) &&
        !r.Calibrated&&r.StationId!=Guid.Empty&&WaterBenchConfiguration.HardwareId(r.Peer)&&
        r.Boot is >0 and <=uint.MaxValue&&r.Sequence is >0 and <=uint.MaxValue&&r.AgeMs is >=0 and <3000&&
        r.PhPinMv is null or >=0 and <3000&&r.TdsPinMv is null or >=0 and <3000&&
        ((r.RtdRaw is null&&r.RtdFault is null)||(r.RtdRaw is >=0 and <=32767&&r.RtdFault is >=0 and <=255))&&
        r.ObservedAt.UtcDateTime<=now.AddMilliseconds(500)&&
        (now-r.ObservedAt.UtcDateTime).TotalMilliseconds+r.AgeMs<5000;
    private static bool ValidDisplay(SensorDiagnosticRequest r)
    {
        if (r.FieldComparison is not { } f || r.MasterHardwareId is null ||
            !WaterBenchConfiguration.HardwareId(r.MasterHardwareId) || r.MasterHardwareId == r.Peer ||
            f.ReferenceAt == default || f.ReferenceAt > r.ObservedAt) return false;
        var temperatureOk = f.TemperatureC.HasValue
            ? f.TemperatureC is >= -10 and <= 60 && r.RtdRaw is > 0 and < 32767 && r.RtdFault == 0 &&
              f.TemperatureStatus == "single_point_unverified"
            : f.TemperatureStatus is "no_valid_temperature" or "out_of_range";
        var phOk = f.Ph.HasValue
            ? f.Ph is >= 0 and <= 14 && r.PhPinMv > 0 && f.PhStatus == "single_point_nominal_slope"
            : f.PhStatus is "no_sample" or "out_of_range";
        var tdsOk = f.TdsPpm.HasValue
            ? f.TdsPpm is >= 0 and <= 1000 && r.TdsPinMv > 0 && f.TemperatureC is >= 0 and <= 50 &&
              f.TdsStatus == "single_point_unverified"
            : f.TdsStatus is "no_sample" or "check_input_voltage" or "adc_scale_required" or
              "invalid_factor" or "valid_temperature_required" or "out_of_range";
        return temperatureOk && phOk && tdsOk;
    }

    internal static object View(WaterBenchSensorDiagnostic? row,DateTime now,WaterBenchFieldReading? field=null)
    {
        double age=row is null?double.MaxValue:row.AgeMs+Math.Max(0,(now-row.ObservedAt).TotalMilliseconds);
        bool fresh=row is not null&&age<5000;
        var display=fresh && field != null && field.StationId == row!.StationId &&
            field.Boot == row.Boot && field.Sequence == row.Sequence
            ? new WaterBenchFieldDisplay(field.ReferenceAt,field.TemperatureC,field.TemperatureStatus,
                field.Ph,field.PhStatus,field.TdsPpm,field.TdsStatus) : null;
        return new{schema=display == null ? 1 : 2,fieldComparison=display,source="slave_adc1",quality="uncalibrated_diagnostic",calibrated=false,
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
        if(station.Id!=request.StationId||station.SlaveHardwareId!=request.Peer||
           (request.Schema==2 && station.MasterHardwareId!=request.MasterHardwareId))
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
        if (request.FieldComparison is { } display)
        {
            var measured = row.ObservedAt.AddMilliseconds(-row.AgeMs);
            var minute = measured.AddTicks(-(measured.Ticks % TimeSpan.TicksPerMinute));
            var fields = db.Set<WaterBenchFieldReading>();
            var point = await fields.FindAsync(new object[] { station.Id, kiosk.FarmingAreaId, minute },ct);
            if (point is null)
            {
                point = new() { StationId=station.Id, AreaId=kiosk.FarmingAreaId, MinuteUtc=minute };
                fields.Add(point);
            }
            if (point.MeasuredAt > measured) throw AppException.Conflict("Out-of-order sample.");
            point.MeasuredAt=measured; point.ReceivedAt=now; point.Peer=request.Peer;
            point.ReferenceAt=display.ReferenceAt.UtcDateTime;
            point.Boot=request.Boot; point.Sequence=request.Sequence;
            point.TemperatureC=display.TemperatureC; point.TemperatureStatus=display.TemperatureStatus;
            point.Ph=display.Ph; point.PhStatus=display.PhStatus;
            point.TdsPpm=display.TdsPpm; point.TdsStatus=display.TdsStatus;
        }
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
        // Fetch both channels in one statement so a concurrent upload cannot split their sequences.
        var pair = station == null ? null : await (
            from row in db.WaterBenchSensorDiagnostics.AsNoTracking().Where(x => x.StationId == station.Id)
                .OrderByDescending(x => x.ReceivedAt).ThenByDescending(x => x.Boot).Take(1)
            from field in db.Set<WaterBenchFieldReading>().AsNoTracking()
                .Where(x => x.StationId == station.Id && x.AreaId == areaId && x.Peer == station.SlaveHardwareId)
                .OrderByDescending(x => x.MinuteUtc).Take(1).DefaultIfEmpty()
            select new { row, field }).FirstOrDefaultAsync(ct);
        Response.Headers.CacheControl="no-store";
        return Ok(ApiResponse<object>.Ok(SensorDiagnosticPolicy.View(pair?.row,DateTime.UtcNow,pair?.field)));
    }
}
