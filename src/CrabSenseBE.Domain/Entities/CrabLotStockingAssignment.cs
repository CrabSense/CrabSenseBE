
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Represents the independent stocking responsibility
/// associated with an inbound crab lot.
///
/// A stocking assignment references one canonical accepted
/// inspection report, one responsible Manager, one assigned
/// Staff member, and one execution farming area.
///
/// Creating or reassigning stocking responsibility does not
/// reserve physical boxes or start stocking operations.
/// </summary>
public class CrabLotStockingAssignment : BaseEntity
{
    private CrabLotStockingAssignment()
    {
    }

    public const int MaxNotesLength = 1000;

    /// <summary>
    /// Identifies the crab lot being stocked.
    /// Only one canonical stocking assignment may exist per lot.
    /// </summary>
    public Guid CrabLotId { get; private set; }

    /// <summary>
    /// Identifies the canonical accepted Good inspection report
    /// that establishes stocking eligibility and target quantity.
    ///
    /// This identity must remain unchanged during reassignment.
    /// </summary>
    public Guid InspectionReportId { get; private set; }

    /// <summary>
    /// Identifies the execution area in which the entire
    /// stocking target must be registered and allocated.
    ///
    /// The area may change during an authorized reassignment
    /// before stocking starts.
    /// </summary>
    public Guid FarmingAreaId { get; private set; }

    /// <summary>
    /// Identifies the responsible Manager.
    ///
    /// This identity must match the responsible Manager of
    /// the canonical inspection assignment.
    /// </summary>
    public Guid AssignedByUserId { get; private set; }

    /// <summary>
    /// Identifies the currently assigned Stocking Staff member.
    /// </summary>
    public Guid AssignedStaffUserId { get; private set; }

    // Null denotes a legacy single-person assignment. An empty array revokes all access.
    public Guid[]? ActiveStaffUserIds { get; private set; }

    public bool HasActiveStaff(Guid userId) => userId != Guid.Empty &&
        (ActiveStaffUserIds is null ? AssignedStaffUserId == userId : ActiveStaffUserIds.Contains(userId));

    public void UpdateStaffTeam(CrabLot lot, Guid managerId, Guid[] staffIds, DateTime at, bool changeLead)
    {
        EnsureMatchingLot(lot);
        EnsureResponsibleManager(managerId);
        if (Status is not (CrabLotStockingAssignmentStatus.Assigned or CrabLotStockingAssignmentStatus.InProgress))
            throw new InvalidOperationException("Không thể đổi nhân viên khi đang duyệt hoặc đã hoàn tất.");
        if (staffIds.Any(id => id == Guid.Empty || id == managerId) || staffIds.Distinct().Count() != staffIds.Length)
            throw new ArgumentException("Danh sách nhân viên không hợp lệ.");
        ValidateMutationTimestamp(at, nameof(at));
        if (changeLead && staffIds.Length > 0 && !staffIds.Contains(AssignedStaffUserId))
        {
            AssignedStaffUser = null;
            AssignedStaffUserId = staffIds[0];
        }
        ActiveStaffUserIds = staffIds.ToArray();
        UpdatedAt = at;
        ConcurrencyVersion = GetNextConcurrencyVersion();
    }

    public void InitializeStaffTeam(Guid[] staffIds)
    {
        if (Status != CrabLotStockingAssignmentStatus.Assigned || ConcurrencyVersion != 0 ||
            ActiveStaffUserIds is not null || staffIds.Length == 0 ||
            staffIds[0] != AssignedStaffUserId ||
            staffIds.Any(id => id == Guid.Empty || id == AssignedByUserId) ||
            staffIds.Distinct().Count() != staffIds.Length)
            throw new ArgumentException("Danh sách nhân viên không hợp lệ.");
        ActiveStaffUserIds = staffIds.ToArray();
    }

    /// <summary>
    /// Number of live crabs established by the accepted report.
    ///
    /// The target must remain unchanged during reassignment.
    /// </summary>
    public int TargetQuantity { get; private set; }

    /// <summary>
    /// Represents the stocking assignment lifecycle.
    /// </summary>
    public CrabLotStockingAssignmentStatus Status
    {
        get;
        private set;
    }

