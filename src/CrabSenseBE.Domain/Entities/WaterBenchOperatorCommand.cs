using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

/// <summary>A supervised request, delivered at most once. An ACK is not physical completion.</summary>
public sealed class WaterBenchOperatorCommand : BaseEntity
{
    public Guid StationId { get; set; }
    public Guid RequestId { get; set; }
    public Guid RequestedByUserId { get; set; }
    public string RequestHash { get; set; } = "";
    public string RequestJson { get; set; } = "{}";
    public string Action { get; set; } = "";
    public string Status { get; set; } = "pending";
    public DateTime ExpiresAt { get; set; }
    public DateTime? DispatchedAt { get; set; }
    public DateTime? OutcomeAt { get; set; }
    public string? ResultMessage { get; set; }
}

/// <summary>The last authenticated Kiosk observation. Never a physical-state guarantee.</summary>
public sealed class WaterBenchControlSnapshot
{
    public Guid StationId { get; set; }
    public int ConfigurationVersion { get; set; }
    public Guid ConnectionId { get; set; }
    public string? BootId { get; set; }
    public DateTime ObservedAt { get; set; }
    public DateTime ReceivedAt { get; set; }
    public string StatusJson { get; set; } = "{}";
    public string ScheduleJson { get; set; } = "{}";
}
