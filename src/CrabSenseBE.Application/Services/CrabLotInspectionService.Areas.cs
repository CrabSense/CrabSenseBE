using Microsoft.Extensions.Logging;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed record AreaInspectionAssignmentRequest(Guid StaffUserId, long? ExpectedVersion);
public sealed record AreaInspectionSubmission(long ExpectedVersion, int ActualQuantity, int DeadQuantity,
    string Result, string? Notes, int? HealthyQuantity = null, int? WeakQuantity = null, int? InjuredQuantity = null);
public sealed record AreaInspectionReview(long ExpectedVersion, bool Accept, string? Notes);
public sealed record AreaInspectionDisposition(long ExpectedVersion, string Decision, int AcceptedLiveQuantity, string Notes);
public sealed record AreaInspectionEvent(string Action, Guid ActorId, DateTime At, Guid StaffUserId,
    int? ActualQuantity, int? DeadQuantity, string? Result, string? Notes, int? HealthyQuantity = null, int? WeakQuantity = null, int? InjuredQuantity = null);

public sealed partial class CrabLotInspectionService
{
    private static void AreaEvent(CrabLotAreaInspection task, string action, Guid actor, string? notes)
    {
        var history = JsonSerializer.Deserialize<List<AreaInspectionEvent>>(task.HistoryJson) ?? [];
        history.Add(new(action, actor, DateTime.UtcNow, task.StaffUserId,
            task.ActualQuantity, task.DeadQuantity, task.Result, notes, task.HealthyQuantity, task.WeakQuantity, task.InjuredQuantity));
        task.HistoryJson = JsonSerializer.Serialize(history);
    }

    private async Task<(AuthorizedCrabLotInspectionContext Context, List<CrabLotArea> Areas)> AreaContextAsync(
        Guid lotId, CancellationToken ct)
    {
        var context = await _authorizationGuard.RequireWholeLotManagerAsync(lotId, ct);
        var areas = (await _uow.CrabLotAreas.FindAsync(x => x.CrabLotId == lotId, ct)).ToList();
        if (areas.Count == 0 || areas.Any(x => x.PlannedQuantity is not > 0) ||
            areas.Sum(x => (long)(x.PlannedQuantity ?? 0)) != context.Lot.Quantity)
            throw AppException.Conflict("Lô cần có kế hoạch phân bổ theo khu hợp lệ.");
        return (context, areas);
    }

    private static void AreaPending(CrabLot lot)
    {
        if (!CrabLotStatuses.IsInspectionOpen(lot.Status) || lot.ClosedAt.HasValue || lot.StockedAt.HasValue)
            throw AppException.Conflict("Lô không còn chờ kiểm tra.");
    }

    private static void AreaVersion(CrabLotAreaInspection task, long? version)
    {
        if (version != task.Version) throw AppException.Conflict("Thông tin phân công đã thay đổi. Vui lòng tải lại.");
    }

    public async Task<IReadOnlyList<CrabLotAreaInspection>> GetAreaInspectionsAsync(Guid lotId, CancellationToken ct)
    {
        await _authorizationGuard.RequireWholeLotManagerAsync(lotId, ct);
        var tasks = (await _uow.CrabLotAreaInspections.FindAsync(x => x.CrabLotId == lotId, ct)).ToList();
        await LabelAreaTasksAsync(tasks, ct);
        return tasks;
    }

    private async Task<int> CountInspectionBoxesAsync(IReadOnlyCollection<Guid> areaIds, CancellationToken ct)
    {
        var rows = (await _uow.FarmingRows.FindAsync(r => areaIds.Contains(r.FarmingAreaId), ct))
            .Select(r => r.Id).ToArray();
        if (rows.Length == 0) return 0;
        return (await _uow.Boxes.FindAsync(b => rows.Contains(b.FarmingRowId), ct)).Count();
    }

    private async Task EnsureInspectionBoxLimitAsync(int quantity, IReadOnlyCollection<Guid> areaIds, CancellationToken ct)
    {
        var count = await CountInspectionBoxesAsync(areaIds, ct);
        if (quantity > count)
            throw AppException.BadRequest($"Số cua thực nhận không được vượt quá {count} hộp trong khu vực.");
    }

