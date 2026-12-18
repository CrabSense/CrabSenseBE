using CrabSenseBE.Application.DTOs.Farm;

namespace CrabSenseBE.Application.Common;

/// <summary>Validates a declared allocation plan before a lot is created.</summary>
public static class CrabLotAreaPlanValidator
{
    public static void Validate(IReadOnlyList<CrabLotAreaPlanDto>? plan,
        IReadOnlyCollection<Guid> areaIds, int quantity)
    {
        if (plan is null) return;
        if (plan.Count == 0 || plan.Any(item => item is null || item.FarmingAreaId == Guid.Empty || item.Quantity <= 0) ||
            plan.Select(item => item.FarmingAreaId).Distinct().Count() != plan.Count ||
            !plan.Select(item => item.FarmingAreaId).ToHashSet().SetEquals(areaIds) ||
            plan.Sum(item => (long)item.Quantity) != quantity)
            throw AppException.BadRequest("Kế hoạch phân bổ phải có số lượng dương cho từng khu và tổng bằng số cua khai báo.");
    }
}
