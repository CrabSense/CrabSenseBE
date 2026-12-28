
using System.Text.Json;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Rules;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Represents an immutable inspection content revision
/// for an inbound crab lot.
///
/// Direct Manager inspection creates an immediately accepted report.
/// Delegated Staff inspection creates a submitted report that requires
/// review by the responsible Manager.
///
/// Report content is immutable after submission.
/// Review operations may only modify review metadata,
/// lifecycle status, and concurrency information.
///
/// Corrections must be submitted as new report revisions.
/// </summary>
public class CrabLotInspectionReport : BaseEntity
{
    private CrabLotInspectionReport()
    {
    }

    public const int MaxConditionNotesLength = 2000;

    public const int MaxRejectionReasonLength = 2000;

    public const int MaxReviewNotesLength = 2000;

    /// <summary>
    /// Identifies the inspection assignment associated with this report.
    /// </summary>
    public Guid InspectionAssignmentId { get; private set; }

    /// <summary>
    /// Identifies the user who performed and submitted this
    /// inspection report revision.
    ///
    /// This identity is immutable and must not change when
    /// the inspection assignment is reassigned to another Staff member.
    /// </summary>
    public Guid InspectorUserId { get; private set; }

    /// <summary>
    /// Represents the immutable report revision within its
    /// inspection assignment.
    ///
    /// The first report starts with revision one.
    /// A corrected Staff report must use the next sequential
    /// revision after a ChangesRequested report.
    ///
    /// Previous revisions must remain available for audit purposes.
    /// </summary>
    public int RevisionNumber { get; private set; }

    /// <summary>
    /// Immutable snapshot of the declared quantity
    /// at the time of inspection.
    /// </summary>
    public int DeclaredQuantity { get; private set; }

    /// <summary>
    /// Immutable snapshot of the declared dead-on-arrival quantity
    /// at the time of inspection.
    /// </summary>
    public int DeclaredDeadOnArrival { get; private set; }

    /// <summary>
    /// Actual total quantity observed during inspection,
    /// including dead-on-arrival crabs.
    /// </summary>
    public int ActualQuantity { get; private set; }

    /// <summary>
    /// Actual dead-on-arrival quantity observed during inspection.
    /// </summary>
    public int ActualDeadOnArrival { get; private set; }

    /// <summary>
    /// Optional condition notes represented by an empty string
    /// when no notes are provided.
    /// </summary>
    public string ConditionNotes { get; private set; } = string.Empty;

    /// <summary>
    /// Actual quality assessment of the inspected crab lot.
    /// </summary>
    public CrabLotInspectionResult Result { get; private set; }

    /// <summary>
    /// Optional explanation for a rejected crab lot.
    /// </summary>
    public string? RejectionReason { get; private set; }

    /// <summary>
    /// Serialized collection of authorized inspection evidence URLs.
    /// </summary>
    public string EvidenceUrlsJson { get; private set; } = "[]";

    /// <summary>
    /// Represents the report review lifecycle status.
    /// </summary>
    public CrabLotInspectionReportStatus Status { get; private set; }

    /// <summary>
    /// UTC timestamp at which the inspection was recorded.
    /// </summary>
    public DateTime InspectedAt { get; private set; }

    /// <summary>
    /// UTC timestamp at which the inspection report was submitted.
    /// </summary>
    public DateTime SubmittedAt { get; private set; }

    /// <summary>
    /// Identifies the Manager who accepted or reviewed the report.
    /// </summary>
    public Guid? ReviewedByUserId { get; private set; }

    /// <summary>
    /// UTC timestamp at which the report was reviewed.
    /// </summary>
    public DateTime? ReviewedAt { get; private set; }

    /// <summary>
    /// Optional notes recorded during report review.
    /// </summary>
    public string? ReviewNotes { get; private set; }

    /// <summary>
    /// Application-managed optimistic concurrency version.
    /// </summary>
    public long ConcurrencyVersion { get; private set; }

