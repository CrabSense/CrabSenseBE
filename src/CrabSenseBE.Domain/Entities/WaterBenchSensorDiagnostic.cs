namespace CrabSenseBE.Domain.Entities;

// Latest uncalibrated observation per station/firmware boot. Never a water quality reading.
public sealed class WaterBenchSensorDiagnostic
{
    public Guid StationId {get;set;}
    public long Boot {get;set;}
    public long Sequence {get;set;}
    public int AgeMs {get;set;}
    public int? PhPinMv {get;set;}
    public int? TdsPinMv {get;set;}
    public int? RtdRaw {get;set;}
    public int? RtdFault {get;set;}
    public DateTime ObservedAt {get;set;}
    public DateTime ReceivedAt {get;set;}
}
