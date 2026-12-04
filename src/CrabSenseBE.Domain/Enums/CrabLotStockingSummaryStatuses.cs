namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Defines the working lifecycle state of a stocking summary.
///
/// This state is independent from CrabLot workflow status
/// and CrabLotStockingAssignmentStatus.
/// </summary>
public static class CrabLotStockingSummaryStatuses
{
    /// <summary>
    /// A generated working summary that has not been
    /// submitted for Manager approval.
    /// </summary>
    public const string Draft = "Draft";
}
