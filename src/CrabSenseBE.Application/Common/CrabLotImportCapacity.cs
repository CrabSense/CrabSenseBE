using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

public record CrabLotAreaCapacityDto(Guid FarmingAreaId, int AvailableQuantity, int TotalBoxCount = 0);

internal static class CrabLotImportCapacity
{
    // Called inside the mutation transaction when reserving capacity.
    internal static async Task<List<CrabLotAreaCapacityDto>> ReadAsync(
        IUnitOfWork uow, IReadOnlyCollection<Guid> areaIds, Guid? excludingLotId,
        CancellationToken ct)
    {
        var ids = areaIds.ToHashSet();
        var lots = (await uow.CrabLots.FindAsync(l =>
            l.Status != CrabLotStatuses.Completed && l.Status != CrabLotStatuses.Cancelled, ct))
            .Where(l => l.Id != excludingLotId).ToDictionary(l => l.Id);
        var lotIds = lots.Keys.ToArray();
        var links = (await uow.CrabLotAreas.FindAsync(a => ids.Contains(a.FarmingAreaId), ct))
            .Where(a => lots.ContainsKey(a.CrabLotId)).ToList();
        var plannedLotIds = (await uow.CrabLotAreas.FindAsync(
            a => a.PlannedQuantity.HasValue && lotIds.Contains(a.CrabLotId), ct))
            .Select(a => a.CrabLotId).ToHashSet();
        var assignments = (await uow.CrabLotStockingAssignments.FindAsync(
            a => lotIds.Contains(a.CrabLotId), ct))
            .GroupBy(a => a.CrabLotId).ToDictionary(g => g.Key, g => g.ToList());
        var placed = (await uow.Crabs.FindAsync(c => lotIds.Contains(c.CrabLotId) && c.BoxId.HasValue, ct))
            .ToList();
        var placedByAssignment = placed.Where(c => c.InitialStockingAssignmentId.HasValue)
            .GroupBy(c => c.InitialStockingAssignmentId!.Value).ToDictionary(g => g.Key, g => g.Count());
        var legacyPlaced = placed.Where(c => !c.InitialStockingAssignmentId.HasValue)
            .GroupBy(c => c.CrabLotId).ToDictionary(g => g.Key, g => g.Count());
        var guard = new CrabLotStockingCapacityGuard(uow);
        var result = new List<CrabLotAreaCapacityDto>();
        foreach (var area in ids.OrderBy(id => id))
        {
            var boxes = await guard.GetAvailableBoxesAsync(area, null, ct, includePlanned: true);
            long reserved = 0;
            foreach (var link in links.Where(l => l.FarmingAreaId == area))
            {
                var areaAssignment = assignments.GetValueOrDefault(link.CrabLotId)?
                    .SingleOrDefault(a => a.FarmingAreaId == area);
                var used = areaAssignment is null ? 0 : placedByAssignment.GetValueOrDefault(areaAssignment.Id);
                // An unlinked historical registration can only be attributed when
                // the lot has exactly one assignment.
                if (areaAssignment is not null && assignments[link.CrabLotId].Count == 1)
                    used += legacyPlaced.GetValueOrDefault(link.CrabLotId);
                if (link.PlannedQuantity is int planned)
                    reserved += Math.Max(0, planned - used);
                else if (plannedLotIds.Contains(link.CrabLotId))
                    continue;
                else if (areaAssignment is not null)
                    reserved += Math.Max(0, areaAssignment.TargetQuantity - used);
                else if (!assignments.ContainsKey(link.CrabLotId))
                {
                    // Historical links without a reliable split remain conservative.
                    reserved += lots[link.CrabLotId].Quantity;
                }
            }
            var rowIds = (await uow.FarmingRows.FindAsync(row => row.FarmingAreaId == area, ct))
                .Select(row => row.Id).ToArray();
            var total = (await uow.Boxes.FindAsync(box => rowIds.Contains(box.FarmingRowId), ct)).Count();
            result.Add(new(area, (int)Math.Max(0L, boxes.Count - reserved), total));
        }
        return result;
    }

    // The current stocking workflow supports one execution area per lot.
    internal static List<CrabLotAreaPlanDto> Allocate(
        IReadOnlyList<CrabLotAreaCapacityDto> capacity, int quantity)
    {
        var area = capacity.OrderBy(c => c.FarmingAreaId)
            .FirstOrDefault(c => c.AvailableQuantity >= quantity);
        if (area is null)
        {
            long total = capacity.Sum(c => (long)c.AvailableQuantity);
            throw AppException.Conflict(total < quantity
                ? $"Thiếu {quantity - total} hộp trong các khu đã chọn."
                : "Tổng sức chứa đủ nhưng chưa có một khu đủ hộp cho cả lô. Luồng thả cua hiện chỉ hỗ trợ một khu mỗi lô.");
        }
        return [new(area.FarmingAreaId, quantity)];
    }

    // Proportional allocation with largest remainders. IDs break ties only.
    internal static List<CrabLotAreaPlanDto> AllocateMultiArea(
        IReadOnlyList<CrabLotAreaCapacityDto> capacity, int quantity)
    {
        if (quantity <= 0 || capacity.Any(c => c.AvailableQuantity < 0) ||
            capacity.Select(c => c.FarmingAreaId).Distinct().Count() != capacity.Count)
            throw AppException.BadRequest("Kế hoạch phân bổ không hợp lệ.");
        long total = capacity.Sum(c => (long)c.AvailableQuantity);
        if (total < quantity)
            throw AppException.Conflict($"Thiếu {quantity - total} hộp trong các khu đã chọn.");
        var shares = capacity.Where(c => c.AvailableQuantity > 0).Select(c =>
        {
            long numerator = (long)c.AvailableQuantity * quantity;
            return new { c.FarmingAreaId, Quantity = (int)(numerator / total),
                Remainder = numerator % total };
        }).OrderByDescending(c => c.Remainder).ThenBy(c => c.FarmingAreaId).ToList();
        int remaining = quantity - shares.Sum(c => c.Quantity);
        return shares.Select((c, i) => new CrabLotAreaPlanDto(c.FarmingAreaId,
                c.Quantity + (i < remaining ? 1 : 0)))
            .Where(c => c.Quantity > 0).OrderBy(c => c.FarmingAreaId).ToList();
    }

    internal static List<CrabLotAreaPlanDto> ValidatePlan(
        IReadOnlyList<CrabLotAreaCapacityDto> capacity, int quantity,
        IReadOnlyList<CrabLotAreaPlanDto> plan)
    {
        var available = capacity.ToDictionary(c => c.FarmingAreaId, c => c.AvailableQuantity);
        if (quantity <= 0 || plan.Count == 0 ||
            plan.Select(p => p.FarmingAreaId).Distinct().Count() != plan.Count ||
            plan.Any(p => p.Quantity <= 0 || !available.TryGetValue(p.FarmingAreaId, out var n) || p.Quantity > n) ||
            plan.Sum(p => (long)p.Quantity) != quantity)
            throw AppException.Conflict("Phân bổ phải đúng số cua và không vượt sức chứa từng khu.");
        return plan.OrderBy(p => p.FarmingAreaId).ToList();
    }
}