    private async Task LabelAreaTasksAsync(IEnumerable<CrabLotAreaInspection> tasks, CancellationToken ct)
    {
        foreach (var task in tasks)
        {
            task.LotCode = (await _uow.CrabLots.GetByIdAsync(task.CrabLotId, ct))?.LotCode;
            task.AreaName = (await _uow.FarmingAreas.GetByIdAsync(task.FarmingAreaId, ct))?.Name;
            task.TotalBoxCount = await CountInspectionBoxesAsync(new[] { task.FarmingAreaId }, ct);
        }
    }

    public async Task<CrabLotAreaInspection> AssignAreaInspectionAsync(Guid lotId, Guid areaId,
        AreaInspectionAssignmentRequest request, CancellationToken ct)
    {
        string? lotCode = null;
        var notify = false;
        Guid? revokedStaff = null;
        string? areaName = null;
        string? recheckReason = null;
        var assigned = await _uow.ExecuteSerializableAsync(async token =>
        {
            var (context, areas) = await AreaContextAsync(lotId, token);
            AreaPending(context.Lot);
            if (await _uow.CrabLotInspectionAssignments.AnyAsync(x => x.CrabLotId == lotId, token))
                throw AppException.Conflict("Lô đã có phân công kiểm tra toàn lô.");
            var area = areas.SingleOrDefault(x => x.FarmingAreaId == areaId)
                ?? throw AppException.BadRequest("Khu không thuộc lô.");
            if (request.StaffUserId != context.Manager.Id)
            {
                var staff = await _authorizationGuard.RequireEligibleStaffAsync(context, request.StaffUserId, token);
                if (staff.FarmingAreaId != areaId)
                    throw AppException.Forbidden("Nhân viên không thuộc khu đã chọn.");
            }
            var tasks = (await _uow.CrabLotAreaInspections.FindAsync(x => x.CrabLotId == lotId, token)).ToList();
            var task = tasks.SingleOrDefault(x => x.FarmingAreaId == areaId);
            var previousStaff = task?.StaffUserId;
            revokedStaff = previousStaff != request.StaffUserId && previousStaff != context.Manager.Id
                ? previousStaff : null;
            if (revokedStaff.HasValue)
                areaName = (await _uow.FarmingAreas.GetByIdAsync(areaId, token))?.Name;
            if (task is null)
            {
                if (request.ExpectedVersion.HasValue) throw AppException.Conflict("Phân công đã thay đổi.");
                task = new CrabLotAreaInspection { CrabLotId = lotId, FarmingAreaId = areaId,
                    ManagerUserId = context.Manager.Id, PlannedQuantity = area.PlannedQuantity!.Value,
                    StaffUserId = request.StaffUserId, AssignedAt = DateTime.UtcNow };
                AreaEvent(task, "Assigned", context.Manager.Id, null);
                await _uow.CrabLotAreaInspections.AddAsync(task, token);
            }
            else
            {
                AreaVersion(task, request.ExpectedVersion);
                if (task.ManagerUserId != context.Manager.Id || !(task.Status is "Assigned" or "ChangesRequested" || (task.Status == "Accepted" && task.Result == "Bad" && task.Disposition is null)))
                    throw AppException.Conflict("Chỉ được đổi nhân viên khi nhiệm vụ đang chờ kiểm tra hoặc cần kiểm tra lại.");
                recheckReason = task.Status == "ChangesRequested" ? task.ReviewNotes : task.Status == "Accepted" ? "Báo cáo không đạt cần kiểm tra lại." : null;
                if (task.Status is "ChangesRequested" or "Accepted" && request.StaffUserId == task.StaffUserId &&
                    request.StaffUserId != context.Manager.Id)
                    throw AppException.Conflict("Hãy chọn nhân viên khác hoặc tự kiểm tra.");
                AreaEvent(task, "Reassigned", context.Manager.Id, recheckReason);
                task.StaffUserId = request.StaffUserId;
                task.Status = "Assigned";
                task.ActualQuantity = task.DeadQuantity = task.HealthyQuantity = task.WeakQuantity = task.InjuredQuantity = null;
                task.Result = task.Notes = null;
                task.ReviewNotes = recheckReason;
                task.SubmittedAt = task.ReviewedAt = null;
                task.AssignedAt = DateTime.UtcNow;
                task.Version = checked(task.Version + 1);
                task.UpdatedAt = DateTime.UtcNow;
                _uow.CrabLotAreaInspections.Update(task);
            }
            context.Lot.Status = CrabLotStatuses.Inspecting;
            context.Lot.ConcurrencyVersion = checked(context.Lot.ConcurrencyVersion + 1);
            context.Lot.UpdatedAt = DateTime.UtcNow;
            _uow.CrabLots.Update(context.Lot);
            await _uow.SaveChangesAsync(token);
            lotCode = context.Lot.LotCode;
            notify = previousStaff != request.StaffUserId;
            return task;
        }, ct);

        if (revokedStaff is Guid previous && _notifications is not null)
        {
            try
            {
                await _notifications.NotifyAsync(
                    NotificationTypeCodes.AssignmentChanged,
                    $"Quyền kiểm tra lô {lotCode} tại {areaName ?? "khu đã giao"} đã được quản lý thu hồi. Nhiệm vụ không còn được giao cho bạn.",
                    areaId: assigned.FarmingAreaId,
                    tokens: new Dictionary<string, string?>
                    {
                        ["targetType"] = "crab_lot_area_inspection_revoked",
                        ["targetId"] = assigned.Id.ToString()
                    },
                    ct: CancellationToken.None, recipientUserIds: [previous]);
            }
            catch (Exception exception)
            {
                _logger?.LogError(exception, "Failed to notify previous staff {StaffId} of revoked inspection {TaskId}.",
                    previous, assigned.Id);
            }
        }

        if (notify && assigned.StaffUserId != assigned.ManagerUserId && _notifications is not null)
        {
            try
            {
                await _notifications.NotifyAsync(
                    NotificationTypeCodes.AssignmentAssigned,
                    $"Bạn được phân công kiểm tra lô cua {lotCode} tại khu được giao." +
                        (string.IsNullOrWhiteSpace(recheckReason) ? "" : $" Lý do kiểm tra lại: {recheckReason}"),
                    areaId: assigned.FarmingAreaId,
                    tokens: new Dictionary<string, string?>
                    {
                        ["targetType"] = "crab_lot_area_inspection",
                        ["targetId"] = assigned.Id.ToString(),
                        ["lotCode"] = lotCode
                    },
                    ct: CancellationToken.None,
                    recipientUserIds: [assigned.StaffUserId]);
            }
            catch (Exception exception)
            {
                _logger?.LogError(exception, "Failed to notify staff {StaffId} of area inspection {TaskId}.",
                    assigned.StaffUserId, assigned.Id);
            }
        }
        return assigned;
    }

