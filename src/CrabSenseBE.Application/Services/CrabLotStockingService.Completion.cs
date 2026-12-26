using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    public async Task CompleteStockingAreaAsync(Guid lotId, uint lotVersion,
        long assignmentVersion, CancellationToken ct = default)
    {
        var completed = await ExecuteStockingMutationAsync(async token =>
        {
            var context = await _authorizationGuard.RequireActiveAssignedStaffAsync(lotId, token);
            var lot = context.Lot;
            var assignment = context.Assignment;
            EnsureExpectedLotVersion(lot, CrabLotStockingRequestValidator.RequireExpectedLotVersion(lotVersion));
            EnsureExpectedAssignmentVersion(assignment, assignmentVersion);
            var decision = await GetShortfallDecisionAsync(assignment.Id, token);
            var progress = await LoadRegistrationProgressAsync(lotId,
                decision?.TargetQuantity ?? assignment.TargetQuantity, token, assignment.Id);
            if (progress.RemainingQuantity != 0)
                throw AppException.Conflict("Cần phân đủ cua vào hộp trước khi xác nhận.");

            var assignments = await _uow.CrabLotStockingAssignments.FindAsync(a => a.CrabLotId == lotId, token);
            var now = DateTime.UtcNow;
            // Existing drafts may still contain planned boxes from before direct stocking.
            await ActivateApprovedStockingBoxesAsync(lotId, assignment.Id, assignment.FarmingAreaId,
                context.Staff.Id, now, token, "STOCKING_AREA_CONFIRMED");
            assignment.ConfirmAreaCompletion(lot, context.Staff.Id, now);
            var lotDone = assignments.Count(a => a.Id == assignment.Id ||
                a.Status == CrabLotStockingAssignmentStatus.Completed) == assignments.Count() &&
                assignments.Sum(a => (long)a.TargetQuantity) == context.Eligibility.TargetQuantity;
            if (lotDone) lot.Status = CrabLotStatuses.Completed;
            MarkStockingLotMutation(lot, now);
            await WriteStockingAuditAsync(context.Staff.Id, "ConfirmStockingAreaCompletion",
                lot, assignment, $"LotCompleted={lotDone}", token);
            await _uow.SaveChangesAsync(token);
            return ApiResponse<(bool LotDone, Guid ManagerId, Guid AreaId, string LotCode)>
                .Ok((lotDone, context.ResponsibleManager.Id, assignment.FarmingAreaId, lot.LotCode));
        }, ct);

        var result = completed.Data;
        if (_notifications is null) return;
        try
        {
            var areaName = (await _uow.FarmingAreas.GetByIdAsync(result.AreaId, CancellationToken.None))?.Name;
            var area = string.IsNullOrWhiteSpace(areaName) ? "Khu được phân công" : areaName;
            var message = result.LotDone
                ? $"{area} đã hoàn thành thả cua. Lô {result.LotCode} đã phân hộp xong."
                : $"{area} đã hoàn thành thả cua cho lô {result.LotCode}.";
            await _notifications.NotifyAsync(NotificationTypeCodes.CrabLotStockingCompleted,
                message,
                areaId: result.AreaId,
                tokens: new Dictionary<string, string?>
                {
                    ["lotId"] = lotId.ToString(), ["lotCode"] = result.LotCode,
                    ["areaName"] = area, ["lotCompleted"] = result.LotDone ? "true" : "false",
                    ["targetType"] = "crab_lot_stocking", ["targetId"] = lotId.ToString()
                },
                ct: CancellationToken.None, recipientUserIds: [result.ManagerId]);
        }
        catch (Exception error)
        {
            _logger?.LogError(error, "Failed to notify manager of completed stocking for {LotId}", lotId);
        }
    }
}

