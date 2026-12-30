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
            if (lot.ClosedAt.HasValue || lot.Status is not (CrabLotStatuses.Pending or CrabLotStatuses.PendingStocking))
                throw AppException.Conflict("Không thể chia số cua ở trạng thái hiện tại.");
            var afterInspection = lot.Status == CrabLotStatuses.PendingStocking;
            if (afterInspection && (await _uow.CrabLotAreaInspections.AnyAsync(x => x.CrabLotId == id, token) ||
                await _uow.CrabLotStockingAssignments.AnyAsync(x => x.CrabLotId == id, token)))
                throw AppException.Conflict("Không thể đổi phân bổ sau khi đã chốt theo khu hoặc phân công thả cua.");
            if (!afterInspection && await HasInspectionAssignmentAsync(id, token))
                throw AppException.Conflict("Hãy chốt kiểm tra trước khi phân bổ cua.");
            var total = afterInspection
                ? (await new CrabLotAcceptedInspectionResolver(_uow).ResolveAsync(lot, token)).TargetQuantity
                : lot.Quantity;
            var areaLinks = (await _uow.CrabLotAreas.FindAsync(x => x.CrabLotId == id, token)).ToArray();
            var ids = areaLinks.Select(x => x.FarmingAreaId).ToArray();
            if (req.AreaPlan is null || ids.Length == 0 ||
                (!afterInspection && areaLinks.Any(x => x.PlannedQuantity is null or 0)))
                throw AppException.Conflict("Lô chưa có kế hoạch phân bổ hợp lệ.");
            var capacity = await CrabLotImportCapacity.ReadAsync(_uow, ids, id, token);
            var plan = CrabLotImportCapacity.ValidatePlan(capacity, total, req.AreaPlan);
            var targets = plan.ToDictionary(x => x.FarmingAreaId, x => x.Quantity);
            if (!afterInspection && targets.Count != ids.Length)
                throw AppException.BadRequest("Mỗi khu đã chọn cần được phân ít nhất 1 con.");
            var now = DateTime.UtcNow;
            foreach (var link in areaLinks)
                link.PlannedQuantity = targets.GetValueOrDefault(link.FarmingAreaId);
            if (lot.ConcurrencyVersion == uint.MaxValue) throw AppException.Conflict("Phiên bản lô đã hết giới hạn.");
            lot.ConcurrencyVersion++;
            lot.UpdatedAt = now;
            await ConfigAudit.WriteAsync(_uow, (await _areas.CurrentUserAsync(token))?.Id,
                "AdjustCrabLotAreaPlan", "CrabLot", id, lot.LotCode, token);
            await _uow.SaveChangesAsync(token);
            var placed = await LoadPlacedCountsAsync(token);
            return ApiResponse<CrabLotDto>.Ok(MapLot(lot, placed, links) with {
                AreaPlan = areaLinks.Select(link => new CrabLotAreaPlanDto(link.FarmingAreaId, link.PlannedQuantity!.Value)).ToArray(),
                InboundStage = afterInspection ? "PENDING_ASSIGNMENT" : "PENDING_INSPECTION",
                StockingAreasTotal = afterInspection ? targets.Count : null,
                StockingAreasCompleted = afterInspection ? 0 : null,
                ConcurrencyVersion = lot.ConcurrencyVersion });
        }, ct);
    }
}
