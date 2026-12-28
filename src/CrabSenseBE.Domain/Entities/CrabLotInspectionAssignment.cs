
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Represents the inspection responsibility for an inbound crab lot.
/// Supports direct Manager inspection and delegated Staff inspection.
///
/// Both inspection modes apply to the entire crab lot.
/// Staff inspection does not expand the inspector's general
/// operational access to other farming areas.
/// </summary>
public class CrabLotInspectionAssignment : BaseEntity
{
    private CrabLotInspectionAssignment()
    {
    }

    /// <summary>
    /// Identifies the crab lot being inspected.
    /// </summary>
    public Guid CrabLotId { get; private set; }

    /// <summary>
    /// Identifies the farming area to which the assigned Staff belongs
    /// when performing a delegated whole-lot inspection.
    ///
    /// Null is required for direct Manager inspection.
    ///
    /// This property records the Staff assignment context and does not
    /// restrict inspection quantities to an individual farming area.
    /// </summary>
    public Guid? FarmingAreaId { get; private set; }

    /// <summary>
    /// Identifies the Manager who created and remains responsible
    /// for the inspection assignment.
    ///
    /// Staff reassignment must not change the responsible Manager.
    /// Only the responsible Manager may review submitted reports,
    /// subject to current account and farming area authorization.
    /// </summary>
    public Guid AssignedByUserId { get; private set; }

    /// <summary>
    /// Identifies the user performing the inspection.
    /// </summary>
    public Guid InspectorUserId { get; private set; }

    /// <summary>
    /// Identifies the inspection execution mode.
    /// </summary>
    public CrabLotInspectionMode InspectionMode { get; private set; }

    /// <summary>
    /// Represents the current assignment lifecycle status.
    /// </summary>
    public CrabLotInspectionAssignmentStatus Status { get; private set; }

    /// <summary>
    /// UTC timestamp at which the inspection responsibility was recorded.
    /// </summary>
    public DateTime AssignedAt { get; private set; }

    /// <summary>
    /// Optional assignment-level notes.
    /// </summary>
    public string? Notes { get; private set; }

    /// <summary>
    /// Application-managed optimistic concurrency version.
    /// </summary>
    public long ConcurrencyVersion { get; private set; }

    // Navigation properties.

    public CrabLot? CrabLot { get; private set; }

    public FarmingArea? FarmingArea { get; private set; }

    public AppUser? AssignedByUser { get; private set; }

    public AppUser? InspectorUser { get; private set; }

    /// <summary>
    /// Creates a completed whole-lot assignment for a direct
    /// Farm Manager inspection.
    ///
    /// The caller must validate the Manager's active account,
    /// ownership, full lot area scope, and workflow eligibility.
    ///
    /// This assignment must be persisted atomically with its
    /// accepted report and the corresponding crab lot transition.
    /// </summary>
    public static CrabLotInspectionAssignment CreateCompletedSelfInspection(
        Guid crabLotId,
        Guid managerUserId,
        DateTime inspectedAt,
        string? notes = null)
    {
        if (crabLotId == Guid.Empty)
        {
            throw new ArgumentException(
                "Crab lot identifier is required.",
                nameof(crabLotId));
        }

        if (managerUserId == Guid.Empty)
        {
            throw new ArgumentException(
                "Manager user identifier is required.",
                nameof(managerUserId));
        }

        if (inspectedAt == default ||
            inspectedAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Inspection timestamp must be a valid UTC timestamp.",
                nameof(inspectedAt));
        }

        var normalizedNotes = string.IsNullOrWhiteSpace(notes)
            ? null
            : notes.Trim();

        if (normalizedNotes is { Length: > 1000 })
        {
            throw new ArgumentException(
                "Assignment notes must not exceed 1000 characters.",
                nameof(notes));
        }

