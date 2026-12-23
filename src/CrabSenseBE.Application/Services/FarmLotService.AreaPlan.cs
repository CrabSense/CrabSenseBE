using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public partial class FarmLotService
{
    public Task<ApiResponse<CrabLotDto>> AdjustAreaPlanAsync(
        Guid id, AdjustCrabLotAreaPlanRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        return _uow.ExecuteSerializableAsync(async token =>
        {
            var lot = await _uow.CrabLots.GetByIdAsync(id, token) ?? throw AppException.NotFound("CrabLot");
            var links = await LoadLinksAsync(token);
            await EnsureLotManageAsync(links, id, token);
            if (!req.ExpectedLotVersion.HasValue || req.ExpectedLotVersion != lot.ConcurrencyVersion)
                throw AppException.Conflict("Lô đã thay đổi. Vui lòng tải lại.");
            if (lot.ClosedAt.HasValue || lot.Status is not (CrabLotStatuses.Pending or CrabLotStatuses.Allocating))
                throw AppException.Conflict("Không thể điều chỉnh kế hoạch ở trạng thái hiện tại.");
            if (lot.Status == CrabLotStatuses.Allocating ||
                await _uow.CrabLotAreaInspections.AnyAsync(x => x.CrabLotId == id && x.Disposition != null, token))
                throw AppException.Conflict("Đã chốt kiểm tra. Không thể điều chỉnh kế hoạch phân bổ.");
            if (await _uow.CrabLotStockingSummaries.AnyAsync(x => x.CrabLotId == id, token))
                throw AppException.Conflict("Lô đã có tổng kết. Vui lòng xử lý tổng kết trước.");
            var areaLinks = (await _uow.CrabLotAreas.FindAsync(x => x.CrabLotId == id, token)).ToArray();
            var ids = areaLinks.Select(x => x.FarmingAreaId).ToArray();
            if (req.AreaPlan is null || ids.Length == 0 || areaLinks.Any(x => !x.PlannedQuantity.HasValue))
                throw AppException.Conflict("Lô chưa có kế hoạch phân bổ hợp lệ.");
            var assignments = (await _uow.CrabLotStockingAssignments.FindAsync(x => x.CrabLotId == id, token)).ToArray();
            var crabs = (await _uow.Crabs.FindAsync(x => x.CrabLotId == id, token)).ToArray();
            if (crabs.Any(x => !x.InitialStockingAssignmentId.HasValue ||
                !assignments.Any(a => a.Id == x.InitialStockingAssignmentId)))
                throw AppException.Conflict("Có cua chưa xác định được phân công.");
            var capacity = await CrabLotImportCapacity.ReadAsync(_uow, ids, id, token);
            var targetTotal = lot.Status == CrabLotStatuses.Allocating
                ? (await new CrabLotAcceptedInspectionResolver(_uow).ResolveAsync(lot, token)).TargetQuantity
                : lot.Quantity;
            var effectiveCapacity = capacity.Select(c => new CrabLotAreaCapacityDto(c.FarmingAreaId,
                checked(c.AvailableQuantity + crabs.Count(crab => assignments.Any(a =>
                    a.Id == crab.InitialStockingAssignmentId && a.FarmingAreaId == c.FarmingAreaId))))).ToList();
            var plan = CrabLotImportCapacity.ValidatePlan(effectiveCapacity, targetTotal, req.AreaPlan);
            var targets = plan.ToDictionary(x => x.FarmingAreaId, x => x.Quantity);
            if (assignments.Any(a => !targets.ContainsKey(a.FarmingAreaId)))
                throw AppException.Conflict("Không thể bỏ khu đã có phân công.");
            var now = DateTime.UtcNow;
            foreach (var a in assignments)
            {
                var registered = crabs.Count(c => c.InitialStockingAssignmentId == a.Id);
                var target = targets[a.FarmingAreaId];
                if (target < registered)
                    throw AppException.Conflict("Số phân bổ không được thấp hơn số cua đã đăng ký.");
                if (target != a.TargetQuantity)
                {
                    try { a.AdjustTargetQuantity(target, registered, now); }
                    catch (InvalidOperationException e) { throw AppException.Conflict(e.Message); }
                }
            }
            foreach (var link in areaLinks)
                link.PlannedQuantity = targets.TryGetValue(link.FarmingAreaId, out var qty) ? qty : null;
            if (lot.ConcurrencyVersion == uint.MaxValue) throw AppException.Conflict("Phiên bản lô đã hết giới hạn.");
            lot.ConcurrencyVersion++;
            lot.UpdatedAt = now;
            await ConfigAudit.WriteAsync(_uow, (await _areas.CurrentUserAsync(token))?.Id,
                "AdjustCrabLotAreaPlan", "CrabLot", id, lot.LotCode, token);
            await _uow.SaveChangesAsync(token);
            var placed = await LoadPlacedCountsAsync(token);
            return ApiResponse<CrabLotDto>.Ok(MapLot(lot, placed, links) with {
                AreaPlan = plan, ConcurrencyVersion = lot.ConcurrencyVersion });
        }, ct);
    }
}
