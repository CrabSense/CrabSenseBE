namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Identifies how a crab lot inspection is performed.
/// </summary>
public enum CrabLotInspectionMode
{
    /// <summary>
    /// A Farm Manager performs the inspection directly.
    /// </summary>
    SelfInspection = 1,

    /// <summary>
    /// A Farm Staff member performs an assigned inspection
    /// subject to Farm Manager review.
    /// </summary>
    StaffInspection = 2
}
