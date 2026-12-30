using System.ComponentModel.DataAnnotations;

namespace CrabSenseBE.Application.DTOs.Farm;

/// <summary>
/// Registers one or more crabs within an active stocking assignment.
/// A single registration is represented by a batch of one item.
/// </summary>
public sealed class RegisterCrabLotCrabsRequest
{
    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [Required]
    public long? ExpectedAssignmentVersion { get; set; }

    [Required]
    public string AllocationMode { get; set; } = string.Empty;

    public Guid? FarmingRowId { get; set; }

    public Guid? StockingHoldId { get; set; }

    [Required]
    [MinLength(1)]
    [MaxLength(80)]
    public List<CrabLotRegistrationItem> Items { get; set; } = new();
}

public sealed record HoldStockingBoxesRequest(
    uint ExpectedLotVersion, long ExpectedAssignmentVersion, int Quantity,
    IReadOnlyList<Guid>? BoxIds = null, Guid? ReplaceHoldId = null, bool ActiveSession = false);

public sealed record StockingHeldBoxDto(
    Guid Id, string Code, Guid FarmingAreaId, Guid FarmingRowId, string Status);

public sealed record StockingBoxHoldDto(
    Guid Id, DateTime ExpiresAt, IReadOnlyList<StockingHeldBoxDto> Boxes);

public sealed class CrabLotRegistrationItem
{
    [Required, MinLength(1), MaxLength(5)]
    public List<string> ImageUrls { get; set; } = new();

    public Guid? BoxId { get; set; }

    [Required]
    public decimal? WeightGram { get; set; }

    [Required]
    public decimal? CarapaceWidthMm { get; set; }

    [Required]
    public decimal? CarapaceLengthMm { get; set; }

    public string? Gender { get; set; }

    [MaxLength(100)]
    public string? CrabType { get; set; }

    [MaxLength(100)]
    public string? InitialCondition { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }
}

/// <summary>
/// Represents an individual crab created by the registration operation.
/// </summary>
public sealed class RegisteredCrabDto
{
    public Guid CrabId { get; set; }

    public string CrabCode { get; set; } = string.Empty;

    public string QrCode { get; set; } = string.Empty;

    public Guid BoxId { get; set; }

    public string BoxCode { get; set; } = string.Empty;

    public DateTime RegisteredAt { get; set; }
}

/// <summary>
/// Returns registration progress and the latest concurrency versions.
/// Registration does not complete the stocking workflow.
/// </summary>
public sealed class CrabLotRegistrationResultDto
{
    public Guid CrabLotId { get; set; }

    public Guid AssignmentId { get; set; }

    public Guid FarmingAreaId { get; set; }

    public int TargetQuantity { get; set; }

    public int RegisteredQuantity { get; set; }

    public int RemainingQuantity { get; set; }

    public int RegisteredInOperation { get; set; }

    public string LotStatus { get; set; } = string.Empty;

    public string AssignmentStatus { get; set; } = string.Empty;

    public DateTime? StockedAt { get; set; }

    public uint LotConcurrencyVersion { get; set; }

    public long AssignmentConcurrencyVersion { get; set; }

    public IReadOnlyList<RegisteredCrabDto> Crabs { get; set; }
        = Array.Empty<RegisteredCrabDto>();
}
