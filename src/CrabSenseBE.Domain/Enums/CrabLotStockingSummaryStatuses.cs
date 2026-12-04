namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Defines the lifecycle state of a stocking summary.
/// This state is independent from the crab lot and
/// stocking assignment workflow statuses.
/// </summary>
public static class CrabLotStockingSummaryStatuses
{
    public const string Draft = "Draft";

    public const string Submitted = "Submitted";

    public const string Approved = "Approved";

    public const string Rejected = "Rejected";

    public static bool IsValid(string? status) =>
        status is Draft or Submitted or Approved or Rejected;

    public static bool IsTerminal(string? status) =>
        status is Approved or Rejected;

    public static bool CanTransition(
        string? currentStatus,
        string? nextStatus) =>
        (currentStatus, nextStatus) switch
        {
            (Draft, Submitted) => true,
            (Submitted, Approved) => true,
            (Submitted, Rejected) => true,
            _ => false
        };
}
