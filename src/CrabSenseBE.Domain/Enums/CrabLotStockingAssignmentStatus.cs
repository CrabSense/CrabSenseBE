
namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Represents the lifecycle of a crab lot stocking assignment.
/// </summary>
public enum CrabLotStockingAssignmentStatus
{
    /// <summary>
    /// Stocking responsibility has been assigned to an eligible
    /// Staff member but stocking has not started.
    /// </summary>
    Assigned = 1,

    /// <summary>
    /// The assigned Staff has started stocking operations.
    /// </summary>
    InProgress = 2,

    /// <summary>
    /// A stocking summary has been submitted for Manager review.
    /// Reserved for the subsequent stocking summary workflow.
    /// </summary>
    SummarySubmitted = 3,

    /// <summary>
    /// The stocking workflow has been completed following
    /// successful Manager approval.
    /// Reserved for the subsequent stocking summary workflow.
    /// </summary>
    Completed = 4
}