    private async Task<CrabLotAreaInspection> RequireAreaStaffTaskAsync(Guid taskId, CancellationToken ct)
    {
        var actor = await _authorizationGuard.RequireInspectionActorAsync(ct);
        var task = await _uow.CrabLotAreaInspections.GetByIdAsync(taskId, ct)
            ?? throw AppException.NotFound("CrabLotAreaInspection");
        if (actor.Role != UserRole.FarmStaff || task.StaffUserId != actor.Id ||
            actor.OwningFarmAdministratorId is not Guid owner)
            throw AppException.Forbidden("Bạn không được phân công khu này.");
        var areaLinks = (await _uow.CrabLotAreas.FindAsync(x => x.CrabLotId == task.CrabLotId, ct)).ToList();
        await _authorizationGuard.RequirePersistedWholeLotManagerAsync(task.ManagerUserId, owner,
            areaLinks.Select(x => x.FarmingAreaId).ToArray(), ct);
        var membership = await _authorizationGuard.RequireValidStaffMembershipAsync(actor, task.ManagerUserId,
            owner, areaLinks.Select(x => x.FarmingAreaId).ToArray(), ct);
        if (membership.FarmingAreaId != task.FarmingAreaId ||
            !areaLinks.Any(x => x.FarmingAreaId == task.FarmingAreaId && x.PlannedQuantity == task.PlannedQuantity))
            throw AppException.Forbidden("Phạm vi phân công đã thay đổi.");
        return task;
    }