    /// <summary>
    /// UTC timestamp of the current stocking assignment.
    /// </summary>
    public DateTime AssignedAt { get; private set; }

    /// <summary>
    /// UTC timestamp at which stocking actually started.
    ///
    /// This timestamp must match CrabLot.StockedAt.
    /// </summary>
    public DateTime? StartedAt { get; private set; }

    /// <summary>
    /// Optional Manager instructions for stocking operations.
    /// </summary>
    public string? Notes { get; private set; }

    /// <summary>
    /// Application-managed optimistic concurrency version.
    /// </summary>
    public long ConcurrencyVersion { get; private set; }

    // Navigation properties.

    public CrabLot? CrabLot { get; private set; }

    public CrabLotInspectionReport? InspectionReport
    {
        get;
        private set;
    }

    public FarmingArea? FarmingArea { get; private set; }

    public AppUser? AssignedByUser { get; private set; }

    public AppUser? AssignedStaffUser { get; private set; }

    /// <summary>
    /// Creates an independent stocking assignment based on
    /// a canonical accepted Good inspection.
    ///
    /// The caller must validate the persisted inspection
    /// history, current Manager authorization, Staff eligibility,
    /// assignment uniqueness, lot eligibility, and capacity.
    ///
    /// This operation does not start stocking or reserve boxes.
    /// </summary>
    public static CrabLotStockingAssignment CreateAssigned(
        CrabLot lot,
        CrabLotInspectionAssignment inspectionAssignment,
        CrabLotInspectionReport acceptedReport,
        Guid farmingAreaId,
        Guid managerUserId,
        Guid staffUserId,
        DateTime assignedAt,
        string? notes = null,
        int? targetQuantity = null)
    {
        ArgumentNullException.ThrowIfNull(lot);

        ArgumentNullException.ThrowIfNull(
            inspectionAssignment);

        ArgumentNullException.ThrowIfNull(
            acceptedReport);

        ValidateRequiredIdentifier(
            lot.Id,
            nameof(lot));

        ValidateRequiredIdentifier(
            farmingAreaId,
            nameof(farmingAreaId));

        ValidateParticipantIdentities(
            managerUserId,
            staffUserId);

        ValidateUtcTimestamp(
            assignedAt,
            nameof(assignedAt));

        EnsurePreStartLotState(lot, allowStartedLot: targetQuantity.HasValue &&
            targetQuantity.Value < acceptedReport.ActualLiveQuantity);

        EnsureAcceptedInspection(
            lot,
            inspectionAssignment,
            acceptedReport,
            managerUserId);

        if (!acceptedReport.ReviewedAt.HasValue ||
            assignedAt < acceptedReport.ReviewedAt.Value)
        {
            throw new InvalidOperationException(
                "Stocking cannot be assigned before " +
                "the inspection report is accepted.");
        }

        var quantity = targetQuantity ?? acceptedReport.ActualLiveQuantity;
        if (quantity <= 0 || quantity > acceptedReport.ActualLiveQuantity)
            throw new ArgumentOutOfRangeException(nameof(targetQuantity));

        var normalizedNotes = NormalizeNotes(notes);

        return new CrabLotStockingAssignment
        {
            Id = Guid.NewGuid(),

            CrabLotId = lot.Id,

            InspectionReportId = acceptedReport.Id,

            FarmingAreaId = farmingAreaId,

            AssignedByUserId = managerUserId,

            AssignedStaffUserId = staffUserId,

            TargetQuantity = quantity,

            Status =
                CrabLotStockingAssignmentStatus.Assigned,

            AssignedAt = assignedAt,

            StartedAt = null,

            Notes = normalizedNotes,

            ConcurrencyVersion = 0L,

            CreatedAt = assignedAt
        };
    }

    public void AdjustTargetQuantity(int quantity, int registered, DateTime now)
    {
        if (Status is not (CrabLotStockingAssignmentStatus.Assigned or CrabLotStockingAssignmentStatus.InProgress) ||
            quantity <= 0 || registered < 0 || quantity < registered)
            throw new InvalidOperationException("Không thể điều chỉnh số lượng nhiệm vụ hiện tại.");
        ValidateMutationTimestamp(now, nameof(now));
        var nextVersion = GetNextConcurrencyVersion();
        TargetQuantity = quantity;
        UpdatedAt = now;
        ConcurrencyVersion = nextVersion;
    }

