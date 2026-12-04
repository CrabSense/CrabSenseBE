
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Represents a persisted stocking summary generated from
/// canonical initial registration data.
///
/// Summary generation, submission, and Manager review are
/// separate business operations.
///
/// STEP 08 supports generation, Staff review, correction,
/// regeneration, and submission-readiness validation.
/// </summary>
public class CrabLotStockingSummary : BaseEntity
{
    /// <summary>
    /// Identifies the crab lot represented by this summary.
    /// </summary>
    public Guid CrabLotId { get; set; }

    /// <summary>
    /// Identifies the canonical stocking assignment.
    /// </summary>
    public Guid StockingAssignmentId { get; set; }

    /// <summary>
    /// Identifies the canonical stocking execution area.
    /// </summary>
    public Guid FarmingAreaId { get; set; }

    /// <summary>
    /// Identifies the Manager responsible for the
    /// canonical stocking assignment.
    /// </summary>
    public Guid ResponsibleManagerId { get; set; }

    /// <summary>
    /// Identifies the assigned Staff member who generated
    /// or most recently regenerated this summary.
    /// </summary>
    public Guid GeneratedByUserId { get; set; }

    /// <summary>
    /// UTC timestamp of the most recent successful
    /// summary generation.
    /// </summary>
    public DateTime GeneratedAt { get; set; }

    /// <summary>
    /// Business submission revision.
    ///
    /// Explicit regeneration during STEP 08 does not
    /// represent a new submission revision.
    /// </summary>
    public int Revision { get; set; } = 1;

    /// <summary>
    /// Summary-specific lifecycle status.
    /// Independent from crab lot and assignment statuses.
    /// </summary>
    public string Status { get; set; } =
        CrabLotStockingSummaryStatuses.Draft;

    /// <summary>
    /// Total number of canonically registered crabs.
    /// Independent from current lifecycle status.
    /// </summary>
    public int RegisteredCount { get; set; }

    /// <summary>
    /// Number of distinct original stocking boxes.
    /// Independent from current box occupancy.
    /// </summary>
    public int BoxCount { get; set; }

    /// <summary>
    /// Sum of validated initial registration weights.
    /// Expressed in grams.
    /// </summary>
    public decimal TotalInitialWeightGram { get; set; }

    /// <summary>
    /// Server-generated canonical stocking summary snapshot.
    /// </summary>
    public string SnapshotJson { get; set; } = "{}";

    /// <summary>
    /// Deterministic SHA-256 fingerprint of the canonical
    /// source data represented by SnapshotJson.
    /// </summary>
    public string SourceFingerprint { get; set; } =
        string.Empty;

    /// <summary>
    /// Optional Staff notes associated with the summary.
    /// </summary>
    public string? Notes { get; set; }

    /// <summary>
    /// UTC timestamp indicating that an effective canonical
    /// source correction invalidated this summary.
    ///
    /// Explicit successful regeneration clears this value.
    /// </summary>
    public DateTime? InvalidatedAt { get; set; }

    /// <summary>
    /// Application-managed optimistic concurrency version.
    ///
    /// Independent from business revision and source
    /// fingerprint.
    /// </summary>
    public long ConcurrencyVersion { get; set; }

    /// <summary>
    /// Identifies the Staff member who submitted the summary.
    ///
    /// Remains null until the STEP 09 submission operation.
    /// </summary>
    public Guid? SubmittedByUserId { get; set; }

    /// <summary>
    /// UTC submission timestamp.
    ///
    /// Remains null during STEP 08.
    /// </summary>
    public DateTime? SubmittedAt { get; set; }

    /// <summary>
    /// Identifies the Manager who reviewed the submission.
    /// Reserved for STEP 09.
    /// </summary>
    public Guid? ReviewedByUserId { get; set; }

    /// <summary>
    /// UTC Manager review timestamp.
    /// Reserved for STEP 09.
    /// </summary>
    public DateTime? ReviewedAt { get; set; }

    /// <summary>
    /// Manager review notes.
    /// Reserved for STEP 09.
    /// </summary>
    public string? ReviewNotes { get; set; }

    // Navigation properties.

    public CrabLot? CrabLot { get; set; }

    public CrabLotStockingAssignment? StockingAssignment { get; set; }

    public FarmingArea? FarmingArea { get; set; }

    public AppUser? ResponsibleManager { get; set; }

    public AppUser? GeneratedByUser { get; set; }

    public AppUser? SubmittedByUser { get; set; }

    public AppUser? ReviewedByUser { get; set; }
}
