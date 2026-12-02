
using System.ComponentModel.DataAnnotations;

namespace CrabSenseBE.Application.DTOs.Farm;

/// <summary>
/// Request for performing a direct Farm Manager inspection
/// of an entire inbound crab lot.
/// </summary>
public sealed class CreateDirectCrabLotInspectionRequest
{
    /// <summary>
    /// Actual number of crabs observed during inspection,
    /// including dead-on-arrival crabs.
    /// </summary>
    [Required]
    [Range(1, int.MaxValue)]
    public int? ActualQuantity { get; init; }

    /// <summary>
    /// Actual number of dead-on-arrival crabs.
    /// </summary>
    [Required]
    [Range(0, int.MaxValue)]
    public int? ActualDeadOnArrival { get; init; }

    /// <summary>
    /// Actual inspection result: Good or Bad.
    /// </summary>
    [Required]
    [StringLength(16)]
    public string? Result { get; init; }

    /// <summary>
    /// Optional notes describing the condition of the crab lot.
    /// </summary>
    [StringLength(2000)]
    public string? ConditionNotes { get; init; }

    /// <summary>
    /// Optional rejection reason for a Bad inspection.
    /// </summary>
    [StringLength(2000)]
    public string? RejectionReason { get; init; }

    /// <summary>
    /// Optional evidence URLs.
    ///
    /// Evidence must be validated and authorized by the server
    /// before being persisted.
    /// </summary>
    public IReadOnlyList<string>? EvidenceUrls { get; init; }
}

/// <summary>
/// Represents a completed and accepted direct inspection.
/// </summary>
public sealed record CrabLotInspectionDto(
    Guid Id,
    Guid CrabLotId,
    Guid InspectionAssignmentId,
    string InspectionMode,
    string AssignmentStatus,
    string ReportStatus,
    Guid InspectorUserId,
    Guid ResponsibleManagerId,
    int RevisionNumber,
    int DeclaredQuantity,
    int DeclaredDeadOnArrival,
    int ActualQuantity,
    int ActualDeadOnArrival,
    int ActualLiveQuantity,
    string Result,
    string? ConditionNotes,
    string? RejectionReason,
    IReadOnlyList<string> EvidenceUrls,
    DateTime InspectedAt,
    DateTime SubmittedAt,
    Guid? ReviewedByUserId,
    DateTime? ReviewedAt,
    string CrabLotStatus);