    /// <summary>
    /// Reassigns stocking responsibility to another
    /// eligible Staff member before stocking starts.
    ///
    /// The assignment identity, lot identity, accepted report,
    /// target quantity, and responsible Manager remain unchanged.
    ///
    /// Returns false when the requested assignment is identical
    /// to the current assignment and no mutation is necessary.
    ///
    /// The caller must validate current authorization, expected
    /// concurrency version, inspection context, and capacity.
    /// </summary>
    public bool ReassignStaff(
        CrabLot lot,
        Guid responsibleManagerUserId,
        Guid replacementStaffUserId,
        Guid replacementFarmingAreaId,
        DateTime reassignedAt,
        string? notes = null,
        bool allowStartedLot = false)
    {
        ArgumentNullException.ThrowIfNull(lot);

        EnsureAssignedState();

        EnsureMatchingLot(lot);

        EnsurePreStartLotState(lot, allowStartedLot);

        EnsureResponsibleManager(
            responsibleManagerUserId);

        ValidateParticipantIdentities(
            responsibleManagerUserId,
            replacementStaffUserId);

        ValidateRequiredIdentifier(
            replacementFarmingAreaId,
            nameof(replacementFarmingAreaId));

        ValidateMutationTimestamp(
            reassignedAt,
            nameof(reassignedAt));

        var normalizedNotes = NormalizeNotes(notes);

        // Identical requests do not modify persisted state.
        if (AssignedStaffUserId ==
                replacementStaffUserId &&
            FarmingAreaId ==
                replacementFarmingAreaId &&
            string.Equals(
                Notes,
                normalizedNotes,
                StringComparison.Ordinal))
        {
            return false;
        }

        var nextVersion = GetNextConcurrencyVersion();

        AssignedStaffUserId = replacementStaffUserId;
        ActiveStaffUserIds = null;

        FarmingAreaId = replacementFarmingAreaId;

        // Prevent stale navigation references.
        AssignedStaffUser = null;
        FarmingArea = null;

        AssignedAt = reassignedAt;

        Notes = normalizedNotes;

        UpdatedAt = reassignedAt;

        ConcurrencyVersion = nextVersion;

        return true;
    }

    /// <summary>
    /// Starts stocking for the currently assigned Staff.
    ///
    /// The application service must validate current Staff
    /// authorization, accepted inspection identity, target
    /// quantity, expected concurrency version, and capacity.
    ///
    /// The caller must persist the assignment mutation and
    /// CrabLot.StockedAt using the same UTC timestamp
    /// in one atomic transaction.
    /// </summary>
    public void StartStocking(
        CrabLot lot,
        Guid staffUserId,
        DateTime startedAt,
        bool allowStartedLot = false)
    {
        ArgumentNullException.ThrowIfNull(lot);

        EnsureAssignedState();

        EnsureMatchingLot(lot);

        EnsurePreStartLotState(lot, allowStartedLot);

        ValidateRequiredIdentifier(
            staffUserId,
            nameof(staffUserId));

        if (!HasActiveStaff(staffUserId))
        {
            throw new InvalidOperationException(
                "Only the assigned Staff may start stocking.");
        }

        ValidateMutationTimestamp(
            startedAt,
            nameof(startedAt));
        if (lot.StockedAt is DateTime firstStart && startedAt < firstStart)
            throw new InvalidOperationException("Assignment cannot start before the lot.");

        var nextVersion = GetNextConcurrencyVersion();

        Status =
            CrabLotStockingAssignmentStatus.InProgress;

        StartedAt = startedAt;

        UpdatedAt = startedAt;

        ConcurrencyVersion = nextVersion;
    }

