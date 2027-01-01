using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Domain.Entities;
using System.Text.Json;
using Xunit;
namespace CrabSenseBE.UnitTests.Api;
public sealed class WaterBenchSensorDiagnosticTests
{
    [Fact] public void FieldReadingsRequireConsistentRawInputsAndExpire()
    {
        var now=DateTime.UtcNow;
        var f=new WaterBenchFieldDisplay(now.AddHours(-1),29.9m,"single_point_unverified",
            7.46m,"single_point_nominal_slope",22.6m,"single_point_unverified");
        var r=new SensorDiagnosticRequest(2,Guid.NewGuid(),"001122334455",1,1,100,now,1425,177,8585,0,false,"abcdef123456",f);
        Assert.True(SensorDiagnosticPolicy.Valid(r,now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {RtdFault=1},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {MasterHardwareId=r.Peer},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {AgeMs=3000},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {TdsPinMv=null},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {FieldComparison=f with {TemperatureC=null, TemperatureStatus="no_valid_temperature"}},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {FieldComparison=f with {Ph=15}},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {Schema=1},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {Calibrated=true},now));
        var sample=new WaterBenchSensorDiagnostic{StationId=r.StationId,Boot=1,Sequence=1,ObservedAt=now};
        var field=new WaterBenchFieldReading{StationId=r.StationId,Boot=1,Sequence=1,ReceivedAt=now,ReferenceAt=now,Ph=f.Ph};
        bool Visible(DateTime at) => JsonSerializer.SerializeToElement(SensorDiagnosticPolicy.View(sample,at,field))
            .GetProperty("fieldComparison").ValueKind==JsonValueKind.Object;
        Assert.True(Visible(now));
        Assert.False(Visible(now.AddSeconds(5)));
        field.Sequence=2;
        Assert.False(Visible(now));
    }

    [Fact] public void RawContractRejectsStaleAndCalibrated()
    {
        var now=DateTime.UtcNow;
        var r=new SensorDiagnosticRequest(1,Guid.NewGuid(),"001122334455",1,1,100,now,1385,54,27600,0,false);
        Assert.True(SensorDiagnosticPolicy.Valid(r,now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {Calibrated=true},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {PhPinMv=3000},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r with {RtdFault=null},now));
        Assert.False(SensorDiagnosticPolicy.Valid(r,now.AddSeconds(5)));
        var row=new WaterBenchSensorDiagnostic{Boot=1,Sequence=1,AgeMs=100,ObservedAt=now,ReceivedAt=now,PhPinMv=1385};
        var view=JsonSerializer.SerializeToElement(SensorDiagnosticPolicy.View(row,now.AddSeconds(5)));
        Assert.False(view.GetProperty("fresh").GetBoolean());
        Assert.Equal(JsonValueKind.Null,view.GetProperty("phPinMv").ValueKind);
        Assert.Equal(JsonValueKind.Null,view.GetProperty("temperatureC").ValueKind);
    }
}
