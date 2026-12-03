using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Rules;

/// <summary>
/// Centralized domain rules for the crab lot inbound
/// and stocking workflow.
/// </summary>
public static class CrabLotWorkflowRules
{
    /// <summary>
    /// Determines whether a workflow status transition
    /// is structurally permitted.
    /// </summary>
    public static bool CanTransition(
        string? currentStatus,
        string? nextStatus)
    {
        var current = CrabLotStatuses.Normalize(currentStatus);
        var next = CrabLotStatuses.Normalize(nextStatus);

        if (current is null || next is null)
            return false;

        return (current, next) switch
        {
            (
                CrabLotStatuses.Pending,
                CrabLotStatuses.Allocating
            ) => true,

            (
                CrabLotStatuses.Pending,
                CrabLotStatuses.Cancelled
            ) => true,

            (
                CrabLotStatuses.Allocating,
                CrabLotStatuses.PendingApproval
            ) => true,

            (
                CrabLotStatuses.PendingApproval,
                CrabLotStatuses.Allocating
            ) => true,

            (
                CrabLotStatuses.PendingApproval,
                CrabLotStatuses.Completed
            ) => true,

            _ => false
        };
    }

    /// <summary>
    /// Determines whether an open crab lot permits
    /// the requested workflow transition.
    /// </summary>
    public static bool CanTransition(
        CrabLot lot,
        string? nextStatus)
    {
        ArgumentNullException.ThrowIfNull(lot);

        return lot.ClosedAt is null
            && CanTransition(lot.Status, nextStatus);
    }

    /// <summary>
    /// Determines whether stocking may be started
    /// based on the lot's current domain state.
    /// </summary>
    public static bool CanStartStocking(CrabLot lot)
    {
        ArgumentNullException.ThrowIfNull(lot);

        return lot.ClosedAt is null
            && lot.StockedAt is null
            && CrabLotStatuses.Normalize(lot.Status)
                == CrabLotStatuses.Allocating;
    }

    /// <summary>
    /// Determines whether the lot's current workflow state
    /// permits new crab registration.
    /// </summary>
    public static bool CanRegisterCrabs(CrabLot lot)
    {
        ArgumentNullException.ThrowIfNull(lot);

        return lot.ClosedAt is null
            && lot.StockedAt.HasValue
            && lot.StockedAt.Value != default
            && CrabLotStatuses.Normalize(lot.Status)
                == CrabLotStatuses.Allocating;
    }

    /// <summary>
    /// Determines whether the workflow has reached
    /// its successful completion state.
    /// </summary>
    public static bool IsCompleted(CrabLot lot)
    {
        ArgumentNullException.ThrowIfNull(lot);

        return CrabLotStatuses.Normalize(lot.Status)
            == CrabLotStatuses.Completed;
    }
}
