using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Domain.Entities;
using System.Text.Json;
using Xunit;
namespace CrabSenseBE.UnitTests.Api;
public sealed class WaterBenchSensorDiagnosticTests
{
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
