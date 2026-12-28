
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

    public int? HealthyQuantity { get; init; }
    public int? WeakQuantity { get; init; }
    public int? InjuredQuantity { get; init; }
    public int? AcceptedQuantity { get; init; }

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
/// Assigns an eligible Farm Staff member to inspect
/// an entire inbound crab lot.
///
/// The responsible Manager and Staff farming area
/// are resolved by the server.
/// </summary>
public sealed class AssignCrabLotInspectionRequest
{
    /// <summary>
    /// Identifier of the Staff member selected by the Manager.
    /// </summary>
    [Required]
    public Guid? StaffUserId { get; init; }

    /// <summary>
    /// Optional inspection assignment instructions.
    /// </summary>
    [StringLength(1000)]
    public string? Notes { get; init; }
}

/// <summary>
/// Reassigns an existing delegated inspection to another
/// eligible Farm Staff member.
///
/// The existing assignment identity, responsible Manager,
/// and historical reports must remain unchanged.
/// </summary>
public sealed class ReassignCrabLotInspectionRequest
{
    /// <summary>
    /// Identifier of the replacement Staff member.
    /// </summary>
    [Required]
    public Guid? StaffUserId { get; init; }

    /// <summary>
    /// Optional updated inspection assignment instructions.
    /// </summary>
    [StringLength(1000)]
    public string? Notes { get; init; }

    /// <summary>
    /// Expected concurrency version of the existing assignment.
    /// </summary>
    [Required]
    [Range(typeof(long), "0", "9223372036854775807")]
    public long? ExpectedAssignmentVersion { get; init; }
}

/// <summary>
/// Submits a new inspection report revision for an assigned
/// whole-lot Staff inspection.
///
/// The inspector identity, revision number, declared quantities,
/// and submission timestamps are controlled by the server.
/// </summary>
public sealed class SubmitCrabLotInspectionReportRequest
{
    /// <summary>
    /// Actual total number of crabs observed,
    /// including dead-on-arrival crabs.
    /// </summary>
    [Required]
    [Range(1, int.MaxValue)]
    public int? ActualQuantity { get; init; }

    /// <summary>
    /// Actual dead-on-arrival quantity observed during inspection.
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
    /// Optional notes describing the observed lot condition.
    /// </summary>
    [StringLength(2000)]
    public string? ConditionNotes { get; init; }

    /// <summary>
    /// Optional rejection reason for a Bad inspection.
    /// </summary>
    [StringLength(2000)]
    public string? RejectionReason { get; init; }

    /// <summary>
    /// Optional inspection evidence URLs.
    /// Each URL must be validated and authorized by the server.
    /// </summary>
    public IReadOnlyList<string>? EvidenceUrls { get; init; }

    /// <summary>
    /// Expected concurrency version of the current assignment.
    /// </summary>
    [Required]
    [Range(typeof(long), "0", "9223372036854775807")]
    public long? ExpectedAssignmentVersion { get; init; }

    /// <summary>
    /// Identifier of the latest ChangesRequested report being corrected.
    ///
    /// Null is required for the first report submission.
    /// </summary>
    public Guid? PreviousReportId { get; init; }
}

/// <summary>
/// Reviews a submitted Staff inspection report.
///
/// The responsible Manager may accept or reject the report without
/// modifying its submitted inspection content. A rejected report closes
/// the Staff assignment; the Manager must inspect the lot directly.
/// </summary>
public sealed class ReviewCrabLotInspectionReportRequest
{
    /// <summary>
    /// Review action: Accept or RequestChanges (terminal rejection).
    /// </summary>
    [Required]
    [StringLength(32)]
    public string? Action { get; init; }

    /// <summary>
    /// Optional Manager review notes.
    /// </summary>
    [StringLength(2000)]
    public string? ReviewNotes { get; init; }

    /// <summary>
    /// Expected concurrency version of the submitted report.
    /// </summary>
    [Required]
    [Range(typeof(long), "0", "9223372036854775807")]
    public long? ExpectedReportVersion { get; init; }
}

/// <summary>
/// Represents the current inspection responsibility
/// for an entire inbound crab lot.
/// </summary>
public sealed record CrabLotInspectionAssignmentDto(
    Guid Id,
    Guid CrabLotId,
    Guid? FarmingAreaId,
    Guid ResponsibleManagerId,
    Guid InspectorUserId,
    string InspectionMode,
    string Status,
    DateTime AssignedAt,
    string? Notes,
    long ConcurrencyVersion,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

/// <summary>
/// Represents one immutable inspection report content revision
/// and its associated review metadata.
/// </summary>
public sealed record CrabLotInspectionReportDto(
    Guid Id,
    Guid InspectionAssignmentId,
    Guid InspectorUserId,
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
    string Status,
    DateTime InspectedAt,
    DateTime SubmittedAt,
    Guid? ReviewedByUserId,
    DateTime? ReviewedAt,
    string? ReviewNotes,
    long ConcurrencyVersion,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int? HealthyQuantity = null,
    int? WeakQuantity = null,
    int? InjuredQuantity = null,
    int? AcceptedQuantity = null);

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
    string CrabLotStatus,
    int? AcceptedQuantity = null);

/// <summary>
/// Represents the inspection workflow state of a crab lot.
///
/// Assignment and latest report are null when
/// inspection has not yet been assigned or performed.
///
/// Report history must be scoped to the authenticated caller.
/// </summary>
public sealed record CrabLotInspectionDetailDto(
    Guid CrabLotId,
    string LotCode,
    string CrabLotStatus,
    int DeclaredQuantity,
    int DeclaredDeadOnArrival,
    CrabLotInspectionAssignmentDto? Assignment,
    CrabLotInspectionReportDto? LatestReport,
    IReadOnlyList<CrabLotInspectionReportDto> Reports,
    long CrabLotConcurrencyVersion);

/// <summary>
/// Represents a scoped inspection task visible
/// to an authorized Manager or assigned Staff member.
///
/// This summary intentionally excludes detailed report history,
/// evidence URLs, and unrelated farming area operational data.
/// </summary>
public sealed record CrabLotInspectionTaskDto(
    Guid InspectionAssignmentId,
    Guid CrabLotId,
    string LotCode,
    string CrabLotStatus,
    Guid? FarmingAreaId,
    Guid ResponsibleManagerId,
    Guid InspectorUserId,
    string InspectionMode,
    string AssignmentStatus,
    DateTime AssignedAt,
    int DeclaredQuantity,
    int DeclaredDeadOnArrival,
    Guid? LatestReportId,
    int? LatestRevisionNumber,
    string? LatestReportStatus,
    long AssignmentConcurrencyVersion,
    long? LatestReportConcurrencyVersion,
    long CrabLotConcurrencyVersion);

public sealed record RejectedCrabLotInspectionDto(string LotCode, CrabLotInspectionReportDto Report);