    /// <summary>
    /// Calculates the actual number of live crabs observed
    /// during the inspection.
    ///
    /// This value is derived and must not be persisted
    /// as a separate database column.
    /// </summary>
    public int ActualLiveQuantity =>
        ActualQuantity - ActualDeadOnArrival;

    public int? HealthyQuantity { get; private set; }
    public int? WeakQuantity { get; private set; }
    public int? InjuredQuantity { get; private set; }
    public int? AcceptedQuantity { get; private set; }

    public int StockingQuantity => AcceptedQuantity ??
        (Result == CrabLotInspectionResult.Good ? ActualLiveQuantity : 0);

    // Navigation properties.

    public CrabLotInspectionAssignment? InspectionAssignment
    {
        get;
        private set;
    }

    public AppUser? InspectorUser { get; private set; }

    public AppUser? ReviewedByUser { get; private set; }

    /// <summary>
    /// Creates an immediately accepted report for a direct
    /// Farm Manager inspection.
    ///
    /// The caller must validate actor authorization, full lot area scope,
    /// assignment uniqueness, evidence ownership, and the absence of
    /// conflicting legacy registration activity.
    ///
    /// The accepted report, completed inspection assignment,
    /// and crab lot workflow transition must be persisted
    /// within the same transaction.
    /// </summary>
    public static CrabLotInspectionReport CreateAcceptedSelfInspection(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        int actualQuantity,
        int actualDeadOnArrival,
        CrabLotInspectionResult result,
        DateTime inspectedAt,
        string? conditionNotes = null,
        string? rejectionReason = null,
        IReadOnlyCollection<string>? authorizedEvidenceUrls = null,
        CrabLotInspectionReport? previousRejectedStaffReport = null,
        int? healthyQuantity = null,
        int? weakQuantity = null,
        int? injuredQuantity = null,
        int? acceptedQuantity = null)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);

        ValidateAssignment(
            lot,
            assignment,
            inspectedAt);

        if (previousRejectedStaffReport is not null &&
            (previousRejectedStaffReport.InspectionAssignmentId != assignment.Id ||
             previousRejectedStaffReport.Status != CrabLotInspectionReportStatus.ChangesRequested ||
             !previousRejectedStaffReport.ReviewedAt.HasValue ||
             previousRejectedStaffReport.ReviewedByUserId != assignment.AssignedByUserId ||
             inspectedAt < previousRejectedStaffReport.ReviewedAt.Value))
        {
            throw new InvalidOperationException(
                "A Manager takeover requires the latest rejected Staff report.");
        }

        ValidateLotEligibility(lot, result);

        ValidateDeclaredQuantities(
            lot.Quantity,
            lot.DeadOnArrival);

        ValidateActualQuantities(
            actualQuantity,
            actualDeadOnArrival,
            result);

        var normalizedConditionNotes =
            NormalizeOptionalText(
                conditionNotes,
                MaxConditionNotesLength,
                nameof(conditionNotes))
            ?? string.Empty;

        var normalizedRejectionReason =
            NormalizeOptionalText(
                rejectionReason,
                MaxRejectionReasonLength,
                nameof(rejectionReason));

        if (result == CrabLotInspectionResult.Good &&
            normalizedRejectionReason is not null)
        {
            throw new ArgumentException(
                "A Good inspection cannot contain a rejection reason.",
                nameof(rejectionReason));
        }

        var evidenceUrlsJson =
            SerializeEvidenceUrls(authorizedEvidenceUrls);

        return new CrabLotInspectionReport
        {
            Id = Guid.NewGuid(),

            InspectionAssignmentId = assignment.Id,
            InspectionAssignment = assignment,

            InspectorUserId = assignment.InspectorUserId,

            RevisionNumber = previousRejectedStaffReport is null
                ? 1
                : checked(previousRejectedStaffReport.RevisionNumber + 1),

            // Preserve declared inbound data as an immutable snapshot.
            DeclaredQuantity = lot.Quantity,
            DeclaredDeadOnArrival = lot.DeadOnArrival,

            // Actual inspection data remains independent
            // from the original declared values.
            ActualQuantity = actualQuantity,
            ActualDeadOnArrival = actualDeadOnArrival,

            ConditionNotes = normalizedConditionNotes,
            Result = result,
            RejectionReason = normalizedRejectionReason,
            EvidenceUrlsJson = evidenceUrlsJson,

            Status = CrabLotInspectionReportStatus.Accepted,

            InspectedAt = inspectedAt,
            SubmittedAt = inspectedAt,

            HealthyQuantity = healthyQuantity,
            WeakQuantity = weakQuantity,
            InjuredQuantity = injuredQuantity,
            AcceptedQuantity = acceptedQuantity,

            // Direct Manager inspection is accepted immediately.
            // No separate review operation is required.
            ReviewedByUserId = assignment.AssignedByUserId,
            ReviewedAt = inspectedAt,

            ReviewNotes = null,

            ConcurrencyVersion = 0L,
            CreatedAt = inspectedAt
        };
    }

    /// <summary>
    /// Creates a submitted report for a delegated Staff inspection.
    ///
    /// The caller must validate current Staff authorization,
    /// assignment ownership, responsible Manager eligibility,
    /// evidence access, and the actual latest persisted report.
    ///
    /// The first report starts at revision one.
    /// Subsequent reports require the latest revision to have
    /// ChangesRequested status.
    ///
    /// Submission must not complete the inspection assignment
    /// or change the crab lot workflow status.
    /// </summary>
    public static CrabLotInspectionReport CreateSubmittedStaffInspection(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        Guid inspectorUserId,
        int actualQuantity,
        int actualDeadOnArrival,
        CrabLotInspectionResult result,
        DateTime submittedAt,
        CrabLotInspectionReport? latestReport = null,
        string? conditionNotes = null,
        string? rejectionReason = null,
        IReadOnlyCollection<string>? authorizedEvidenceUrls = null)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);

        ValidateStaffSubmissionContext(
            lot,
            assignment,
            inspectorUserId,
            submittedAt);

        ValidateLotEligibility(
            lot,
            result);

        ValidateDeclaredQuantities(
            lot.Quantity,
            lot.DeadOnArrival);

        ValidateActualQuantities(
            actualQuantity,
            actualDeadOnArrival,
            result);

        var revisionNumber = ResolveNextRevisionNumber(
            lot,
            assignment,
            latestReport,
            submittedAt);

        var normalizedConditionNotes =
            NormalizeOptionalText(
                conditionNotes,
                MaxConditionNotesLength,
                nameof(conditionNotes))
            ?? string.Empty;

        var normalizedRejectionReason =
            NormalizeOptionalText(
                rejectionReason,
                MaxRejectionReasonLength,
                nameof(rejectionReason));

        if (result == CrabLotInspectionResult.Good &&
            normalizedRejectionReason is not null)
        {
            throw new ArgumentException(
                "A Good inspection cannot contain a rejection reason.",
                nameof(rejectionReason));
        }

        var evidenceUrlsJson =
            SerializeEvidenceUrls(authorizedEvidenceUrls);

        return new CrabLotInspectionReport
        {
            Id = Guid.NewGuid(),

            InspectionAssignmentId = assignment.Id,
            InspectionAssignment = assignment,

            InspectorUserId = inspectorUserId,

            RevisionNumber = revisionNumber,

            // Preserve the original declared inbound data.
            DeclaredQuantity = latestReport?.DeclaredQuantity
                ?? lot.Quantity,

            DeclaredDeadOnArrival = latestReport?.DeclaredDeadOnArrival
                ?? lot.DeadOnArrival,

            // Each revision records its own actual inspection data.
            ActualQuantity = actualQuantity,
            ActualDeadOnArrival = actualDeadOnArrival,

            Result = result,
            ConditionNotes = normalizedConditionNotes,
            RejectionReason = normalizedRejectionReason,
            EvidenceUrlsJson = evidenceUrlsJson,

            Status = CrabLotInspectionReportStatus.Submitted,

            InspectedAt = submittedAt,
            SubmittedAt = submittedAt,

            ReviewedByUserId = null,
            ReviewedAt = null,
            ReviewNotes = null,

            ConcurrencyVersion = 0L,
            CreatedAt = submittedAt
        };
    }

    /// <summary>
    /// Requests corrections to a submitted Staff inspection report.
    ///
    /// The responsible Manager may update review metadata,
    /// but must not modify the submitted inspection content.
    ///
    /// The existing report revision becomes historical.
    /// Corrected inspection content must be submitted as a new revision.
    /// </summary>
    public void RequestChanges(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        Guid responsibleManagerUserId,
        DateTime reviewedAt,
        string? reviewNotes = null)
    {
        ValidateStaffReviewContext(
            lot,
            assignment,
            responsibleManagerUserId,
            reviewedAt);

        var normalizedReviewNotes =
            NormalizeOptionalText(
                reviewNotes,
                MaxReviewNotesLength,
                nameof(reviewNotes));

        ApplyReview(
            CrabLotInspectionReportStatus.ChangesRequested,
            responsibleManagerUserId,
            reviewedAt,
            normalizedReviewNotes);
    }

    /// <summary>
    /// Accepts a submitted Staff inspection report.
    ///
    /// Only the responsible Manager may accept the report,
    /// subject to current authorization.
    ///
    /// The report content remains immutable.
    ///
    /// Report acceptance, assignment completion, and the
    /// corresponding crab lot workflow transition must be
    /// persisted atomically by the application service.
    /// </summary>
    public void Accept(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        Guid responsibleManagerUserId,
        DateTime reviewedAt,
        string? reviewNotes = null)
    {
        ValidateStaffReviewContext(
            lot,
            assignment,
            responsibleManagerUserId,
            reviewedAt);

        var normalizedReviewNotes =
            NormalizeOptionalText(
                reviewNotes,
                MaxReviewNotesLength,
                nameof(reviewNotes));

        ApplyReview(
            CrabLotInspectionReportStatus.Accepted,
            responsibleManagerUserId,
            reviewedAt,
            normalizedReviewNotes);
    }

    private static void ValidateStaffSubmissionContext(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        Guid inspectorUserId,
        DateTime submittedAt)
    {
        ValidateActiveStaffAssignment(
            lot,
            assignment);

        if (inspectorUserId == Guid.Empty)
        {
            throw new ArgumentException(
                "Inspector user identifier is required.",
                nameof(inspectorUserId));
        }

        if (inspectorUserId != assignment.InspectorUserId)
        {
            throw new InvalidOperationException(
                "Only the currently assigned Staff may submit an inspection report.");
        }

        ValidateStaffReportTimestamp(
            submittedAt,
            nameof(submittedAt));

        if (submittedAt < assignment.AssignedAt)
        {
            throw new InvalidOperationException(
                "Report submission cannot precede the current assignment timestamp.");
        }
    }

    private static int ResolveNextRevisionNumber(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        CrabLotInspectionReport? latestReport,
        DateTime submittedAt)
    {
        if (latestReport is null)
        {
            return 1;
        }

        if (latestReport.Id == Guid.Empty ||
            latestReport.InspectionAssignmentId != assignment.Id)
        {
            throw new InvalidOperationException(
                "The latest report does not belong to this inspection assignment.");
        }

        if (latestReport.RevisionNumber < 1)
        {
            throw new InvalidOperationException(
                "The latest report has an invalid revision number.");
        }

        if (latestReport.Status !=
            CrabLotInspectionReportStatus.ChangesRequested)
        {
            throw new InvalidOperationException(
                "A new report revision is only allowed after changes have been requested.");
        }

        if (latestReport.ReviewedByUserId !=
            assignment.AssignedByUserId)
        {
            throw new InvalidOperationException(
                "The previous correction request must belong to the responsible Manager.");
        }

        if (!latestReport.ReviewedAt.HasValue)
        {
            throw new InvalidOperationException(
                "The previous report is missing its correction request timestamp.");
        }

        if (latestReport.SubmittedAt == default ||
            latestReport.SubmittedAt.Kind != DateTimeKind.Utc ||
            latestReport.ReviewedAt.Value.Kind != DateTimeKind.Utc ||
            latestReport.ReviewedAt.Value < latestReport.SubmittedAt)
        {
            throw new InvalidOperationException(
                "The previous report has invalid review timestamps.");
        }

        if (submittedAt < latestReport.ReviewedAt.Value)
        {
            throw new InvalidOperationException(
                "A corrected report cannot be submitted before the correction request.");
        }

        ValidateDeclaredQuantities(
            latestReport.DeclaredQuantity,
            latestReport.DeclaredDeadOnArrival);

        if (latestReport.DeclaredQuantity != lot.Quantity ||
            latestReport.DeclaredDeadOnArrival != lot.DeadOnArrival)
        {
            throw new InvalidOperationException(
                "The declared inbound quantities have changed after inspection started.");
        }

        return checked(latestReport.RevisionNumber + 1);
    }

    private void ValidateStaffReviewContext(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        Guid responsibleManagerUserId,
        DateTime reviewedAt)
    {
        ArgumentNullException.ThrowIfNull(lot);
        ArgumentNullException.ThrowIfNull(assignment);

        ValidateActiveStaffAssignment(
            lot,
            assignment);

        if (responsibleManagerUserId == Guid.Empty)
        {
            throw new ArgumentException(
                "Responsible Manager identifier is required.",
                nameof(responsibleManagerUserId));
        }

        if (responsibleManagerUserId != assignment.AssignedByUserId)
        {
            throw new InvalidOperationException(
                "Only the responsible Manager may review this inspection report.");
        }

        if (Id == Guid.Empty ||
            InspectionAssignmentId != assignment.Id)
        {
            throw new InvalidOperationException(
                "The report does not belong to this inspection assignment.");
        }

        if (InspectorUserId == Guid.Empty ||
            InspectorUserId != assignment.InspectorUserId)
        {
            throw new InvalidOperationException(
                "The submitted report does not belong to the current inspection assignment.");
        }

        if (Status != CrabLotInspectionReportStatus.Submitted)
        {
            throw new InvalidOperationException(
                "Only submitted inspection reports may be reviewed.");
        }

        if (ReviewedByUserId.HasValue ||
            ReviewedAt.HasValue ||
            ReviewNotes is not null)
        {
            throw new InvalidOperationException(
                "A submitted report must not contain previous review metadata.");
        }

        if (RevisionNumber < 1 ||
            ConcurrencyVersion < 0L)
        {
            throw new InvalidOperationException(
                "The report has invalid revision or concurrency information.");
        }

        ValidateStaffReportTimestamp(
            reviewedAt,
            nameof(reviewedAt));

        if (InspectedAt == default ||
            InspectedAt.Kind != DateTimeKind.Utc ||
            SubmittedAt == default ||
            SubmittedAt.Kind != DateTimeKind.Utc ||
            InspectedAt < assignment.AssignedAt ||
            SubmittedAt < InspectedAt ||
            reviewedAt < SubmittedAt)
        {
            throw new InvalidOperationException(
                "The inspection report contains invalid lifecycle timestamps.");
        }

        ValidateLotEligibility(
            lot,
            Result);

        ValidateDeclaredQuantities(
            DeclaredQuantity,
            DeclaredDeadOnArrival);

        if (DeclaredQuantity != lot.Quantity ||
            DeclaredDeadOnArrival != lot.DeadOnArrival)
        {
            throw new InvalidOperationException(
                "The declared inbound quantities have changed after inspection started.");
        }

        ValidateActualQuantities(
            ActualQuantity,
            ActualDeadOnArrival,
            Result);

        if (Result == CrabLotInspectionResult.Good &&
            RejectionReason is not null)
        {
            throw new InvalidOperationException(
                "A Good inspection cannot contain a rejection reason.");
        }
    }

    private void ApplyReview(
        CrabLotInspectionReportStatus nextStatus,
        Guid responsibleManagerUserId,
        DateTime reviewedAt,
        string? normalizedReviewNotes)
    {
        if (nextStatus !=
                CrabLotInspectionReportStatus.Accepted &&
            nextStatus !=
                CrabLotInspectionReportStatus.ChangesRequested)
        {
            throw new ArgumentOutOfRangeException(
                nameof(nextStatus),
                nextStatus,
                "Unsupported inspection review status.");
        }

        var nextVersion =
            checked(ConcurrencyVersion + 1L);

        Status = nextStatus;

        ReviewedByUserId = responsibleManagerUserId;
        ReviewedAt = reviewedAt;
        ReviewNotes = normalizedReviewNotes;

        UpdatedAt = reviewedAt;
        ConcurrencyVersion = nextVersion;
    }

    private static void ValidateActiveStaffAssignment(
        CrabLot lot,
        CrabLotInspectionAssignment assignment)
    {
        if (lot.Id == Guid.Empty ||
            assignment.Id == Guid.Empty)
        {
            throw new InvalidOperationException(
                "The crab lot and inspection assignment must have valid identifiers.");
        }

        if (assignment.CrabLotId != lot.Id)
        {
            throw new InvalidOperationException(
                "The inspection assignment does not belong to the crab lot.");
        }

        if (assignment.InspectionMode !=
            CrabLotInspectionMode.StaffInspection)
        {
            throw new InvalidOperationException(
                "This operation requires StaffInspection mode.");
        }

        if (assignment.Status !=
            CrabLotInspectionAssignmentStatus.Assigned)
        {
            throw new InvalidOperationException(
                "This operation requires an active Staff inspection assignment.");
        }

        if (assignment.AssignedByUserId == Guid.Empty ||
            assignment.InspectorUserId == Guid.Empty ||
            assignment.AssignedByUserId == assignment.InspectorUserId)
        {
            throw new InvalidOperationException(
                "The Staff inspection assignment has invalid participant identities.");
        }

        if (!assignment.FarmingAreaId.HasValue ||
            assignment.FarmingAreaId.Value == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Staff inspection requires a valid assigned farming area.");
        }

        if (assignment.AssignedAt == default ||
            assignment.AssignedAt.Kind != DateTimeKind.Utc ||
            assignment.ConcurrencyVersion < 0L)
        {
            throw new InvalidOperationException(
                "The Staff inspection assignment has invalid lifecycle information.");
        }
    }

    private static void ValidateStaffReportTimestamp(
        DateTime value,
        string parameterName)
    {
        if (value == default ||
            value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "A valid UTC timestamp is required.",
                parameterName);
        }
    }

    private static void ValidateAssignment(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        DateTime inspectedAt)
    {
        if (lot.Id == Guid.Empty)
        {
            throw new ArgumentException(
                "Crab lot identifier is required.",
                nameof(lot));
        }

        if (assignment.Id == Guid.Empty)
        {
            throw new ArgumentException(
                "Inspection assignment identifier is required.",
                nameof(assignment));
        }

        if (assignment.CrabLotId != lot.Id)
        {
            throw new InvalidOperationException(
                "The inspection assignment does not belong to the crab lot.");
        }

        if (assignment.InspectionMode !=
            CrabLotInspectionMode.SelfInspection)
        {
            throw new InvalidOperationException(
                "Direct Manager inspection requires SelfInspection mode.");
        }

        if (assignment.Status !=
            CrabLotInspectionAssignmentStatus.Completed)
        {
            throw new InvalidOperationException(
                "Direct Manager inspection requires a completed assignment.");
        }

        if (assignment.FarmingAreaId.HasValue)
        {
            throw new InvalidOperationException(
                "Direct Manager inspection must apply to the entire crab lot.");
        }

        if (assignment.InspectorUserId == Guid.Empty ||
            assignment.AssignedByUserId == Guid.Empty ||
            assignment.InspectorUserId != assignment.AssignedByUserId)
        {
            throw new InvalidOperationException(
                "Direct Manager inspection requires matching Manager and inspector identities.");
        }

        if (inspectedAt == default ||
            inspectedAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Inspection timestamp must be a valid UTC timestamp.",
                nameof(inspectedAt));
        }

        if (assignment.AssignedAt != inspectedAt)
        {
            throw new InvalidOperationException(
                "Direct inspection assignment and report must use the same operation timestamp.");
        }
    }


    private static void ValidateLotEligibility(
        CrabLot lot,
        CrabLotInspectionResult result)
    {
        var nextStatus = result switch
        {
            CrabLotInspectionResult.Good =>
                CrabLotStatuses.PendingStocking,

            CrabLotInspectionResult.Bad =>
                CrabLotStatuses.Cancelled,

            _ => throw new ArgumentOutOfRangeException(
                nameof(result),
                result,
                "Unsupported inspection result.")
        };

        // Direct inspection is only allowed for pending lots.
        if (!CrabLotStatuses.IsInspectionOpen(lot.Status))
        {
            throw new InvalidOperationException(
                "Only a pending crab lot can be inspected.");
        }

        if (lot.ClosedAt.HasValue)
        {
            throw new InvalidOperationException(
                "A closed crab lot cannot be inspected.");
        }

        if (lot.StockedAt.HasValue)
        {
            throw new InvalidOperationException(
                "A crab lot that has started stocking cannot be inspected.");
        }

        // Reuse the canonical WF-01 transition rules.
        if (!CrabLotWorkflowRules.CanTransition(
                lot,
                nextStatus))
        {
            throw new InvalidOperationException(
                "The crab lot is not eligible for direct inspection.");
        }
    }


    private static void ValidateDeclaredQuantities(
        int declaredQuantity,
        int declaredDeadOnArrival)
    {
        if (declaredQuantity <= 0)
        {
            throw new InvalidOperationException(
                "Declared quantity must be greater than zero.");
        }

        if (declaredDeadOnArrival < 0 ||
            declaredDeadOnArrival > declaredQuantity)
        {
            throw new InvalidOperationException(
                "Declared dead-on-arrival quantity is invalid.");
        }
    }

    private static void ValidateActualQuantities(
        int actualQuantity,
        int actualDeadOnArrival,
        CrabLotInspectionResult result)
    {
        if (actualQuantity <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(actualQuantity),
                "Actual quantity must be greater than zero.");
        }

        if (actualDeadOnArrival < 0 ||
            actualDeadOnArrival > actualQuantity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(actualDeadOnArrival),
                "Actual dead-on-arrival quantity must be between zero and actual quantity.");
        }

        if (result == CrabLotInspectionResult.Good &&
            actualQuantity <= actualDeadOnArrival)
        {
            throw new ArgumentException(
                "A Good inspection must contain at least one live crab.",
                nameof(actualDeadOnArrival));
        }
    }

    private static string? NormalizeOptionalText(
        string? value,
        int maxLength,
        string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalizedValue = value.Trim();

        if (normalizedValue.Length > maxLength)
        {
            throw new ArgumentException(
                $"The value must not exceed {maxLength} characters.",
                parameterName);
        }

        return normalizedValue;
    }

    private static string SerializeEvidenceUrls(
        IReadOnlyCollection<string>? authorizedEvidenceUrls)
    {
        if (authorizedEvidenceUrls is null ||
            authorizedEvidenceUrls.Count == 0)
        {
            return "[]";
        }

        var normalizedUrls = new List<string>();

        foreach (var evidenceUrl in authorizedEvidenceUrls)
        {
            if (string.IsNullOrWhiteSpace(evidenceUrl))
            {
                throw new ArgumentException(
                    "Inspection evidence URLs must not be empty.",
                    nameof(authorizedEvidenceUrls));
            }

            normalizedUrls.Add(evidenceUrl.Trim());
        }

        return JsonSerializer.Serialize(
            normalizedUrls
                .Distinct(StringComparer.Ordinal)
                .ToArray());
    }
}