    /// <summary>
/// Records an effective registration operation against an
/// active stocking assignment.
///
/// Registration does not change the assignment lifecycle,
/// accepted inspection, execution area, responsible Manager,
/// assigned Staff, or registration target.
///
/// The caller must validate current persisted authorization,
/// expected concurrency versions, canonical registration
/// progress, and physical box eligibility.
///
/// The caller must persist this mutation together with crab
/// registration, QR identities, allocations, histories,
/// lot concurrency advancement, and audit information
/// inside one atomic transaction.
/// </summary>
public void RecordRegistration(
    CrabLot lot,
    Guid staffUserId,
    int registeredQuantityBeforeOperation,
    int requestedQuantity,
    DateTime registeredAt)
{
    ArgumentNullException.ThrowIfNull(lot);

    EnsureMatchingLot(lot);

    EnsureActiveRegistrationState(lot);

    ValidateRequiredIdentifier(
        staffUserId,
        nameof(staffUserId));

    if (!HasActiveStaff(staffUserId))
    {
        throw new InvalidOperationException(
            "Only the assigned Staff may register crabs.");
    }

    ValidateMutationTimestamp(
        registeredAt,
        nameof(registeredAt));

    if (registeredAt < StartedAt!.Value)
    {
        throw new InvalidOperationException(
            "Registration cannot precede the actual " +
            "start of stocking.");
    }

    if (registeredQuantityBeforeOperation < 0 ||
        registeredQuantityBeforeOperation > TargetQuantity)
    {
        throw new InvalidOperationException(
            "The stocking assignment contains invalid " +
            "registration progress.");
    }

    if (requestedQuantity <= 0)
    {
        throw new ArgumentOutOfRangeException(
            nameof(requestedQuantity),
            "Registration quantity must be positive.");
    }

    var remainingQuantity =
        TargetQuantity - registeredQuantityBeforeOperation;

    if (requestedQuantity > remainingQuantity)
    {
        throw new InvalidOperationException(
            "Registration exceeds the canonical " +
            "stocking target.");
    }

    var nextVersion = GetNextConcurrencyVersion();

    UpdatedAt = registeredAt;

    ConcurrencyVersion = nextVersion;
}


    /// <summary>
    /// Validates the accepted inspection information used
    /// to establish a new stocking assignment.
    ///
    /// The application resolver remains responsible for
    /// validating the complete persisted report history.
    /// </summary>
    private static void EnsureAcceptedInspection(
        CrabLot lot,
        CrabLotInspectionAssignment assignment,
        CrabLotInspectionReport report,
        Guid managerUserId)
    {
        if (assignment.Id == Guid.Empty ||
            report.Id == Guid.Empty ||
            assignment.CrabLotId != lot.Id ||
            report.InspectionAssignmentId != assignment.Id)
        {
            throw new InvalidOperationException(
                "The inspection does not belong " +
                "to the crab lot.");
        }

        if (assignment.Status !=
            CrabLotInspectionAssignmentStatus.Completed)
        {
            throw new InvalidOperationException(
                "Stocking requires a completed inspection.");
        }

        if (assignment.InspectionMode is not (
            CrabLotInspectionMode.SelfInspection or
            CrabLotInspectionMode.StaffInspection))
        {
            throw new InvalidOperationException(
                "The inspection mode is unsupported.");
        }

        if (assignment.AssignedByUserId !=
                managerUserId ||
            report.ReviewedByUserId != managerUserId)
        {
            throw new InvalidOperationException(
                "The stocking Manager must be the " +
                "responsible inspection Manager.");
        }

        if (report.Status !=
                CrabLotInspectionReportStatus.Accepted ||
            report.Result != CrabLotInspectionResult.Good)
        {
            throw new InvalidOperationException(
                "Stocking requires an accepted " +
                "Good inspection report.");
        }

        if (assignment.InspectorUserId == Guid.Empty ||
            report.InspectorUserId !=
                assignment.InspectorUserId ||
            report.RevisionNumber < 1)
        {
            throw new InvalidOperationException(
                "The accepted inspection report " +
                "contains invalid identity information.");
        }

        if (!report.ReviewedAt.HasValue ||
            !IsValidUtcTimestamp(report.ReviewedAt.Value) ||
            !IsValidUtcTimestamp(report.SubmittedAt) ||
            report.ReviewedAt.Value < report.SubmittedAt)
        {
            throw new InvalidOperationException(
                "The accepted inspection report " +
                "contains invalid review timestamps.");
        }

        if (report.DeclaredQuantity != lot.Quantity ||
            report.DeclaredDeadOnArrival !=
                lot.DeadOnArrival)
        {
            throw new InvalidOperationException(
                "The accepted inspection does not match " +
                "the declared inbound quantities.");
        }

        if (report.ActualQuantity <= 0 ||
            report.ActualDeadOnArrival < 0 ||
            report.ActualDeadOnArrival >=
                report.ActualQuantity ||
            report.RejectionReason is not null)
        {
            throw new InvalidOperationException(
                "The accepted Good inspection contains " +
                "invalid actual quantities or result data.");
        }
    }

