using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

// Per-area work is kept separately from the canonical whole-lot result.
public sealed class CrabLotAreaInspection : BaseEntity
{
    public Guid CrabLotId { get; set; }
    public Guid FarmingAreaId { get; set; }
    public Guid ManagerUserId { get; set; }
    public Guid StaffUserId { get; set; }
    public int PlannedQuantity { get; set; }
    public string Status { get; set; } = "Assigned";
    public int? ActualQuantity { get; set; }
    public int? DeadQuantity { get; set; }
    public int? HealthyQuantity { get; set; }
    public int? WeakQuantity { get; set; }
    public int? InjuredQuantity { get; set; }
    public string? Result { get; set; }
    public string? Notes { get; set; }
    public string? ReviewNotes { get; set; }
    public DateTime AssignedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public long Version { get; set; }
    // Null until a reviewed report has an explicit disposition.
    public string? Disposition { get; set; }
    public int? AcceptedLiveQuantity { get; set; }
    public string? DispositionNotes { get; set; }
    public DateTime? DispositionAt { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string HistoryJson { get; set; } = "[]";
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string? LotCode { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string? AreaName { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int? TotalBoxCount { get; set; }
}
