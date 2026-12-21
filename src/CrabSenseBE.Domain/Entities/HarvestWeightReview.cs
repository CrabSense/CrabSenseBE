using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

public sealed class HarvestWeightReview : BaseEntity
{
    public Guid FarmingAreaId { get; set; }
    public Guid CrabId { get; set; }
    public Guid BoxId { get; set; }
    public string CrabCode { get; set; } = "";
    public Guid? AssignmentLineId { get; set; }
    public Guid SubmittedByUserId { get; set; }
    public Guid? ReferenceMeasurementId { get; set; }
    public decimal ReferenceWeightGram { get; set; }
    public decimal FirstWeightGram { get; set; }
    public decimal ReweighedGram { get; set; }
    public string Note { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public Guid? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}
