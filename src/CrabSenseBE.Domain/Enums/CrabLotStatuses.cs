namespace CrabSenseBE.Domain.Enums;

/// <summary>
/// Canonical persisted statuses for the crab lot inbound
/// and stocking workflow.
/// </summary>
public static class CrabLotStatuses
{
    public const string Pending = "Pending";
    public const string Allocating = "Allocating";
    public const string PendingApproval = "PendingApproval";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    /// <summary>
    /// Determines whether the supplied value represents
    /// a canonical workflow status.
    /// </summary>
    public static bool IsValid(string? status) =>
        status is Pending
            or Allocating
            or PendingApproval
            or Completed
            or Cancelled;

    /// <summary>
    /// Determines whether the workflow has reached
    /// a terminal status.
    /// </summary>
    public static bool IsTerminal(string? status) =>
        Normalize(status) is Completed or Cancelled;

    /// <summary>
    /// Normalizes supported canonical and legacy status values.
    /// Unknown values are not converted to Pending.
    /// </summary>
    public static string? Normalize(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return null;

        var key = status.Trim()
            .ToLowerInvariant()
            .Replace(" ", "", StringComparison.Ordinal);

        return key switch
        {
            "pending" or
            "choxuly" or
            "chờxửlý" => Pending,

            "allocating" or
            "inprogress" or
            "dangphanhop" or
            "đangphânhộp" => Allocating,

            "pendingapproval" => PendingApproval,

            "completed" or
            "done" or
            "hoantat" or
            "đãhoàntất" => Completed,

            "cancelled" or
            "canceled" or
            "dahuy" or
            "đãhủy" => Cancelled,

            _ => null
        };
    }
}