    public async Task<IReadOnlyList<CrabLotAreaInspection>> GetMyAreaInspectionsAsync(CancellationToken ct)
    {
        var actor = await _authorizationGuard.RequireInspectionActorAsync(ct);
        if (actor.Role != UserRole.FarmStaff) throw AppException.Forbidden("Chỉ nhân viên được xem nhiệm vụ.");
        var tasks = (await _uow.CrabLotAreaInspections.FindAsync(x => x.StaffUserId == actor.Id, ct)).ToList();
        var result = new List<CrabLotAreaInspection>();
        foreach (var task in tasks)
        {
            try { result.Add(await RequireAreaStaffTaskAsync(task.Id, ct)); }
            catch (AppException ex) when (ex.StatusCode is 403 or 404) { }
        }
        await LabelAreaTasksAsync(result, ct);
        return result;
    }

    public async Task<CrabLotAreaInspection> SubmitAreaInspectionAsync(Guid taskId, AreaInspectionSubmission request,
        CancellationToken ct)
    {
        var (submitted, lotCode) = await _uow.ExecuteSerializableAsync(async token =>
        {
            var task = await RequireAreaStaffTaskAsync(taskId, token);
            var lot = await _uow.CrabLots.GetByIdAsync(task.CrabLotId, token)
                ?? throw AppException.NotFound("CrabLot");
            AreaPending(lot);
            AreaVersion(task, request.ExpectedVersion);
            if (task.Status != "Assigned")
                throw AppException.Conflict("Nhiệm vụ đã bị từ chối hoặc không còn nhận báo cáo mới.");
            await EnsureInspectionBoxLimitAsync(request.ActualQuantity, new[] { task.FarmingAreaId }, token);
            ApplyAreaSubmission(task, request, task.StaffUserId);
            _uow.CrabLotAreaInspections.Update(task);
            await _uow.SaveChangesAsync(token);
            return (task, lot.LotCode);
        }, ct);

        // Notify only after the submission transaction has committed.
        await NotifyManagerAreaInspectionSubmittedAsync(submitted, lotCode);
        return submitted;
    }

