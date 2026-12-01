
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Entities;

/// <summary>
/// Represents the inspection responsibility for an inbound crab lot.
/// Supports direct Manager inspection and future Staff inspection.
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
    /// Identifies an area-specific inspection assignment.
    /// Null represents a whole-lot inspection.
    /// </summary>
    public Guid? FarmingAreaId { get; private set; }

    /// <summary>
    /// Identifies the Manager responsible for the inspection assignment.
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
}
