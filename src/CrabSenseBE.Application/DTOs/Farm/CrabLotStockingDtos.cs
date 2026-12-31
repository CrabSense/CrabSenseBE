
using System.ComponentModel.DataAnnotations;

namespace CrabSenseBE.Application.DTOs.Farm;

/// <summary>
/// Requests creation of an independent stocking assignment
/// for a crab lot with an accepted Good inspection.
/// </summary>
public sealed class AssignCrabLotStockingRequest
{
    [Required]
    public Guid StaffUserId { get; set; }

    public Guid[]? StaffUserIds { get; set; }

    [Required]
    public Guid FarmingAreaId { get; set; }

    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }
}

/// <summary>
/// Requests replacement of the assigned Stocking Staff
/// before stocking operations begin.
///
/// The accepted inspection, responsible Manager,
/// and registration target remain unchanged.
/// </summary>
public sealed class ReassignCrabLotStockingRequest
{
    [Required]
    public Guid StaffUserId { get; set; }

    [Required]
    public Guid FarmingAreaId { get; set; }

    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [Required]
    public long? ExpectedAssignmentVersion { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }
}

/// <summary>
/// Requests the start of an existing stocking assignment.
///
/// Only the currently assigned and authorized Staff
/// member may perform this operation.
/// </summary>
public sealed class StartCrabLotStockingRequest
{
    [Required]
    public uint? ExpectedLotVersion { get; set; }

    [Required]
    public long? ExpectedAssignmentVersion { get; set; }
}

/// <summary>
/// Represents the persisted state of a canonical
/// crab lot stocking assignment.
/// </summary>
public sealed class CrabLotStockingAssignmentDto
{
    public Guid Id { get; set; }

    public Guid CrabLotId { get; set; }

    public Guid InspectionReportId { get; set; }

    public Guid FarmingAreaId { get; set; }

    public Guid AssignedByUserId { get; set; }

    public Guid AssignedStaffUserId { get; set; }

    public Guid[] ActiveStaffUserIds { get; set; } = [];

    public int TargetQuantity { get; set; }

    public string Status { get; set; } = string.Empty;

    public DateTime AssignedAt { get; set; }

    public DateTime? StartedAt { get; set; }

    public string? Notes { get; set; }

    public long ConcurrencyVersion { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

/// <summary>
/// Represents a point-in-time capacity observation
/// for the selected stocking execution area.
///
/// This information does not constitute a reservation
/// of physical boxes.
/// </summary>
public sealed class CrabLotStockingCapacityDto
{
    public Guid FarmingAreaId { get; set; }

    public int TargetQuantity { get; set; }

    public int AvailableBoxCount { get; set; }

    public int RemainingCapacity { get; set; }

    public int ShortageQuantity { get; set; }

    public bool HasSufficientCapacity { get; set; }

    public bool IsReservation => false;
}

/// <summary>
/// Represents the result of a successful stocking
/// assignment, reassignment, or start operation.
///
/// The lot and assignment concurrency versions allow
/// clients to submit subsequent optimistic concurrency
/// checks without relying on stale state.
/// </summary>
public sealed class CrabLotStockingOperationDto
{
    public Guid CrabLotId { get; set; }

    public string LotCode { get; set; } = string.Empty;

    public string LotStatus { get; set; } = string.Empty;

    public DateTime? StockedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public uint LotConcurrencyVersion { get; set; }

    public CrabLotStockingAssignmentDto Assignment
    {
        get;
        set;
    } = new();

    public CrabLotStockingCapacityDto Capacity
    {
        get;
        set;
    } = new();

    /// <summary>
    /// Indicates whether the successful operation
    /// performed an effective persisted mutation.
    ///
    /// An identical reassignment request may return false.
    /// </summary>
    public bool Changed { get; set; }
}



/// <summary>
/// Represents the currently authorized details
/// of a canonical crab lot stocking assignment.
///
/// This response describes persisted workflow state.
/// It does not represent mutation eligibility,
/// available capacity, or physical box reservation.
/// </summary>
public sealed class CrabLotStockingDetailDto
{
    public string? InboundStage { get; set; }

    public Guid CrabLotId { get; set; }

    public string LotCode { get; set; } = string.Empty;

    public string LotStatus { get; set; } = string.Empty;

    public DateTime? StockedAt { get; set; }

    /// <summary>UTC time of the final initial crab registration, when the target is reached.</summary>
    public DateTime? RegistrationCompletedAt { get; set; }
    public DateTime? StockingApprovedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public uint LotConcurrencyVersion { get; set; }

    /// <summary>
/// Total number of crabs registered against the stocking target.
/// Includes crabs that have subsequently left their initial boxes.
/// </summary>
public int RegisteredQuantity { get; set; }

/// <summary>
/// Number of crabs remaining against the canonical registration target.
/// This value does not represent physical box availability.
/// </summary>
public int RemainingQuantity { get; set; }

    public bool HasPendingShortfall { get; set; }

    public CrabLotStockingAssignmentDto Assignment
    {
        get;
        set;
    } = new();

    public bool IsResponsibleManager { get; set; }

    public bool IsAssignedStaff { get; set; }
}

/// <summary>
/// Represents a lightweight stocking task visible
/// to its responsible Manager or assigned Staff.
///
/// Task summaries exclude detailed inspection history,
/// evidence URLs, and unrelated farming area information.
/// </summary>
public sealed class CrabLotStockingTaskDto
{
    public string? InboundStage { get; set; }

    public Guid AssignmentId { get; set; }

    public Guid CrabLotId { get; set; }

    public string LotCode { get; set; } = string.Empty;

    public string LotStatus { get; set; } = string.Empty;

    public Guid InspectionReportId { get; set; }

    public Guid FarmingAreaId { get; set; }

    public Guid ResponsibleManagerId { get; set; }

    public Guid AssignedStaffUserId { get; set; }

    public Guid[] ActiveStaffUserIds { get; set; } = [];

    public int TargetQuantity { get; set; }

    public int RegisteredQuantity { get; set; }

public int RemainingQuantity { get; set; }

    public string AssignmentStatus { get; set; } =
        string.Empty;

    public DateTime AssignedAt { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? StockedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public uint LotConcurrencyVersion { get; set; }

    public long AssignmentConcurrencyVersion { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public bool IsResponsibleManager { get; set; }

    public bool IsAssignedStaff { get; set; }


}

public sealed class UpdateStockingTeamRequest
{
    public Guid FarmingAreaId { get; set; }
    public Guid[] StaffUserIds { get; set; } = [];
    public uint? ExpectedLotVersion { get; set; }
    public long? ExpectedAssignmentVersion { get; set; }
    [MaxLength(1000)] public string? Reason { get; set; }
}