        return new CrabLotInspectionAssignment
        {
            Id = Guid.NewGuid(),
            CrabLotId = crabLotId,

            // Direct Manager inspection applies to the entire lot,
            // including all authorized farming areas.
            FarmingAreaId = null,

            AssignedByUserId = managerUserId,
            InspectorUserId = managerUserId,

            InspectionMode =
                CrabLotInspectionMode.SelfInspection,

            Status =
                CrabLotInspectionAssignmentStatus.Completed,

            AssignedAt = inspectedAt,
            Notes = normalizedNotes,
            ConcurrencyVersion = 0L,
            CreatedAt = inspectedAt
        };
    }

    /// <summary>
    /// Creates a delegated whole-lot inspection assignment.
    ///
    /// The caller must validate the lot workflow state, assignment
    /// uniqueness, responsible Manager authorization, Staff ownership,
    /// current Staff membership, and the absence of conflicting
    /// legacy registration activity.
    ///
    /// The assignment must be persisted atomically with the
    /// corresponding crab lot concurrency version change.
    /// </summary>
    public static CrabLotInspectionAssignment CreateStaffInspection(
        Guid crabLotId,
        Guid farmingAreaId,
        Guid managerUserId,
        Guid staffUserId,
        DateTime assignedAt,
        string? notes = null)
    {
        ValidateRequiredIdentifier(
            crabLotId,
            nameof(crabLotId));

        ValidateRequiredIdentifier(
            farmingAreaId,
            nameof(farmingAreaId));

        ValidateRequiredIdentifier(
            managerUserId,
            nameof(managerUserId));

        ValidateRequiredIdentifier(
            staffUserId,
            nameof(staffUserId));

        if (managerUserId == staffUserId)
        {
            throw new ArgumentException(
                "The assigned Staff must differ from the responsible Manager.",
                nameof(staffUserId));
        }

        ValidateUtcTimestamp(
            assignedAt,
            nameof(assignedAt));

        var normalizedNotes = NormalizeAssignmentNotes(notes);

        return new CrabLotInspectionAssignment
        {
            Id = Guid.NewGuid(),

            CrabLotId = crabLotId,
            FarmingAreaId = farmingAreaId,

            AssignedByUserId = managerUserId,
            InspectorUserId = staffUserId,

            InspectionMode =
                CrabLotInspectionMode.StaffInspection,

            Status =
                CrabLotInspectionAssignmentStatus.Assigned,

            AssignedAt = assignedAt,
            Notes = normalizedNotes,

            ConcurrencyVersion = 0L,
            CreatedAt = assignedAt
        };
    }

    /// <summary>
    /// Reassigns a delegated inspection to an eligible Staff member.
    ///
    /// Reassignment is allowed before the first report submission
    /// or after the latest report has received ChangesRequested.
    ///
    /// The caller must load the actual latest persisted report and
    /// validate the replacement Staff's current authorization.
    ///
    /// Existing reports and the responsible Manager remain unchanged.
    /// </summary>
    public void ReassignStaff(
        Guid responsibleManagerUserId,
        Guid replacementStaffUserId,
        Guid replacementFarmingAreaId,
        DateTime reassignedAt,
        CrabLotInspectionReport? latestReport,
        string? notes = null)
    {
        EnsureAssignedStaffInspection();

        EnsureResponsibleManager(
            responsibleManagerUserId);

        ValidateRequiredIdentifier(
            replacementStaffUserId,
            nameof(replacementStaffUserId));

        ValidateRequiredIdentifier(
            replacementFarmingAreaId,
            nameof(replacementFarmingAreaId));

        if (replacementStaffUserId == AssignedByUserId)
        {
            throw new ArgumentException(
                "The assigned Staff must differ from the responsible Manager.",
                nameof(replacementStaffUserId));
        }

        ValidateUtcTimestamp(
            reassignedAt,
            nameof(reassignedAt));

        if (reassignedAt < AssignedAt)
        {
            throw new ArgumentException(
                "Reassignment cannot occur before the current assignment timestamp.",
                nameof(reassignedAt));
        }

        if (latestReport is not null)
        {
            if (latestReport.InspectionAssignmentId != Id)
            {
                throw new InvalidOperationException(
                    "The report does not belong to this inspection assignment.");
            }

            if (latestReport.Status !=
                CrabLotInspectionReportStatus.ChangesRequested)
            {
                throw new InvalidOperationException(
                    "Inspection reassignment is not allowed while a report is awaiting review or has been accepted.");
            }

            if (!latestReport.ReviewedAt.HasValue ||
                reassignedAt < latestReport.ReviewedAt.Value)
            {
                throw new InvalidOperationException(
                    "Reassignment must occur after the report correction request.");
            }
        }

        var normalizedNotes = NormalizeAssignmentNotes(notes);

        var nextVersion = checked(ConcurrencyVersion + 1L);

        InspectorUserId = replacementStaffUserId;
        FarmingAreaId = replacementFarmingAreaId;

        // Prevent stale navigation references after reassignment.
        InspectorUser = null;
        FarmingArea = null;

        AssignedAt = reassignedAt;
        Notes = normalizedNotes;

        UpdatedAt = reassignedAt;
        ConcurrencyVersion = nextVersion;
    }

    /// <summary>
    /// Completes a delegated Staff inspection after its latest report
    /// has been accepted by the responsible Manager.
    ///
    /// The report acceptance, assignment completion and crab lot
    /// workflow transition must be persisted in the same transaction.
    /// </summary>
    public void CompleteStaffInspection(
        Guid responsibleManagerUserId,
        CrabLotInspectionReport acceptedReport,
        DateTime completedAt)
    {
        ArgumentNullException.ThrowIfNull(acceptedReport);

        EnsureAssignedStaffInspection();

        EnsureResponsibleManager(
            responsibleManagerUserId);

        ValidateUtcTimestamp(
            completedAt,
            nameof(completedAt));

        if (acceptedReport.InspectionAssignmentId != Id)
        {
            throw new InvalidOperationException(
                "The accepted report does not belong to this inspection assignment.");
        }

        if (acceptedReport.InspectorUserId != InspectorUserId)
        {
            throw new InvalidOperationException(
                "The accepted report was not submitted by the currently assigned inspector.");
        }

        if (acceptedReport.Status !=
            CrabLotInspectionReportStatus.Accepted)
        {
            throw new InvalidOperationException(
                "A Staff inspection can only be completed after report acceptance.");
        }

        if (acceptedReport.ReviewedByUserId != AssignedByUserId)
        {
            throw new InvalidOperationException(
                "The report must be accepted by the responsible Manager.");
        }

        if (!acceptedReport.ReviewedAt.HasValue ||
            acceptedReport.ReviewedAt.Value != completedAt)
        {
            throw new InvalidOperationException(
                "Assignment completion must use the report acceptance timestamp.");
        }

        if (completedAt < AssignedAt ||
            completedAt < acceptedReport.SubmittedAt ||
            (UpdatedAt.HasValue &&
            completedAt < UpdatedAt.Value))
        {
            throw new InvalidOperationException(
                "Assignment completion cannot precede the current inspection state.");
        }

        var nextVersion = checked(ConcurrencyVersion + 1L);

        Status = CrabLotInspectionAssignmentStatus.Completed;

        UpdatedAt = completedAt;
        ConcurrencyVersion = nextVersion;
    }

    /// <summary>
    /// Closes the Staff task after its report is rejected. The lot remains
    /// pending so the responsible Manager can take over and inspect directly.
    /// </summary>
    public void RejectStaffInspectionReport(
        Guid responsibleManagerUserId,
        CrabLotInspectionReport rejectedReport,
        DateTime rejectedAt)
    {
        ArgumentNullException.ThrowIfNull(rejectedReport);
        EnsureAssignedStaffInspection();
        EnsureResponsibleManager(responsibleManagerUserId);
        ValidateUtcTimestamp(rejectedAt, nameof(rejectedAt));

        if (rejectedReport.InspectionAssignmentId != Id ||
            rejectedReport.InspectorUserId != InspectorUserId ||
            rejectedReport.Status != CrabLotInspectionReportStatus.ChangesRequested ||
            rejectedReport.ReviewedByUserId != AssignedByUserId ||
            rejectedReport.ReviewedAt != rejectedAt)
        {
            throw new InvalidOperationException(
                "The rejected report does not match this Staff assignment.");
        }

        if (rejectedAt < AssignedAt || rejectedAt < rejectedReport.SubmittedAt ||
            (UpdatedAt.HasValue && rejectedAt < UpdatedAt.Value))
        {
            throw new InvalidOperationException(
                "Report rejection cannot precede the current assignment state.");
        }

        Status = CrabLotInspectionAssignmentStatus.Completed;
        UpdatedAt = rejectedAt;
        ConcurrencyVersion = checked(ConcurrencyVersion + 1L);
    }

    /// <summary>
    /// Transfers a rejected Staff inspection to its responsible Manager for
    /// a final direct inspection while retaining the assignment and report history.
    /// </summary>
    public void TakeOverUnsubmittedStaffInspection(Guid managerId, DateTime takenOverAt)
    {
        EnsureResponsibleManager(managerId);
        EnsureAssignedStaffInspection();
        ValidateUtcTimestamp(takenOverAt, nameof(takenOverAt));
        if (takenOverAt < (UpdatedAt ?? AssignedAt))
            throw new InvalidOperationException("Inspection takeover time precedes the assignment.");

        InspectionMode = CrabLotInspectionMode.SelfInspection;
        Status = CrabLotInspectionAssignmentStatus.Completed;
        InspectorUserId = managerId;
        FarmingAreaId = null;
        FarmingArea = null;
        InspectorUser = null;
        AssignedAt = takenOverAt;
        UpdatedAt = takenOverAt;
        ConcurrencyVersion = checked(ConcurrencyVersion + 1L);
    }

    public void TakeOverRejectedStaffInspection(
        Guid responsibleManagerUserId,
        CrabLotInspectionReport rejectedReport,
        DateTime takenOverAt)
    {
        ArgumentNullException.ThrowIfNull(rejectedReport);
        EnsureResponsibleManager(responsibleManagerUserId);
        ValidateUtcTimestamp(takenOverAt, nameof(takenOverAt));

        if (InspectionMode != CrabLotInspectionMode.StaffInspection ||
            Status != CrabLotInspectionAssignmentStatus.Completed ||
            rejectedReport.InspectionAssignmentId != Id ||
            rejectedReport.InspectorUserId != InspectorUserId ||
            rejectedReport.Status != CrabLotInspectionReportStatus.ChangesRequested ||
            rejectedReport.ReviewedByUserId != AssignedByUserId ||
            !rejectedReport.ReviewedAt.HasValue ||
            takenOverAt < rejectedReport.ReviewedAt.Value ||
            (UpdatedAt.HasValue && takenOverAt < UpdatedAt.Value))
        {
            throw new InvalidOperationException(
                "Only a rejected Staff inspection can be taken over by its Manager.");
        }

        InspectionMode = CrabLotInspectionMode.SelfInspection;
        InspectorUserId = responsibleManagerUserId;
        FarmingAreaId = null;
        FarmingArea = null;
        InspectorUser = null;
        AssignedAt = takenOverAt;
        UpdatedAt = takenOverAt;
        ConcurrencyVersion = checked(ConcurrencyVersion + 1L);
    }

    /// <summary>
    /// Registers a successfully created Staff inspection report
    /// against the current inspection assignment.
    ///
    /// Report submission does not complete the assignment.
    ///
    /// The assignment concurrency version is advanced so that
    /// subsequent operations cannot rely on stale assignment state.
    ///
    /// The submitted report, assignment mutation, and crab lot
    /// concurrency mutation must be persisted atomically.
    /// </summary>
    public void RegisterReportSubmission(
        CrabLotInspectionReport submittedReport,
        DateTime submittedAt)
    {
        ArgumentNullException.ThrowIfNull(submittedReport);

        EnsureAssignedStaffInspection();

        ValidateUtcTimestamp(
            submittedAt,
            nameof(submittedAt));

        if (submittedReport.Id == Guid.Empty ||
            submittedReport.InspectionAssignmentId != Id)
        {
            throw new InvalidOperationException(
                "The submitted report does not belong to this inspection assignment.");
        }

        if (submittedReport.InspectorUserId != InspectorUserId)
        {
            throw new InvalidOperationException(
                "Only the currently assigned inspector may submit a report.");
        }

        if (submittedReport.Status !=
            CrabLotInspectionReportStatus.Submitted)
        {
            throw new InvalidOperationException(
                "Only a submitted inspection report may be registered.");
        }

        if (submittedReport.RevisionNumber < 1)
        {
            throw new InvalidOperationException(
                "The inspection report revision is invalid.");
        }

        if (submittedReport.ReviewedByUserId.HasValue ||
            submittedReport.ReviewedAt.HasValue ||
            submittedReport.ReviewNotes is not null)
        {
            throw new InvalidOperationException(
                "A newly submitted report must not contain review metadata.");
        }

        if (submittedReport.SubmittedAt != submittedAt ||
            submittedReport.InspectedAt != submittedAt)
        {
            throw new InvalidOperationException(
                "The report and assignment mutation must use the same submission timestamp.");
        }

        if (submittedAt < AssignedAt ||
            (UpdatedAt.HasValue &&
            submittedAt < UpdatedAt.Value))
        {
            throw new InvalidOperationException(
                "Report submission cannot precede the current assignment state.");
        }

        var nextVersion =
            checked(ConcurrencyVersion + 1L);

        UpdatedAt = submittedAt;
        ConcurrencyVersion = nextVersion;
    }

    /// <summary>
    /// Registers a Manager correction request against the
    /// current delegated inspection assignment.
    ///
    /// The assignment remains Assigned, allowing an eligible
    /// Staff member to submit a corrected report revision.
    ///
    /// The reviewed report, assignment mutation, and crab lot
    /// mutation must be persisted atomically.
    /// </summary>
    public void RegisterReportChangesRequested(
        Guid responsibleManagerUserId,
        CrabLotInspectionReport reviewedReport,
        DateTime reviewedAt)
    {
        ArgumentNullException.ThrowIfNull(reviewedReport);

        EnsureAssignedStaffInspection();

        EnsureResponsibleManager(
            responsibleManagerUserId);

        ValidateUtcTimestamp(
            reviewedAt,
            nameof(reviewedAt));

        if (reviewedReport.Id == Guid.Empty ||
            reviewedReport.InspectionAssignmentId != Id)
        {
            throw new InvalidOperationException(
                "The reviewed report does not belong to this inspection assignment.");
        }

        if (reviewedReport.InspectorUserId != InspectorUserId)
        {
            throw new InvalidOperationException(
                "The reviewed report does not belong to the currently assigned inspector.");
        }

        if (reviewedReport.Status !=
            CrabLotInspectionReportStatus.ChangesRequested)
        {
            throw new InvalidOperationException(
                "The inspection report must require corrections.");
        }

        if (reviewedReport.ReviewedByUserId !=
            AssignedByUserId)
        {
            throw new InvalidOperationException(
                "The correction request must be recorded by the responsible Manager.");
        }

        if (!reviewedReport.ReviewedAt.HasValue ||
            reviewedReport.ReviewedAt.Value != reviewedAt)
        {
            throw new InvalidOperationException(
                "The report and assignment must use the same review timestamp.");
        }

        if (reviewedReport.RevisionNumber < 1 ||
            reviewedReport.ConcurrencyVersion < 1L)
        {
            throw new InvalidOperationException(
                "The reviewed report contains invalid revision or concurrency information.");
        }

        if (reviewedAt < AssignedAt ||
            reviewedAt < reviewedReport.SubmittedAt ||
            (UpdatedAt.HasValue &&
            reviewedAt < UpdatedAt.Value))
        {
            throw new InvalidOperationException(
                "The correction request cannot precede the current inspection state.");
        }

        var nextVersion =
            checked(ConcurrencyVersion + 1L);

        UpdatedAt = reviewedAt;
        ConcurrencyVersion = nextVersion;
    }

    private void EnsureAssignedStaffInspection()
    {
        if (InspectionMode !=
            CrabLotInspectionMode.StaffInspection)
        {
            throw new InvalidOperationException(
                "This operation requires a Staff inspection assignment.");
        }

        if (Status !=
            CrabLotInspectionAssignmentStatus.Assigned)
        {
            throw new InvalidOperationException(
                "This operation requires an active inspection assignment.");
        }

        if (Id == Guid.Empty ||
            CrabLotId == Guid.Empty ||
            AssignedByUserId == Guid.Empty ||
            InspectorUserId == Guid.Empty ||
            AssignedByUserId == InspectorUserId ||
            !FarmingAreaId.HasValue ||
            FarmingAreaId.Value == Guid.Empty ||
            AssignedAt == default ||
            AssignedAt.Kind != DateTimeKind.Utc ||
            ConcurrencyVersion < 0L)
        {
            throw new InvalidOperationException(
                "The Staff inspection assignment has an invalid domain state.");
        }
    }

    private void EnsureResponsibleManager(
        Guid responsibleManagerUserId)
    {
        ValidateRequiredIdentifier(
            responsibleManagerUserId,
            nameof(responsibleManagerUserId));

        if (responsibleManagerUserId != AssignedByUserId)
        {
            throw new InvalidOperationException(
                "Only the responsible Manager may perform this operation.");
        }
    }

    private static void ValidateRequiredIdentifier(
        Guid value,
        string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException(
                "A non-empty identifier is required.",
                parameterName);
        }
    }

    private static void ValidateUtcTimestamp(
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

    private static string? NormalizeAssignmentNotes(
        string? notes)
    {
        var normalizedNotes =
            string.IsNullOrWhiteSpace(notes)
                ? null
                : notes.Trim();

        if (normalizedNotes is { Length: > 1000 })
        {
            throw new ArgumentException(
                "Assignment notes must not exceed 1000 characters.",
                nameof(notes));
        }

        return normalizedNotes;
    }


}
