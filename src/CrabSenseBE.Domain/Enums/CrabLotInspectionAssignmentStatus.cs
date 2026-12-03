namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Represents the lifecycle of a crab lot inspection assignment.
/// </summary>
public enum CrabLotInspectionAssignmentStatus
{
    /// <summary>
    /// The inspection has been assigned but has not been completed.
    /// </summary>
    Assigned = 1,

    /// <summary>
    /// The inspection assignment has been completed
    /// with an accepted inspection report.
    /// </summary>
    Completed = 2
}