    /// <summary>
    /// Requires an open, unstocked lot in the canonical
    /// Allocating workflow state.
    /// </summary>
    private static void EnsurePreStartLotState(
        CrabLot lot, bool allowStartedLot = false)
    {
        if (lot.Id == Guid.Empty ||
            lot.ClosedAt.HasValue ||
            (lot.StockedAt.HasValue && (!allowStartedLot ||
                !IsValidUtcTimestamp(lot.StockedAt.Value))) ||
            !string.Equals(
                lot.Status,
                CrabLotStatuses.Allocating,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The crab lot is not eligible for " +
                "pre-start stocking operations.");
        }

        if (lot.Quantity <= 0 ||
            lot.DeadOnArrival < 0 ||
            lot.DeadOnArrival > lot.Quantity)
        {
            throw new InvalidOperationException(
                "The crab lot contains invalid " +
                "declared inbound quantities.");
        }
    }

    /// <summary>
    /// Requires a valid stocking assignment that has
    /// not started.
    /// </summary>
    private void EnsureAssignedState()
    {
        if (Status !=
                CrabLotStockingAssignmentStatus.Assigned ||
            StartedAt.HasValue)
        {
            throw new InvalidOperationException(
                "This operation requires a stocking " +
                "assignment that has not started.");
        }

        if (Id == Guid.Empty ||
            CrabLotId == Guid.Empty ||
            InspectionReportId == Guid.Empty ||
            FarmingAreaId == Guid.Empty ||
            AssignedByUserId == Guid.Empty ||
            AssignedStaffUserId == Guid.Empty ||
            AssignedByUserId == AssignedStaffUserId ||
            TargetQuantity <= 0 ||
            ConcurrencyVersion < 0L ||
            !IsValidUtcTimestamp(AssignedAt) ||
            !IsValidUtcTimestamp(CreatedAt) ||
            AssignedAt < CreatedAt)
        {
            throw new InvalidOperationException(
                "The stocking assignment contains " +
                "invalid persisted information.");
        }

        if (UpdatedAt.HasValue &&
            (!IsValidUtcTimestamp(UpdatedAt.Value) ||
             UpdatedAt.Value < AssignedAt))
        {
            throw new InvalidOperationException(
                "The stocking assignment contains " +
                "invalid lifecycle timestamps.");
        }
    }

    /// <summary>
/// Requires an internally consistent active stocking
/// assignment and its corresponding open, stocked lot.
///
/// Previously registered individuals are permitted.
/// Persisted registration progress is validated separately.
/// </summary>
private void EnsureActiveRegistrationState(CrabLot lot)
{
    if (Status !=
        CrabLotStockingAssignmentStatus.InProgress)
    {
        throw new InvalidOperationException(
            "Registration requires an active " +
            "stocking assignment.");
    }

    if (Id == Guid.Empty ||
        CrabLotId == Guid.Empty ||
        InspectionReportId == Guid.Empty ||
        FarmingAreaId == Guid.Empty ||
        AssignedByUserId == Guid.Empty ||
        AssignedStaffUserId == Guid.Empty ||
        AssignedByUserId == AssignedStaffUserId ||
        TargetQuantity <= 0 ||
        ConcurrencyVersion < 0L)
    {
        throw new InvalidOperationException(
            "The stocking assignment contains " +
            "invalid persisted information.");
    }

    if (lot.ClosedAt.HasValue ||
        !string.Equals(
            lot.Status,
            CrabLotStatuses.Allocating,
            StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            "Registration requires an open crab lot " +
            "in the Allocating state.");
    }

    if (!IsValidUtcTimestamp(CreatedAt) ||
        !IsValidUtcTimestamp(AssignedAt) ||
        AssignedAt < CreatedAt)
    {
        throw new InvalidOperationException(
            "The stocking assignment contains " +
            "invalid assignment timestamps.");
    }

    if (StartedAt is not DateTime startedAt ||
        lot.StockedAt is not DateTime stockedAt ||
        !IsValidUtcTimestamp(startedAt) ||
        !IsValidUtcTimestamp(stockedAt) ||
        startedAt < stockedAt ||
        startedAt < AssignedAt)
    {
        throw new InvalidOperationException(
            "The stocking assignment contains " +
            "inconsistent stocking timestamps.");
    }

    if (UpdatedAt is not DateTime updatedAt ||
        !IsValidUtcTimestamp(updatedAt) ||
        updatedAt < startedAt)
    {
        throw new InvalidOperationException(
            "The stocking assignment contains " +
            "invalid modification metadata.");
    }
}


