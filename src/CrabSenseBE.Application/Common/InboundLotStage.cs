using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

internal static class InboundLotStage
{
    internal static HashSet<Guid> RequiredAreas(
        IReadOnlyList<CrabLotAreaPlanDto>? plan,
        IEnumerable<CrabLotStockingAssignment> assignments,
        int? acceptedQuantity)
    {
        var allocated = plan?.Where(area => area.Quantity > 0).ToArray() ?? [];
        if (acceptedQuantity > 0 && allocated.Sum(area => (long)area.Quantity) == acceptedQuantity)
            return allocated.Select(area => area.FarmingAreaId).ToHashSet();

        return assignments.Where(assignment => assignment.TargetQuantity > 0)
            .Select(assignment => assignment.FarmingAreaId).ToHashSet();
    }

    internal static string? Resolve(
        string status,
        IReadOnlyList<CrabLotAreaPlanDto>? plan = null,
        IEnumerable<CrabLotStockingAssignment>? assignments = null,
        int? acceptedQuantity = null)
    {
        var current = CrabLotStatuses.Normalize(status);
        var tasks = assignments?.ToArray() ?? [];
        if (current == CrabLotStatuses.PendingStocking)
            return RequiredAreas(plan, tasks, acceptedQuantity).Count > 0
                ? "PENDING_ASSIGNMENT" : "PENDING_ALLOCATION";

        if (current == CrabLotStatuses.Allocating)
        {
            if (tasks.Length == 0 || tasks.Any(task => task.StartedAt.HasValue ||
                task.Status is CrabLotStockingAssignmentStatus.InProgress or CrabLotStockingAssignmentStatus.Completed))
                return "STOCKING_IN_PROGRESS";

            var assigned = tasks.Where(task => task.ActiveStaffUserIds?.Length != 0)
                .Select(task => task.FarmingAreaId).ToHashSet();
            var required = RequiredAreas(plan, tasks, acceptedQuantity);
            return required.IsSubsetOf(assigned) && tasks.Sum(task => (long)task.TargetQuantity) == acceptedQuantity
                ? "PENDING_STOCKING" : "PENDING_ASSIGNMENT";
        }

        return current switch
        {
            CrabLotStatuses.Pending => "PENDING_INSPECTION",
            CrabLotStatuses.Completed => "COMPLETED",
            CrabLotStatuses.Cancelled => "CANCELLED",
            _ => null
        };
    }
}
