using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

public sealed class FarmHarvestSizeVersion : BaseEntity
{
    public Guid FarmId { get; set; }
    public int Version { get; set; }
    public decimal SmallMinGram { get; set; }
    public decimal SmallMaxGram { get; set; }
    public decimal MediumMaxGram { get; set; }
    public decimal LargeMaxGram { get; set; }
    public decimal ExtraLargeMaxGram { get; set; }
    public DateTimeOffset AppliedAtUtc { get; set; }
    public Guid AppliedByUserId { get; set; }
}
