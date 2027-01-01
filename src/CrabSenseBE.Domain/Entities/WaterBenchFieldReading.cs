namespace CrabSenseBE.Domain.Entities;

// Latest sample per UTC minute. Display only, never assay evidence or an actuator input.
public sealed class WaterBenchFieldReading
{
    public Guid StationId { get; set; }
    public Guid AreaId { get; set; }
    public string Peer { get; set; } = "";
    public DateTime MinuteUtc { get; set; }
    public DateTime MeasuredAt { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime ReferenceAt { get; set; }
    public long Boot { get; set; }
    public long Sequence { get; set; }
    public decimal? TemperatureC { get; set; }
    public decimal? Ph { get; set; }
    public decimal? TdsPpm { get; set; }
    public string TemperatureStatus { get; set; } = "";
    public string PhStatus { get; set; } = "";
    public string TdsStatus { get; set; } = "";
}
