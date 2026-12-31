using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public sealed partial class CrabLotStockingService
{
    private const string ShortfallReported = "StockingShortfallReported";

    private const string ShortfallApproved = "StockingShortfallApproved";

    public sealed record ShortfallRequest(Guid Id, int MissingQuantity, string Reason,
        string? ReportedByName, DateTime ReportedAt);
    public sealed record ShortfallDecision(Guid ReportId, int TargetQuantity);

    public sealed record ShortfallHistoryEntry(Guid ReportId, string? Reason,
        int PreviousTargetQuantity, int TargetQuantity, Guid ApprovedByUserId,
        string? ApprovedByName, DateTime ApprovedAt,
        string? ReportedByName = null, DateTime? ReportedAt = null);

    public Task<ApiResponse<IReadOnlyList<ShortfallHistoryEntry>>> GetStockingShortfallHistoryAsync(
        Guid lotId, Guid areaId, CancellationToken ct)
        => ExecuteStockingReadAsync(async token =>
        {
            var context = await _readAuthorizationGuard.RequireReadAccessAsync(lotId, token, areaId);
            if (!context.IsResponsibleManager) throw AppException.Forbidden("Không có quyền xem lịch sử duyệt báo thiếu.");
            var assignment = context.Assignment;
            var logs = await _uow.OperationLogs.FindAsync(log => log.EntityId == assignment.Id &&
                log.EntityType == "CrabLotStockingAssignment" && log.Action == ShortfallApproved, token);
            var history = new List<ShortfallHistoryEntry>();
            var previousTarget = assignment.TargetQuantity;
            // Each approval strictly reduces the target, including records with tied timestamps.
            foreach (var (log, decision) in logs.Select(log => (log,
                JsonSerializer.Deserialize<ShortfallDecision>(log.Details!)!))
                .OrderByDescending(item => item.Item2.TargetQuantity))
            {
                var source = await _uow.OperationLogs.GetByIdAsync(decision.ReportId, token);
                var report = source?.EntityId == lotId && source.EntityType == "CrabLot" &&
                    source.Action == ShortfallReported && source.Details != null
                    ? JsonSerializer.Deserialize<ShortfallReport>(source.Details) : null;
                var approver = await _uow.Users.GetByIdAsync(log.UserId, token);
                var matchingSource = report?.AssignmentId == assignment.Id ? source : null;
                var reporter = matchingSource is null
                    ? null
                    : await _uow.Users.GetByIdAsync(matchingSource.UserId, token);
                history.Add(new ShortfallHistoryEntry(decision.ReportId,
                    matchingSource is null ? null : report?.Reason,
                    previousTarget, decision.TargetQuantity, log.UserId, approver?.FullName, log.CreatedAt,
                    reporter?.FullName, matchingSource?.CreatedAt));
                previousTarget = decision.TargetQuantity;
            }
            history.Reverse();
            return ApiResponse<IReadOnlyList<ShortfallHistoryEntry>>.Ok(history);
        }, ct);

    private async Task<ShortfallDecision[]> GetShortfallDecisionsAsync(Guid assignmentId, CancellationToken ct)
    {
        var records = await _uow.OperationLogs.FindAsync(log => log.EntityId == assignmentId &&
            log.EntityType == "CrabLotStockingAssignment" && log.Action == ShortfallApproved, ct);
        return records.Select(log => JsonSerializer.Deserialize<ShortfallDecision>(log.Details!)!).ToArray();
    }

    private async Task<ShortfallDecision?> GetShortfallDecisionAsync(Guid assignmentId, CancellationToken ct)
        => (await GetShortfallDecisionsAsync(assignmentId, ct)).MinBy(decision => decision.TargetQuantity);

    private async Task<bool> HasPendingShortfallAsync(Guid lotId, Guid assignmentId,
        int originalTarget, int currentTarget, int remaining, CancellationToken ct)
    {
        if (remaining <= 0) return false;

        var rows = await _uow.OperationLogs.FindAsync(log => log.EntityId == lotId &&
            log.EntityType == "CrabLot" && log.Action == ShortfallReported, ct);
        return rows.Select(row => JsonSerializer.Deserialize<ShortfallReport>(row.Details!))
            .Any(report => report is not null && report.AssignmentId == assignmentId &&
                (report.ReportedTarget ?? originalTarget) == currentTarget &&
                report.MissingQuantity > 0 && report.MissingQuantity <= remaining);
    }

    public async Task<ApiResponse<IReadOnlyList<ShortfallRequest>>> GetStockingShortfallsAsync(
        Guid lotId, Guid areaId, CancellationToken ct)
    {
        var context = await _readAuthorizationGuard.RequireReadAccessAsync(lotId, ct, areaId);
        if (!context.IsResponsibleManager) throw AppException.Forbidden("Không có quyền duyệt báo thiếu.");
        if (context.Assignment.Status != CrabLotStockingAssignmentStatus.InProgress)
            return ApiResponse<IReadOnlyList<ShortfallRequest>>.Ok([]);

        var rows = await _uow.OperationLogs.FindAsync(log => log.EntityId == lotId &&
            log.EntityType == "CrabLot" && log.Action == ShortfallReported, ct);
        var decisions = await GetShortfallDecisionsAsync(context.Assignment.Id, ct);
        var approvedIds = decisions.Select(decision => decision.ReportId).ToHashSet();
        var target = decisions.MinBy(decision => decision.TargetQuantity)?.TargetQuantity ??
            context.Assignment.TargetQuantity;
        var pending = rows.Select(row => (row.Id, row.UserId, row.CreatedAt,
                Report: JsonSerializer.Deserialize<ShortfallReport>(row.Details!)))
            .Where(row => row.Report?.AssignmentId == context.Assignment.Id &&
                !approvedIds.Contains(row.Id) &&
                (row.Report!.ReportedTarget ?? context.Assignment.TargetQuantity) == target)
            .OrderByDescending(row => row.CreatedAt)
            .ToArray();
        if (pending.Length == 0)
            return ApiResponse<IReadOnlyList<ShortfallRequest>>.Ok([]);

        var reporterIds = pending.Select(row => row.UserId).Distinct().ToArray();
        var reporters = (await _uow.Users.FindAsync(user => reporterIds.Contains(user.Id), ct))
            .ToDictionary(user => user.Id);
        var requests = pending.Select(row => new ShortfallRequest(row.Id, row.Report!.MissingQuantity,
            row.Report.Reason, reporters.GetValueOrDefault(row.UserId)?.FullName, row.CreatedAt)).ToArray();
        return ApiResponse<IReadOnlyList<ShortfallRequest>>.Ok(requests);
    }

    public async Task<ApiResponse<ShortfallDecision>> ApproveStockingShortfallAsync(
        Guid lotId, Guid areaId, Guid reportId, uint lotVersion, long assignmentVersion, CancellationToken ct)
    {
        var committed = await ExecuteStockingMutationAsync(async token =>
        {
            var context = await _readAuthorizationGuard.RequireReadAccessAsync(lotId, token, areaId);
            if (!context.IsResponsibleManager) throw AppException.Forbidden("Không có quyền duyệt báo thiếu.");
            var lot = context.Lot;
            var assignment = context.Assignment;
            EnsureExpectedLotVersion(lot, lotVersion);
            EnsureExpectedAssignmentVersion(assignment, assignmentVersion);
            if (lot.Status != CrabLotStatuses.Allocating || lot.ClosedAt != null ||
                assignment.Status != CrabLotStockingAssignmentStatus.InProgress)
                throw AppException.Conflict("Khu không còn nhận quyết định điều chỉnh.");

            var row = await _uow.OperationLogs.GetByIdAsync(reportId, token);
            var report = row?.EntityId == lotId && row.EntityType == "CrabLot" && row.Action == ShortfallReported &&
                row.Details != null ? JsonSerializer.Deserialize<ShortfallReport>(row.Details) : null;
            if (report?.AssignmentId != assignment.Id)
                throw AppException.NotFound("Stocking shortfall report");

            var decisions = await GetShortfallDecisionsAsync(assignment.Id, token);
            if (decisions.Any(decision => decision.ReportId == reportId))
                throw AppException.Conflict("Báo thiếu đã được duyệt.");
            var target = decisions.MinBy(decision => decision.TargetQuantity)?.TargetQuantity ?? assignment.TargetQuantity;
            if ((report.ReportedTarget ?? assignment.TargetQuantity) != target)
                throw AppException.Conflict("Chỉ tiêu khu đã thay đổi. Nhân viên cần gửi báo thiếu mới.");

            var progress = await LoadRegistrationProgressAsync(lotId, target, token, assignment.Id);
            if (report.MissingQuantity <= 0 || report.MissingQuantity > progress.RemainingQuantity)
                throw AppException.Conflict("Số báo thiếu vượt số cua còn lại. Hãy tải lại và kiểm tra báo thiếu.");

            var decision = new ShortfallDecision(reportId, target - report.MissingQuantity);
            await ConfigAudit.WriteAsync(_uow, context.Actor.Id, ShortfallApproved,
                "CrabLotStockingAssignment", assignment.Id, JsonSerializer.Serialize(decision), token);
            MarkStockingLotMutation(lot, DateTime.UtcNow);
            await _uow.SaveChangesAsync(token);
            return ApiResponse<(ShortfallDecision Decision, Guid AssignmentId, string LotCode,
                int Remaining, Guid[] StaffIds)>.Ok((decision, assignment.Id, lot.LotCode,
                    decision.TargetQuantity - progress.RegisteredQuantity,
                    assignment.ActiveStaffUserIds ?? [assignment.AssignedStaffUserId]));
        }, ct);

        var result = committed.Data;
        if (_notifications is not null && result.StaffIds.Length > 0)
        {
            try
            {
                await _notifications.NotifyAsync(NotificationTypeCodes.CrabLotStockingShortfallApproved,
                    $"Quản lý đã duyệt báo thiếu cho lô {result.LotCode}. Chỉ tiêu mới: {result.Decision.TargetQuantity} con. Còn phải thả: {result.Remaining} con.",
                    areaId: areaId,
                    tokens: new Dictionary<string, string?>
                    {
                        ["lotCode"] = result.LotCode,
                        ["lotId"] = lotId.ToString(),
                        ["assignmentId"] = result.AssignmentId.ToString(),
                        ["targetType"] = "crab_lot_stocking_assignment",
                        ["targetId"] = result.AssignmentId.ToString()
                    },
                    ct: CancellationToken.None, recipientUserIds: result.StaffIds);
            }
            catch (Exception error)
            {
                _logger?.LogError(error, "Failed to notify staff of approved shortfall {ReportId}", reportId);
            }
        }

        return ApiResponse<ShortfallDecision>.Ok(result.Decision);
    }

    public sealed record ShortfallReport(Guid AssignmentId, int MissingQuantity, string Reason, int? ReportedTarget = null);

    public async Task<ApiResponse<ShortfallReport>> ReportStockingShortfallAsync(
        Guid lotId, int missingQuantity, string? reason, CancellationToken ct,
        uint? expectedLotVersion = null, long? expectedAssignmentVersion = null)
    {
        var explanation = reason?.Trim();
        if (missingQuantity <= 0 || string.IsNullOrEmpty(explanation) || explanation.Length > 1000)
            throw AppException.BadRequest("Nhập số cua thiếu và lý do tối đa 1.000 ký tự.");

        var committed = await ExecuteStockingMutationAsync(async token =>
        {
            var context = await _authorizationGuard.RequireActiveAssignedStaffAsync(lotId, token);
            var assignment = context.Assignment;
            var decision = await GetShortfallDecisionAsync(assignment.Id, token);
            var target = decision?.TargetQuantity ?? assignment.TargetQuantity;
            var progress = await LoadRegistrationProgressAsync(lotId, target, token, assignment.Id);
            if (missingQuantity > progress.RemainingQuantity)
                throw AppException.Conflict("Số cua thiếu vượt số cua chưa phân hộp.");

            if (await HasPendingShortfallAsync(lotId, assignment.Id, assignment.TargetQuantity,
                    target, progress.RemainingQuantity, token))
                throw AppException.Conflict("Khu đã có báo thiếu đang chờ quản lý duyệt.");

            var report = new ShortfallReport(assignment.Id, missingQuantity, explanation, target);
            var entry = new OperationLog
            {
                UserId = context.Staff.Id,
                Action = ShortfallReported,
                EntityType = "CrabLot",
                EntityId = lotId,
                Details = JsonSerializer.Serialize(report)
            };
            var selfConfirmed = context.Staff.Id == context.ResponsibleManager.Id;
            if (selfConfirmed)
            {
                if (expectedLotVersion is not uint lotVersion ||
                    expectedAssignmentVersion is not long assignmentVersion)
                    throw AppException.BadRequest("Thiếu phiên bản lô hoặc phân công.");
                EnsureExpectedLotVersion(context.Lot, lotVersion);
                EnsureExpectedAssignmentVersion(assignment, assignmentVersion);
            }
            await _uow.OperationLogs.AddAsync(entry, token);
            if (selfConfirmed)
            {
                var adjustment = new ShortfallDecision(entry.Id, target - missingQuantity);
                await ConfigAudit.WriteAsync(_uow, context.Staff.Id, ShortfallApproved,
                    "CrabLotStockingAssignment", assignment.Id, JsonSerializer.Serialize(adjustment), token);
                MarkStockingLotMutation(context.Lot, DateTime.UtcNow);
            }
            await _uow.SaveChangesAsync(token);
            return ApiResponse<(ShortfallReport Report, Guid ManagerId, Guid AreaId, string LotCode, bool SelfConfirmed)>
                .Ok((report, context.ResponsibleManager.Id, assignment.FarmingAreaId, context.Lot.LotCode, selfConfirmed));
        }, ct);

        var result = committed.Data;
        if (!result.SelfConfirmed && _notifications is not null)
        {
            try
            {
                await _notifications.NotifyAsync(NotificationTypeCodes.CrabLotStockingShortfallReported,
                    $"Nhân viên báo thiếu {result.Report.MissingQuantity} con cho lô {result.LotCode}. Lý do: {result.Report.Reason}",
                    areaId: result.AreaId,
                    tokens: new Dictionary<string, string?>
                    {
                        ["lotCode"] = result.LotCode,
                        ["lotId"] = lotId.ToString(),
                        ["assignmentId"] = result.Report.AssignmentId.ToString(),
                        ["targetType"] = "crab_lot_stocking_shortfall",
                        ["targetId"] = lotId.ToString()
                    },
                    ct: CancellationToken.None, recipientUserIds: [result.ManagerId]);
            }
            catch (Exception error)
            {
                _logger?.LogError(error, "Failed to notify manager of reported shortfall for assignment {AssignmentId}",
                    result.Report.AssignmentId);
            }
        }

        return ApiResponse<ShortfallReport>.Ok(result.Report);
    }
}

