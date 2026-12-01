namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Represents the actual quality assessment of an inbound crab lot.
/// </summary>
public enum CrabLotInspectionResult
{
    /// <summary>
    /// The crab lot is accepted for subsequent stocking operations.
    /// </summary>
    Good = 1,

    /// <summary>
    /// The crab lot is rejected from the inbound and stocking workflow.
    /// </summary>
    Bad = 2
}
