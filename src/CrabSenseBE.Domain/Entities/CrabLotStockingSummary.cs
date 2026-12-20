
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

    public const int MaxReviewNotesLength = 2000;

    /// <summary>
    /// Ensures that the summary is a mutable working draft.
    /// Invalidated drafts remain eligible for regeneration.
    /// </summary>
    public void EnsureWorkingDraft()
    {
        if (!string.Equals(
                Status,
                CrabLotStockingSummaryStatuses.Draft,
                StringComparison.Ordinal) ||
            SubmittedByUserId.HasValue ||
            SubmittedAt.HasValue ||
            ReviewedByUserId.HasValue ||
            ReviewedAt.HasValue ||
            ReviewNotes is not null ||
            Revision <= 0 ||
            ConcurrencyVersion < 0L)
        {
            throw new InvalidOperationException(
                "Only a canonical working draft may be modified.");
        }
    }

    /// <summary>
    /// Submits an already canonically validated working draft.
    /// The caller must establish persisted authorization,
    /// expected versions, and complete snapshot validity.
    /// </summary>
    public void Submit(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        Guid staffUserId,
        DateTime submittedAt, int? lotTargetQuantity = null)
    {
        EnsureCanonicalLifecycleIdentity(
            lot,
            assignment);

        EnsureWorkingDraft();

        if (assignment.Status !=
                CrabLotStockingAssignmentStatus.InProgress ||
            !string.Equals(
                lot.Status,
                CrabLotStatuses.Allocating,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Summary submission requires active stocking.");
        }

        if (staffUserId == Guid.Empty ||
            staffUserId != assignment.AssignedStaffUserId ||
            staffUserId != GeneratedByUserId)
        {
            throw new InvalidOperationException(
                "Only the assigned Staff may submit " +
                "the canonical stocking summary.");
        }

        if (InvalidatedAt.HasValue)
        {
            throw new InvalidOperationException(
                "An invalidated summary must be regenerated " +
                "before submission.");
        }

        if ((lotTargetQuantity ?? assignment.TargetQuantity) < assignment.TargetQuantity ||
            RegisteredCount != (lotTargetQuantity ?? assignment.TargetQuantity))
        {
            throw new InvalidOperationException(
                "Summary submission requires the complete " +
                "canonical registration target.");
        }

        if (!IsValidLifecycleTimestamp(GeneratedAt) ||
            GeneratedAt < CreatedAt ||
            GeneratedAt < lot.StockedAt!.Value)
        {
            throw new InvalidOperationException(
                "The summary generation timestamp is invalid.");
        }

        ValidateLifecycleTimestamp(
            submittedAt,
            assignment);

        if (submittedAt < GeneratedAt)
        {
            throw new InvalidOperationException(
                "Submission cannot precede summary generation.");
        }

        var nextVersion = GetNextLifecycleVersion();

        Status = CrabLotStockingSummaryStatuses.Submitted;

        SubmittedByUserId = staffUserId;

        SubmittedAt = submittedAt;

        UpdatedAt = submittedAt;

        ConcurrencyVersion = nextVersion;
    }

    /// <summary>
    /// Approves a submitted summary after the caller
    /// has revalidated its complete canonical integrity.
    /// </summary>
    public void Approve(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        Guid managerUserId,
        DateTime reviewedAt,
        string? reviewNotes, int? lotTargetQuantity = null)
    {
        EnsureCanonicalLifecycleIdentity(
            lot,
            assignment);

        EnsureSubmittedReviewState(
            lot,
            assignment,
            managerUserId,
            reviewedAt);

        if (InvalidatedAt.HasValue ||
            (lotTargetQuantity ?? assignment.TargetQuantity) < assignment.TargetQuantity ||
            RegisteredCount != (lotTargetQuantity ?? assignment.TargetQuantity))
        {
            throw new InvalidOperationException(
                "An invalidated or incomplete summary " +
                "cannot be approved.");
        }

        ApplyReview(
            managerUserId,
            reviewedAt,
            reviewNotes,
            CrabLotStockingSummaryStatuses.Approved);
    }

    /// <summary>
    /// Rejects a submitted summary without requiring its
    /// snapshot or canonical source fingerprint to be valid.
    /// The original submitted payload remains unchanged.
    /// </summary>
    public void Reject(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        Guid managerUserId,
        DateTime reviewedAt,
        string rejectionReason)
    {
        EnsureCanonicalLifecycleIdentity(
            lot,
            assignment);

        EnsureSubmittedReviewState(
            lot,
            assignment,
            managerUserId,
            reviewedAt);

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            throw new ArgumentException(
                "A rejection reason is required.",
                nameof(rejectionReason));
        }

        ApplyReview(
            managerUserId,
            reviewedAt,
            rejectionReason,
            CrabLotStockingSummaryStatuses.Rejected);
    }

    private void EnsureCanonicalLifecycleIdentity(
        CrabLot lot,
        CrabLotStockingAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);

        if (Id == Guid.Empty ||
            lot.Id == Guid.Empty ||
            assignment.Id == Guid.Empty ||
            CrabLotId != lot.Id ||
            assignment.CrabLotId != lot.Id ||
            StockingAssignmentId != assignment.Id ||
            FarmingAreaId == Guid.Empty ||
            FarmingAreaId != assignment.FarmingAreaId ||
            ResponsibleManagerId == Guid.Empty ||
            ResponsibleManagerId != assignment.AssignedByUserId ||
            assignment.InspectionReportId == Guid.Empty ||
            assignment.AssignedStaffUserId == Guid.Empty ||
            assignment.AssignedStaffUserId == ResponsibleManagerId ||
            assignment.TargetQuantity <= 0 ||
            assignment.ConcurrencyVersion < 0L ||
            Revision <= 0 ||
            ConcurrencyVersion < 0L)
        {
            throw new InvalidOperationException(
                "The stocking summary contains " +
                "inconsistent canonical identity.");
        }

        if (lot.ClosedAt.HasValue ||
            lot.StockedAt is not DateTime stockedAt ||
            assignment.StartedAt is not DateTime startedAt ||
            !IsValidLifecycleTimestamp(stockedAt) ||
            !IsValidLifecycleTimestamp(startedAt) ||
            startedAt < stockedAt ||
            !IsValidLifecycleTimestamp(CreatedAt) ||
            CreatedAt < startedAt)
        {
            throw new InvalidOperationException(
                "The stocking summary contains " +
                "inconsistent workflow timestamps.");
        }
    }

    private void EnsureSubmittedReviewState(
        CrabLot lot,
        CrabLotStockingAssignment assignment,
        Guid managerUserId,
        DateTime reviewedAt)
    {
        if (!string.Equals(
                Status,
                CrabLotStockingSummaryStatuses.Submitted,
                StringComparison.Ordinal) ||
            !string.Equals(
                lot.Status,
                CrabLotStatuses.PendingApproval,
                StringComparison.Ordinal) ||
            assignment.Status !=
                CrabLotStockingAssignmentStatus.SummarySubmitted)
        {
            throw new InvalidOperationException(
                "Review requires a pending submitted summary.");
        }

        if (managerUserId == Guid.Empty ||
            managerUserId != ResponsibleManagerId ||
            managerUserId != assignment.AssignedByUserId)
        {
            throw new InvalidOperationException(
                "Only the responsible Manager may review " +
                "the stocking summary.");
        }

        if (SubmittedByUserId !=
                assignment.AssignedStaffUserId ||
            SubmittedAt is not DateTime submittedAt ||
            !IsValidLifecycleTimestamp(submittedAt) ||
            submittedAt < CreatedAt ||
            ReviewedByUserId.HasValue ||
            ReviewedAt.HasValue ||
            ReviewNotes is not null)
        {
            throw new InvalidOperationException(
                "The submitted summary contains " +
                "inconsistent review metadata.");
        }

        ValidateLifecycleTimestamp(
            reviewedAt,
            assignment);

        if (reviewedAt < submittedAt)
        {
            throw new InvalidOperationException(
                "Review cannot precede summary submission.");
        }
    }

    private void ApplyReview(
        Guid managerUserId,
        DateTime reviewedAt,
        string? reviewNotes,
        string nextStatus)
    {
        if (reviewNotes is { Length: > MaxReviewNotesLength })
        {
            throw new ArgumentException(
                $"Review notes must not exceed " +
                $"{MaxReviewNotesLength} characters.",
                nameof(reviewNotes));
        }

        var normalizedNotes =
            string.IsNullOrWhiteSpace(reviewNotes)
                ? null
                : reviewNotes.Trim();

        if (!CrabLotStockingSummaryStatuses.CanTransition(
                Status,
                nextStatus))
        {
            throw new InvalidOperationException(
                "The stocking summary transition is invalid.");
        }

        var nextVersion = GetNextLifecycleVersion();

        Status = nextStatus;

        ReviewedByUserId = managerUserId;

        ReviewedAt = reviewedAt;

        ReviewNotes = normalizedNotes;

        UpdatedAt = reviewedAt;

        ConcurrencyVersion = nextVersion;
    }

    private void ValidateLifecycleTimestamp(
        DateTime timestamp,
        CrabLotStockingAssignment assignment)
    {
        if (!IsValidLifecycleTimestamp(timestamp))
        {
            throw new ArgumentException(
                "A valid UTC timestamp is required.",
                nameof(timestamp));
        }

        if (timestamp < CreatedAt ||
            (UpdatedAt.HasValue &&
             (!IsValidLifecycleTimestamp(UpdatedAt.Value) ||
              timestamp < UpdatedAt.Value)) ||
            (assignment.UpdatedAt.HasValue &&
             (!IsValidLifecycleTimestamp(
                  assignment.UpdatedAt.Value) ||
              timestamp < assignment.UpdatedAt.Value)))
        {
            throw new InvalidOperationException(
                "The operation cannot precede the current " +
                "stocking workflow state.");
        }
    }

    private long GetNextLifecycleVersion()
    {
        if (ConcurrencyVersion < 0L ||
            ConcurrencyVersion == long.MaxValue)
        {
            throw new InvalidOperationException(
                "The stocking summary concurrency version " +
                "cannot be advanced.");
        }

        return checked(ConcurrencyVersion + 1L);
    }

    private static bool IsValidLifecycleTimestamp(
        DateTime value) =>
        value != default &&
        value.Kind == DateTimeKind.Utc;
}