    private void EnsureMatchingLot(CrabLot lot)
    {
        if (lot.Id != CrabLotId)
        {
            throw new InvalidOperationException(
                "The stocking assignment does not " +
                "belong to the crab lot.");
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
                "Only the responsible Manager may " +
                "reassign stocking responsibility.");
        }
    }

    private long GetNextConcurrencyVersion()
    {
        if (ConcurrencyVersion < 0L ||
            ConcurrencyVersion == long.MaxValue)
        {
            throw new InvalidOperationException(
                "The stocking assignment concurrency " +
                "version cannot be advanced.");
        }

        return checked(ConcurrencyVersion + 1L);
    }

    private void ValidateMutationTimestamp(
        DateTime timestamp,
        string parameterName)
    {
        ValidateUtcTimestamp(
            timestamp,
            parameterName);

        if (timestamp < AssignedAt ||
            timestamp < CreatedAt ||
            (UpdatedAt.HasValue &&
             timestamp < UpdatedAt.Value))
        {
            throw new InvalidOperationException(
                "The operation cannot precede the " +
                "current stocking assignment state.");
        }
    }

    private static void ValidateParticipantIdentities(
        Guid managerUserId,
        Guid staffUserId)
    {
        ValidateRequiredIdentifier(
            managerUserId,
            nameof(managerUserId));

        ValidateRequiredIdentifier(
            staffUserId,
            nameof(staffUserId));

        if (managerUserId == staffUserId)
        {
            throw new ArgumentException(
                "The assigned Staff must differ " +
                "from the responsible Manager.",
                nameof(staffUserId));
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

    private static bool IsValidUtcTimestamp(
        DateTime value) =>
        value != default &&
        value.Kind == DateTimeKind.Utc;

    private static void ValidateUtcTimestamp(
        DateTime value,
        string parameterName)
    {
        if (!IsValidUtcTimestamp(value))
        {
            throw new ArgumentException(
                "A valid UTC timestamp is required.",
                parameterName);
        }
    }

    private static string? NormalizeNotes(
        string? value)
    {
        var normalized = string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();

        if (normalized is { Length: > MaxNotesLength })
        {
            throw new ArgumentException(
                $"Stocking notes must not exceed " +
                $"{MaxNotesLength} characters.",
                nameof(value));
        }

        return normalized;
    }

    /// <summary>
    /// Records submission of a canonically validated stocking
    /// summary by the assigned Staff member.
    /// The caller owns authorization and atomic persistence.
    /// </summary>
    public void ConfirmAreaCompletion(CrabLot lot, Guid staffUserId, DateTime completedAt)
    {
        EnsureMatchingLot(lot);
        EnsureActiveRegistrationState(lot);
        if (staffUserId == Guid.Empty || !HasActiveStaff(staffUserId))
            throw new InvalidOperationException("Only active team members may complete the area.");
        ValidateMutationTimestamp(completedAt, nameof(completedAt));
        ConcurrencyVersion = GetNextConcurrencyVersion();
        Status = CrabLotStockingAssignmentStatus.Completed;
        UpdatedAt = completedAt;
    }

    public void SubmitSummary(
        CrabLot lot,
        Guid staffUserId,
        DateTime submittedAt)
    {
        ArgumentNullException.ThrowIfNull(lot);

        EnsureMatchingLot(lot);

        EnsureActiveRegistrationState(lot);

        ValidateRequiredIdentifier(
            staffUserId,
            nameof(staffUserId));

        if (staffUserId != AssignedStaffUserId)
        {
            throw new InvalidOperationException(
                "Only the assigned Staff may submit " +
                "the stocking summary.");
        }

        ValidateMutationTimestamp(
            submittedAt,
            nameof(submittedAt));

        var nextVersion = GetNextConcurrencyVersion();

        Status =
            CrabLotStockingAssignmentStatus.SummarySubmitted;

        UpdatedAt = submittedAt;

        ConcurrencyVersion = nextVersion;
    }

    /// <summary>
    /// Completes the stocking assignment after approval
    /// of the canonical submitted summary.
    /// </summary>
    public void ApproveSummary(
        CrabLot lot,
        Guid managerUserId,
        DateTime reviewedAt)
    {
        ReviewSubmittedSummary(
            lot,
            managerUserId,
            reviewedAt,
            CrabLotStockingAssignmentStatus.Completed);
    }

    /// <summary>
    /// Reopens stocking execution after rejection.
    /// Assignment identity, target quantity, and original
    /// stocking timestamps remain unchanged.
    /// </summary>
    public void RejectSummary(
        CrabLot lot,
        Guid managerUserId,
        DateTime reviewedAt)
    {
        ReviewSubmittedSummary(
            lot,
            managerUserId,
            reviewedAt,
            CrabLotStockingAssignmentStatus.InProgress);
    }

    private void ReviewSubmittedSummary(
        CrabLot lot,
        Guid managerUserId,
        DateTime reviewedAt,
        CrabLotStockingAssignmentStatus nextStatus)
    {
        ArgumentNullException.ThrowIfNull(lot);

        EnsureMatchingLot(lot);

        EnsurePendingSummaryReviewState(lot);

        ValidateRequiredIdentifier(
            managerUserId,
            nameof(managerUserId));

        if (managerUserId != AssignedByUserId)
        {
            throw new InvalidOperationException(
                "Only the responsible Manager may review " +
                "the submitted stocking summary.");
        }

        ValidateMutationTimestamp(
            reviewedAt,
            nameof(reviewedAt));

        var nextVersion = GetNextConcurrencyVersion();

        Status = nextStatus;

        UpdatedAt = reviewedAt;

        ConcurrencyVersion = nextVersion;
    }

    /// <summary>
    /// Validates the assignment's persisted review state.
    /// Historical Staff activity and membership are not
    /// prerequisites for Manager review.
    /// </summary>
    private void EnsurePendingSummaryReviewState(
        CrabLot lot)
    {
        if (Status !=
            CrabLotStockingAssignmentStatus.SummarySubmitted)
        {
            throw new InvalidOperationException(
                "Review requires a submitted stocking assignment.");
        }

        if (Id == Guid.Empty ||
            CrabLotId == Guid.Empty ||
            InspectionReportId == Guid.Empty ||
            FarmingAreaId == Guid.Empty ||
            AssignedByUserId == Guid.Empty ||
            AssignedStaffUserId == Guid.Empty ||
            AssignedByUserId == AssignedStaffUserId ||
            TargetQuantity <= 0 ||
            ConcurrencyVersion < 0L)
        {
            throw new InvalidOperationException(
                "The stocking assignment contains " +
                "invalid persisted information.");
        }

        if (lot.ClosedAt.HasValue ||
            !string.Equals(
                lot.Status,
                CrabLotStatuses.PendingApproval,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Review requires an open crab lot " +
                "in the PendingApproval state.");
        }

        if (!IsValidUtcTimestamp(CreatedAt) ||
            !IsValidUtcTimestamp(AssignedAt) ||
            AssignedAt < CreatedAt)
        {
            throw new InvalidOperationException(
                "The stocking assignment contains " +
                "invalid assignment timestamps.");
        }

        if (StartedAt is not DateTime startedAt ||
            lot.StockedAt is not DateTime stockedAt ||
            !IsValidUtcTimestamp(startedAt) ||
            !IsValidUtcTimestamp(stockedAt) ||
            startedAt < stockedAt ||
            startedAt < AssignedAt)
        {
            throw new InvalidOperationException(
                "The stocking assignment contains " +
                "inconsistent stocking timestamps.");
        }

        if (UpdatedAt is not DateTime updatedAt ||
            !IsValidUtcTimestamp(updatedAt) ||
            updatedAt < startedAt)
        {
            throw new InvalidOperationException(
                "The stocking assignment contains " +
                "invalid modification metadata.");
        }
    }
}
