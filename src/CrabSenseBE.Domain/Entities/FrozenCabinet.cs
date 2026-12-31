using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

public sealed class FrozenCabinet : BaseEntity
{
    public Guid FarmingAreaId { get; set; }
    public string Name { get; set; } = "";
    public int Priority { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class FrozenBin : BaseEntity
{
    public Guid CabinetId { get; set; }
    public string Name { get; set; } = "";
    public string Grade { get; set; } = "";
    public int Capacity { get; set; }
    public int Priority { get; set; }
    public bool Active { get; set; } = true;
}