    private async Task NotifyManagerAreaInspectionSubmittedAsync(CrabLotAreaInspection task, string lotCode)
    {
        if (_notifications is null || task.ManagerUserId == Guid.Empty ||
            task.ManagerUserId == task.StaffUserId)
            return;

        try
        {
            await _notifications.NotifyAsync(
                NotificationTypeCodes.CrabLotInspectionReportSubmitted,
                $"Nhân viên đã gửi báo cáo kiểm tra lô cua. Mã lô: {lotCode}; " +
                $"LotId: {task.CrabLotId}; AreaId: {task.FarmingAreaId}.",
                areaId: task.FarmingAreaId,
                tokens: new Dictionary<string, string?>
                {
                    ["lotCode"] = lotCode,
                    ["lotId"] = task.CrabLotId.ToString(),
                    ["areaId"] = task.FarmingAreaId.ToString(),
                    ["targetType"] = "crab_lot_inspection_report",
                    ["targetId"] = task.CrabLotId.ToString(),
                    ["taskId"] = task.Id.ToString()
                },
                ct: CancellationToken.None,
                recipientUserIds: [task.ManagerUserId]);
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception,
                "Failed to notify manager {ManagerId} of submitted area inspection {TaskId}.",
                task.ManagerUserId, task.Id);
        }
    }

    private static void ApplyAreaSubmission(CrabLotAreaInspection task, AreaInspectionSubmission request, Guid actor)
    {
        if (request.HealthyQuantity is not int healthy || request.WeakQuantity is not int weak ||
            request.InjuredQuantity is not int injured || healthy < 0 || weak < 0 || injured < 0 ||
            (long)healthy + weak + injured + request.DeadQuantity != request.ActualQuantity ||
            request.ActualQuantity <= 0 || request.DeadQuantity < 0 ||
            request.DeadQuantity > request.ActualQuantity ||
            request.Result is not ("Good" or "Bad") ||
            (request.Result == "Good" && healthy == 0 && weak == 0 && injured == 0) ||
            (request.Notes?.Length ?? 0) > 2000 ||
            ((request.Result == "Bad" || request.InjuredQuantity > 0) && string.IsNullOrWhiteSpace(request.Notes)))
            throw AppException.BadRequest("Số lượng hoặc kết quả kiểm tra không hợp lệ.");
        task.ActualQuantity = request.ActualQuantity;
        task.DeadQuantity = request.DeadQuantity;
        task.HealthyQuantity = healthy;
        task.WeakQuantity = weak;
        task.InjuredQuantity = injured;
        task.Result = request.Result;
        task.Notes = request.Notes?.Trim();
        task.Status = "Submitted";
        task.SubmittedAt = DateTime.UtcNow;
        task.ReviewedAt = null;
        task.ReviewNotes = null;
        task.Version = checked(task.Version + 1);
        task.UpdatedAt = DateTime.UtcNow;
        AreaEvent(task, "Submitted", actor, task.Notes);
    }

    public Task<CrabLotAreaInspection> SubmitManagerAreaInspectionAsync(Guid lotId, Guid areaId,
        AreaInspectionSubmission request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            var (context, _) = await AreaContextAsync(lotId, token);
            AreaPending(context.Lot);
            var tasks = await _uow.CrabLotAreaInspections.FindAsync(
                x => x.CrabLotId == lotId && x.FarmingAreaId == areaId, token);
            var task = tasks.SingleOrDefault() ?? throw AppException.NotFound("CrabLotAreaInspection");
            if (task.ManagerUserId != context.Manager.Id || task.StaffUserId != context.Manager.Id)
                throw AppException.Forbidden("Quản lý chưa nhận kiểm tra khu này.");
            AreaVersion(task, request.ExpectedVersion);
            if (task.Status is not ("Assigned" or "ChangesRequested"))
                throw AppException.Conflict("Nhiệm vụ không nhận báo cáo mới.");
            await EnsureInspectionBoxLimitAsync(request.ActualQuantity, new[] { task.FarmingAreaId }, token);
            ApplyAreaSubmission(task, request, context.Manager.Id);
            _uow.CrabLotAreaInspections.Update(task);
            await _uow.SaveChangesAsync(token);
            return task;
        }, ct);

    public Task<CrabLotAreaInspection> ConfirmManagerAreaInspectionAsync(Guid lotId, Guid areaId,
        AreaInspectionSubmission request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            var (context, areas) = await AreaContextAsync(lotId, token);
            AreaPending(context.Lot);
            var tasks = (await _uow.CrabLotAreaInspections.FindAsync(x => x.CrabLotId == lotId, token)).ToList();
            var task = tasks.SingleOrDefault(x => x.FarmingAreaId == areaId)
                ?? throw AppException.NotFound("CrabLotAreaInspection");
            if (task.ManagerUserId != context.Manager.Id || task.StaffUserId != context.Manager.Id)
                throw AppException.Forbidden("Quản lý chưa nhận kiểm tra khu này.");
            AreaVersion(task, request.ExpectedVersion);
            if (task.Status is not ("Assigned" or "ChangesRequested"))
                throw AppException.Conflict("Nhiệm vụ không nhận kết quả kiểm tra mới.");
            await EnsureInspectionBoxLimitAsync(request.ActualQuantity, new[] { areaId }, token);
            ApplyAreaSubmission(task, request, context.Manager.Id);
            task.Status = "Accepted";
            task.ReviewedAt = DateTime.UtcNow;
            if (task.Result == "Good")
            {
                task.Disposition = "Accepted";
                task.AcceptedLiveQuantity = checked(task.ActualQuantity!.Value - task.DeadQuantity!.Value);
                task.DispositionAt = DateTime.UtcNow;
            }
            AreaEvent(task, "ManagerConfirmed", context.Manager.Id, task.Notes);
            _uow.CrabLotAreaInspections.Update(task);
            await FinalizeAreaInspectionsAsync(context.Lot, context.Manager.Id, areas, tasks, token);
            context.Lot.ConcurrencyVersion = checked(context.Lot.ConcurrencyVersion + 1);
            context.Lot.UpdatedAt = DateTime.UtcNow;
            _uow.CrabLots.Update(context.Lot);
            await _uow.SaveChangesAsync(token);
            return task;
        }, ct);

    public async Task<CrabLotAreaInspection> ReviewAreaInspectionAsync(Guid lotId, Guid areaId,
        AreaInspectionReview request, CancellationToken ct)
    {
        var (reviewed, lotCode) = await _uow.ExecuteSerializableAsync(async token =>
        {
            var (context, areas) = await AreaContextAsync(lotId, token);
            AreaPending(context.Lot);
            var tasks = (await _uow.CrabLotAreaInspections.FindAsync(x => x.CrabLotId == lotId, token)).ToList();
            var task = tasks.SingleOrDefault(x => x.FarmingAreaId == areaId)
                ?? throw AppException.NotFound("CrabLotAreaInspection");
            AreaVersion(task, request.ExpectedVersion);
            if (task.ManagerUserId != context.Manager.Id || task.Status != "Submitted")
                throw AppException.Conflict("Không thể duyệt nhiệm vụ này.");
            if ((request.Notes?.Length ?? 0) > 2000 || (!request.Accept && string.IsNullOrWhiteSpace(request.Notes)))
                throw AppException.BadRequest("Vui lòng nhập lý do yêu cầu kiểm tra lại.");
            task.Status = request.Accept ? "Accepted" : "ChangesRequested";
            task.ReviewNotes = request.Notes?.Trim();
            task.ReviewedAt = DateTime.UtcNow;
            task.UpdatedAt = DateTime.UtcNow;
            task.Version = checked(task.Version + 1);
            AreaEvent(task, task.Status, context.Manager.Id, task.ReviewNotes);
            _uow.CrabLotAreaInspections.Update(task);
            if (request.Accept && task.Result == "Good")
            {
                task.Disposition = "Accepted";
                task.AcceptedLiveQuantity = checked(task.ActualQuantity!.Value - task.DeadQuantity!.Value);
                task.DispositionAt = DateTime.UtcNow;
            }
            await FinalizeAreaInspectionsAsync(context.Lot, context.Manager.Id, areas, tasks, token);
            context.Lot.ConcurrencyVersion = checked(context.Lot.ConcurrencyVersion + 1);
            context.Lot.UpdatedAt = DateTime.UtcNow;
            _uow.CrabLots.Update(context.Lot);
            await _uow.SaveChangesAsync(token);
            return (task, context.Lot.LotCode);
        }, ct);

        if (_notifications is not null && reviewed.StaffUserId != reviewed.ManagerUserId)
        {
            try
            {
                await _notifications.NotifyAsync(
                    request.Accept ? NotificationTypeCodes.CrabLotInspectionReportApproved
                        : NotificationTypeCodes.CrabLotInspectionReportRejected,
                    request.Accept
                        ? $"Báo cáo kiểm tra lô {lotCode} tại khu đã được quản lý duyệt."
                        : $"Quản lý đã từ chối báo cáo kiểm tra lô {lotCode} tại khu được giao. Lý do: {reviewed.ReviewNotes}",
                    areaId: reviewed.FarmingAreaId,
                    tokens: new Dictionary<string, string?>
                    {
                        ["targetType"] = "crab_lot_area_inspection",
                        ["targetId"] = reviewed.Id.ToString(),
                        ["lotCode"] = lotCode
                    },
                    ct: CancellationToken.None,
                    recipientUserIds: [reviewed.StaffUserId]);
            }
            catch (Exception exception)
            {
                _logger?.LogError(exception, "Failed to notify staff {StaffId} of approved inspection {TaskId}.",
                    reviewed.StaffUserId, reviewed.Id);
            }
        }
        return reviewed;
    }
    private async Task FinalizeAreaInspectionsAsync(CrabLot lot, Guid managerId,
        IReadOnlyCollection<CrabLotArea> areas, List<CrabLotAreaInspection> tasks, CancellationToken ct)
    {
        // Reports reviewed before the disposition feature may lack a decision.
        foreach (var item in tasks.Where(x => x.Status == "Accepted" && x.Result == "Good" && x.Disposition is null))
        {
            item.Disposition = "Accepted";
            item.AcceptedLiveQuantity = checked(item.ActualQuantity!.Value - item.DeadQuantity!.Value);
            item.DispositionAt = item.ReviewedAt ?? DateTime.UtcNow;
            _uow.CrabLotAreaInspections.Update(item);
        }
        if (tasks.Count != areas.Count || tasks.Any(x => x.Status != "Accepted" ||
            x.Disposition is null || !x.AcceptedLiveQuantity.HasValue))
            return;
        if (tasks.Any(x => x.ManagerUserId != managerId ||
            !areas.Any(a => a.FarmingAreaId == x.FarmingAreaId && a.PlannedQuantity == x.PlannedQuantity)) ||
            await _uow.CrabLotInspectionAssignments.AnyAsync(x => x.CrabLotId == lot.Id, ct))
            throw AppException.Conflict("Kế hoạch kiểm tra đã thay đổi.");

        await EnsureNoExistingCrabsAsync(lot.Id, ct);
        var live = checked(tasks.Sum(x => x.AcceptedLiveQuantity!.Value));
        var hasException = tasks.Any(x => x.Disposition != "Accepted");
        // The area reports retain the original counts. The canonical Good report
        // authorizes only the live quantity explicitly accepted for stocking.
        var quantity = hasException && live > 0 ? live : checked(tasks.Sum(x => x.ActualQuantity!.Value));
        var dead = hasException && live > 0 ? 0 : checked(tasks.Sum(x => x.DeadQuantity!.Value));
        var result = live > 0 ? CrabLotInspectionResult.Good : CrabLotInspectionResult.Bad;
        var next = ResolveNextStatus(result);
        EnsureLotEligibility(lot, next);
        var now = DateTime.UtcNow;
        var assignment = CrabLotInspectionAssignment.CreateCompletedSelfInspection(lot.Id, managerId, now);
        var report = CrabLotInspectionReport.CreateAcceptedSelfInspection(lot, assignment, quantity, dead,
            result, now, "Tổng hợp quyết định xử lý theo khu.",
            result == CrabLotInspectionResult.Bad ? "Không có cua sống được tiếp nhận." : null);
        await _uow.CrabLotInspectionAssignments.AddAsync(assignment, ct);
        await _uow.CrabLotInspectionReports.AddAsync(report, ct);
        lot.Status = next;
    }

    public async Task<CrabLotAreaInspection> DecideAreaInspectionAsync(Guid lotId, Guid areaId,
        AreaInspectionDisposition request, CancellationToken ct)
    {
        var (decided, affectedTasks, lotCode) = await _uow.ExecuteSerializableAsync(async token =>
        {
            var (context, areas) = await AreaContextAsync(lotId, token);
            AreaPending(context.Lot);
            var tasks = (await _uow.CrabLotAreaInspections.FindAsync(x => x.CrabLotId == lotId, token)).ToList();
            var task = tasks.SingleOrDefault(x => x.FarmingAreaId == areaId)
                ?? throw AppException.NotFound("CrabLotAreaInspection");
            AreaVersion(task, request.ExpectedVersion);
            if (task.ManagerUserId != context.Manager.Id || task.Status != "Accepted" ||
                task.Result != "Bad" || task.Disposition is not null)
                throw AppException.Conflict("Báo cáo khu chưa đủ điều kiện xử lý.");
            var live = checked(task.ActualQuantity!.Value - task.DeadQuantity!.Value);
            if (request.Decision is not ("Accept" or "Partial" or "RejectArea" or "RejectLot") ||
                request.AcceptedLiveQuantity < 0 || request.AcceptedLiveQuantity > live ||
                (request.Decision == "Accept" && (live == 0 || request.AcceptedLiveQuantity != live)) ||
                (request.Decision == "Partial" && (request.AcceptedLiveQuantity <= 0 || request.AcceptedLiveQuantity >= live)) ||
                (request.Decision is "RejectArea" or "RejectLot" && request.AcceptedLiveQuantity != 0) ||
                string.IsNullOrWhiteSpace(request.Notes) || request.Notes.Trim().Length > 2000)
                throw AppException.BadRequest("Quyết định hoặc số cua tiếp nhận không hợp lệ.");
            if (request.Decision == "RejectLot" &&
                (tasks.Count != areas.Count || tasks.Any(x => x.Status != "Accepted")))
                throw AppException.Conflict("Hãy duyệt tất cả báo cáo khu trước khi từ chối toàn lô.");

            var affected = request.Decision == "RejectLot" ? tasks : [task];
            foreach (var item in affected)
            {
                item.Disposition = request.Decision == "RejectLot" ? "RejectLot" :
                    request.Decision == "Accept" && task.Result == "Bad" ? "Accept" : request.Decision;
                item.AcceptedLiveQuantity = request.Decision == "RejectLot" ? 0 : request.AcceptedLiveQuantity;
                item.DispositionNotes = request.Notes.Trim();
                item.DispositionAt = DateTime.UtcNow;
                item.Version = checked(item.Version + 1);
                item.UpdatedAt = DateTime.UtcNow;
                AreaEvent(item, "Disposition:" + item.Disposition, context.Manager.Id, item.DispositionNotes);
                _uow.CrabLotAreaInspections.Update(item);
            }
            await FinalizeAreaInspectionsAsync(context.Lot, context.Manager.Id, areas, tasks, token);
            context.Lot.ConcurrencyVersion = checked(context.Lot.ConcurrencyVersion + 1);
            context.Lot.UpdatedAt = DateTime.UtcNow;
            _uow.CrabLots.Update(context.Lot);
            await _uow.SaveChangesAsync(token);
            return (task, affected.ToList(), context.Lot.LotCode);
        }, ct);
        if (_notifications is not null)
        {
            foreach (var item in affectedTasks.Where(x => x.StaffUserId != x.ManagerUserId))
            {
                try
                {
                    var label = item.Disposition switch
                    {
                        "Accept" or "Accepted" => "Tiếp nhận toàn bộ cua sống",
                        "Partial" => "Tiếp nhận một phần",
                        "RejectArea" => "Không tiếp nhận cua ở khu này",
                        "RejectLot" => "Từ chối toàn lô",
                        _ => item.Disposition
                    };
                    await _notifications.NotifyAsync(
                        NotificationTypeCodes.CrabLotInspectionReportApproved,
                        $"Quản lý đã chốt tiếp nhận cua cho lô {lotCode}: {label}. Số cua tiếp nhận: {item.AcceptedLiveQuantity}. Lý do: {item.DispositionNotes}",
                        areaId: item.FarmingAreaId,
                        tokens: new Dictionary<string, string?>
                        {
                            ["targetType"] = "crab_lot_area_inspection",
                            ["targetId"] = item.Id.ToString(),
                            ["lotCode"] = lotCode
                        },
                        ct: CancellationToken.None, recipientUserIds: [item.StaffUserId]);
                }
                catch (Exception exception)
                {
                    _logger?.LogError(exception, "Failed to notify staff {StaffId} of disposition {TaskId}.",
                        item.StaffUserId, item.Id);
                }
            }
        }
        return decided;
    }

}
