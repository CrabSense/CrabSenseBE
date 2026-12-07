
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrabSenseBE.Application.DTOs.Farm;

/// <summary>
/// Requests generation or explicit regeneration of the
/// canonical working stocking summary.
///
/// All registration quantities, measurements, identities,
/// and aggregates are calculated by the server.
/// </summary>
public sealed class GenerateCrabLotStockingSummaryRequest
{
    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [Required]
    public long? ExpectedAssignmentVersion { get; set; }

    /// <summary>
    /// Null when creating the first working summary.
    ///
    /// Required when explicitly regenerating an existing
    /// working summary.
    /// </summary>
    public long? ExpectedSummaryVersion { get; set; }

    [MaxLength(2000)]
    public string? Notes { get; set; }
}

/// <summary>
/// Represents a persisted canonical stocking summary.
///
/// Does not expose domain entities or EF navigation
/// properties.
/// </summary>
public sealed class CrabLotStockingSummaryDto
{
    public Guid Id { get; set; }

    public Guid CrabLotId { get; set; }

    public Guid StockingAssignmentId { get; set; }

    public Guid InspectionReportId { get; set; }

    public Guid FarmingAreaId { get; set; }

    public Guid ResponsibleManagerId { get; set; }

    public Guid GeneratedByUserId { get; set; }

    public DateTime GeneratedAt { get; set; }

    public int Revision { get; set; }

    public string Status { get; set; } = string.Empty;

    public int TargetQuantity { get; set; }

    public int RegisteredCount { get; set; }

    public int RemainingQuantity { get; set; }

    public int BoxCount { get; set; }

    public decimal TotalInitialWeightGram { get; set; }

    public JsonElement Snapshot { get; set; }

    public string SourceFingerprint { get; set; } =
        string.Empty;

    public string? Notes { get; set; }

    public DateTime? InvalidatedAt { get; set; }

    public bool IsStale { get; set; }

    public Guid? SubmittedByUserId { get; set; }

    public DateTime? SubmittedAt { get; set; }

    public string LotStatus { get; set; } =
        string.Empty;

    public string AssignmentStatus { get; set; } =
        string.Empty;

    public DateTime? StockedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public uint LotConcurrencyVersion { get; set; }

    public long AssignmentConcurrencyVersion { get; set; }

