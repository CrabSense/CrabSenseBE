using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

/// <summary>Committed create result, retained for the lifetime of the lot.</summary>
public sealed class CrabLotCreateReceipt : BaseEntity
{
    public Guid OwnerId { get; set; }
    public string RequestKey { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public string ResponseJson { get; set; } = "";
    public Guid CrabLotId { get; set; }
}
