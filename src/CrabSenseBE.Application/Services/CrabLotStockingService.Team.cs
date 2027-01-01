using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    public async Task<ApiResponse<CrabLotStockingAssignmentDto>> UpdateStockingTeamAsync(
        Guid crabLotId, UpdateStockingTeamRequest request, CancellationToken ct = default)
    {
        if (request.FarmingAreaId == Guid.Empty || request.StaffUserIds is null ||
            request.StaffUserIds.Any(x => x == Guid.Empty) ||
            request.StaffUserIds.Distinct().Count() != request.StaffUserIds.Length ||
            (request.Reason?.Length ?? 0) > 1000 || request.ExpectedAssignmentVersion is null)
            throw AppException.BadRequest("Thông tin phân công không hợp lệ.");
        var version = CrabLotStockingRequestValidator.RequireExpectedLotVersion(request.ExpectedLotVersion);
        Guid[] added = [], removed = [];
        var response = await ExecuteStockingMutationAsync(async token =>
        {
            var context = await _authorizationGuard.RequireResponsibleManagerAsync(crabLotId, token, allowActive: true);
            var lot = context.Lot;
            EnsureExpectedLotVersion(lot, version);
            var assignment = await _authorizationGuard.FindExistingAssignmentAsync(context, token, request.FarmingAreaId)
                ?? throw AppException.NotFound("Stocking assignment");
            if (assignment.FarmingAreaId != request.FarmingAreaId)
                throw AppException.Conflict("Khu phân công đã thay đổi.");
            EnsureExpectedAssignmentVersion(assignment, request.ExpectedAssignmentVersion.Value);
            if (assignment.Status is not (CrabLotStockingAssignmentStatus.Assigned or CrabLotStockingAssignmentStatus.InProgress))
                throw AppException.Conflict("Không thể đổi nhân viên khi đang duyệt hoặc đã hoàn tất.");
            if (await _uow.CrabLotStockingSummaries.AnyAsync(s => s.CrabLotId == crabLotId, token))
                throw AppException.Conflict("Đã có tổng kết. Vui lòng xử lý tổng kết trước khi đổi nhân viên.");
            foreach (var id in request.StaffUserIds)
                await _authorizationGuard.RequireEligibleStaffAsync(context, id, request.FarmingAreaId, token);
            var old = assignment.ActiveStaffUserIds ?? [assignment.AssignedStaffUserId];
            if (request.StaffUserIds.Contains(context.Manager.Id) && !old.Contains(context.Manager.Id))
            {
                if (request.StaffUserIds.Length != 1)
                    throw AppException.BadRequest("Hãy chọn tự thả cua hoặc phân công nhân viên.");
                EnsureManagerTakeoverAllowed(assignment, DateTime.UtcNow);
            }
            added = request.StaffUserIds.Except(old).ToArray();
            removed = old.Except(request.StaffUserIds).ToArray();
            if (added.Length > 0 || removed.Length > 0)
            {
                var now = DateTime.UtcNow;
                assignment.UpdateStaffTeam(lot, context.Manager.Id, request.StaffUserIds, now, true);
                MarkStockingLotMutation(lot, now);
                await WriteStockingAuditAsync(context.Manager.Id, "UpdateCrabLotStockingTeam", lot, assignment,
                    $"Added={string.Join(",", added)}; Removed={string.Join(",", removed)}; Reason={request.Reason}", token);
                await _uow.SaveChangesAsync(token);
            }
            return ApiResponse<CrabLotStockingAssignmentDto>.Ok(MapAssignment(assignment));
        }, ct);
        if (response.Success && response.Data is { } data && _notifications is not null)
        {
            foreach (var (ids, code, message) in new[] {
                (added, NotificationTypeCodes.AssignmentAssigned, "Bạn được phân công thả cua"),
                (removed, NotificationTypeCodes.AssignmentChanged, "Bạn đã được thu hồi phân công thả cua") })
            {
                if (ids.Length == 0) continue;
                try
                {
                    await _notifications.NotifyAsync(code, message + " cho lô " + crabLotId + ".",
                        areaId: data.FarmingAreaId, tokens: new Dictionary<string, string?> {
                            ["lotId"] = crabLotId.ToString(), ["assignmentId"] = data.Id.ToString(),
                            ["screen"] = "scheduled_tasks", ["resourceType"] = "crab_lot_stocking",
                            ["targetType"] = "crab_lot_stocking", ["targetId"] = crabLotId.ToString()
                        }, ct: CancellationToken.None, recipientUserIds: ids);
                }
                catch (Exception ex) { _logger?.LogError(ex, "Failed to notify stocking team for {LotId}", crabLotId); }
            }
        }
        return response;
    }

    private static void EnsureManagerTakeoverAllowed(
        CrabSenseBE.Domain.Entities.CrabLotStockingAssignment assignment, DateTime now)
    {
        if (assignment.Status != CrabLotStockingAssignmentStatus.Assigned ||
            assignment.StartedAt.HasValue)
            throw AppException.Conflict("Khu đã bắt đầu thả cua.");
        if (now - assignment.AssignedAt < TimeSpan.FromMinutes(10))
            throw AppException.Conflict("Chỉ có thể tự thả cua sau 10 phút phân công.");
    }

    private async Task NotifyStockingTeammatesAsync(
        string type, string message, Guid assignmentId, Guid areaId,
        IReadOnlyCollection<Guid> staffIds, Guid actorId)
    {
        if (_notifications is null) return;
        var teammates = staffIds.Where(id => id != actorId).ToArray();
        if (teammates.Length == 0) return;

        try
        {
            await _notifications.NotifyAsync(type, message, areaId: areaId,
                tokens: new Dictionary<string, string?>
                {
                    ["targetType"] = "crab_lot_stocking_assignment",
                    ["targetId"] = assignmentId.ToString()
                },
                ct: CancellationToken.None, recipientUserIds: teammates);
        }
        catch (Exception error)
        {
            _logger?.LogError(error, "Failed to notify stocking teammates of {EventType} for {AssignmentId}",
                type, assignmentId);
        }
    }
}