    public long SummaryConcurrencyVersion { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

/// <summary>
/// Requests an authorized correction of one crab's
/// canonical initial stocking registration data.
///
/// Editable initial fields are supplied as a complete
/// replacement. Current operational data is excluded.
/// </summary>
public sealed class CorrectCrabLotRegistrationRequest
{
    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [Required]
    public long? ExpectedAssignmentVersion { get; set; }

    [Required]
    public long? ExpectedCrabVersion { get; set; }

    /// <summary>
    /// Required when a working stocking summary exists.
    /// </summary>
    public long? ExpectedSummaryVersion { get; set; }

    [Required]
    public decimal? WeightGram { get; set; }

    [Required]
    public decimal? CarapaceWidthMm { get; set; }

    [Required]
    public decimal? CarapaceLengthMm { get; set; }

    [Required]
    public string? Gender { get; set; }

    [JsonRequired]
    [MaxLength(100)]
    public string? CrabType { get; set; }

    [JsonRequired]
    [MaxLength(100)]
    public string? InitialCondition { get; set; }

    [JsonRequired]
    [MaxLength(1000)]
    public string? Notes { get; set; }

    [Required]
    [MaxLength(500)]
    public string? Reason { get; set; }
}

/// <summary>
/// Represents the canonical initial registration values
/// after an authorized correction operation.
/// </summary>
public sealed class CorrectedCrabRegistrationDto
{
    public Guid CrabId { get; set; }

    public string CrabCode { get; set; } = string.Empty;

    public string QrCode { get; set; } = string.Empty;

    public Guid InitialBoxAllocationId { get; set; }

    public Guid InitialBoxId { get; set; }

    public Guid InitialWeightHistoryId { get; set; }

    public decimal WeightGram { get; set; }

    public decimal CarapaceWidthMm { get; set; }

    public decimal CarapaceLengthMm { get; set; }

    public string Gender { get; set; } = string.Empty;

    public string? CrabType { get; set; }

    public string? InitialCondition { get; set; }

    public string? Notes { get; set; }

    public DateTime RegisteredAt { get; set; }

    public long CrabConcurrencyVersion { get; set; }
}

/// <summary>
/// Represents the result of an atomic registration
/// correction operation.
///
/// A successful correction does not submit or approve
/// the working stocking summary.
/// </summary>
public sealed class CrabLotRegistrationCorrectionResultDto
{
    public Guid CrabLotId { get; set; }

    public Guid StockingAssignmentId { get; set; }

    public bool Changed { get; set; }

    public Guid? CorrectionId { get; set; }

    public DateTime? CorrectedAt { get; set; }

    public Guid? SummaryId { get; set; }

    public bool SummaryInvalidated { get; set; }

    public DateTime? SummaryInvalidatedAt { get; set; }

    public long? SummaryConcurrencyVersion { get; set; }

    public int TargetQuantity { get; set; }

    public int RegisteredQuantity { get; set; }

    public int RemainingQuantity { get; set; }

    public string LotStatus { get; set; } = string.Empty;

    public string AssignmentStatus { get; set; } =
        string.Empty;

    public DateTime? StockedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public uint LotConcurrencyVersion { get; set; }

    public long AssignmentConcurrencyVersion { get; set; }

    public CorrectedCrabRegistrationDto Crab { get; set; } =
        new();
}


/// <summary>
/// Represents a public summary validation finding.
///
/// Internal persistence details and unauthorized
/// entity information must not be exposed.
/// </summary>
public sealed class CrabLotStockingSummaryFindingDto
{
    public string Code { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Represents the computed validity of a canonical
/// stocking summary at a specific evaluation time.
///
/// This is not a persisted workflow status and does
/// not independently authorize summary submission.
/// </summary>
public sealed class CrabLotStockingSummaryValidityDto
{
    public string Status { get; set; } = string.Empty;

    public bool IsValid { get; set; }

    public bool IsStale { get; set; }

    public bool RequiresRegeneration { get; set; }

    public DateTime EvaluatedAt { get; set; }

    public IReadOnlyList<CrabLotStockingSummaryFindingDto>
        Findings { get; set; } =
            Array.Empty<
                CrabLotStockingSummaryFindingDto>();
}



/// <summary>
/// Returns the authorized working stocking summary,
/// current registration progress, and computed validity.
///
/// The summary may be absent when it has not been
/// generated or when its contents cannot safely be
/// exposed due to an integrity failure.
/// </summary>
public sealed class CrabLotStockingSummaryReviewDto
{
    public Guid CrabLotId { get; set; }

    public Guid StockingAssignmentId { get; set; }

    public Guid InspectionReportId { get; set; }

    public Guid FarmingAreaId { get; set; }

    public Guid ResponsibleManagerId { get; set; }

    public Guid AssignedStaffUserId { get; set; }

    // Display-only names. IDs above remain canonical for authorization,
    // concurrency checks, and mutation requests.
    public string? LotName { get; set; }

    public string? FarmingAreaName { get; set; }

    public string? ResponsibleManagerName { get; set; }

    public string? AssignedStaffName { get; set; }

    public int TargetQuantity { get; set; }

    public int RegisteredQuantity { get; set; }

    public int RemainingQuantity { get; set; }

    public bool HasSummary { get; set; }

    public CrabLotStockingSummaryDto?
        Summary { get; set; }

    public CrabLotStockingSummaryValidityDto
        Validity { get; set; } = new();

    public string LotStatus { get; set; } =
        string.Empty;

    public string AssignmentStatus { get; set; } =
        string.Empty;

    public DateTime? StockedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public uint LotConcurrencyVersion { get; set; }

    public long AssignmentConcurrencyVersion { get; set; }

    /// <summary>
    /// Metadata for the canonical current revision.
    /// May be present when the snapshot cannot safely
    /// be exposed through Summary.
    /// </summary>
    public CrabLotStockingSummaryRevisionMetadataDto?
        CurrentSummaryMetadata { get; set; }

    /// <summary>
    /// Metadata for the most recent rejected revision.
    /// This is not a working mutation target.
    /// </summary>
    public CrabLotStockingSummaryRevisionMetadataDto?
        LatestRejectedSummaryMetadata { get; set; }

    /// <summary>
    /// Total canonical revision count, including
    /// the current revision when present.
    /// Null when revision history cannot be verified.
    /// </summary>
    public int? HistoryCount { get; set; }
}

/// <summary>
/// Represents canonical revision lifecycle metadata
/// without exposing snapshot or fingerprint contents.
/// </summary>
public sealed class CrabLotStockingSummaryRevisionMetadataDto
{
    public Guid SummaryId { get; set; }

    public int Revision { get; set; }

    public string Status { get; set; } = string.Empty;

    public long ConcurrencyVersion { get; set; }

    public Guid GeneratedByUserId { get; set; }

    public DateTime GeneratedAt { get; set; }

    public Guid? SubmittedByUserId { get; set; }

    public DateTime? SubmittedAt { get; set; }

    public Guid? ReviewedByUserId { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public string? ReviewNotes { get; set; }

    public DateTime? InvalidatedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

/// <summary>
/// Represents authorized canonical revision history.
/// Revision metadata is ordered from oldest to newest.
///
/// Historical review decisions are independent of
/// current registration source freshness.
/// </summary>
public sealed class CrabLotStockingSummaryHistoryDto
{
    public Guid CrabLotId { get; set; }

    public Guid StockingAssignmentId { get; set; }

    public Guid FarmingAreaId { get; set; }

    public Guid ResponsibleManagerId { get; set; }

    public Guid AssignedStaffUserId { get; set; }

    public string LotStatus { get; set; } = string.Empty;

    public string AssignmentStatus { get; set; } =
        string.Empty;

    public uint LotConcurrencyVersion { get; set; }

    public long AssignmentConcurrencyVersion { get; set; }

    public Guid? CurrentSummaryId { get; set; }

    public int HistoryCount { get; set; }

    public IReadOnlyList<
        CrabLotStockingSummaryRevisionMetadataDto>
        Revisions { get; set; } =
            Array.Empty<
                CrabLotStockingSummaryRevisionMetadataDto>();
}

