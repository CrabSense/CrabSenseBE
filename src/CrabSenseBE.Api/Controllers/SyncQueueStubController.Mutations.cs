using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Ops;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabSenseBE.Api.Authentication;

namespace CrabSenseBE.Api.Controllers;

public partial class SyncQueueStubController
{
    async Task ApplyMobileOp(
        SyncBatchItem item,
        SyncInboxItem inboxItem,
        List<string> processed,
        List<string> failed)
    {
        var op = item.OperationType?.Trim() ?? "";
        try
        {
            if (op.Equals("update_crab", StringComparison.OrdinalIgnoreCase))
                await ApplyUpdateCrab(item, inboxItem, processed, failed);
            else if (op.Equals("create_crab", StringComparison.OrdinalIgnoreCase))
                await ApplyCreateCrab(item, inboxItem, processed, failed);
            else if (op.Equals("transfer_crab", StringComparison.OrdinalIgnoreCase))
                await ApplyTransfer(item, inboxItem, processed, failed);
            else if (op.Equals("update_box", StringComparison.OrdinalIgnoreCase))
                await ApplyUpdateBox(item, inboxItem, processed, failed);
            else if (op.Equals("create_operation_log", StringComparison.OrdinalIgnoreCase))
                await ApplyOperationLog(item, inboxItem, processed, failed, create: true);
            else if (op.Equals("update_operation_log", StringComparison.OrdinalIgnoreCase))
                await ApplyOperationLog(item, inboxItem, processed, failed, create: false);
            else
                Fail(inboxItem, failed, item, $"OperationType '{op}' không được hỗ trợ.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DbUpdateException)
        {
            inboxItem.Status = "conflict";
            inboxItem.ErrorMessage =
                "Operation xung đột với dữ liệu hiện tại hoặc request đồng thời.";
            failed.Add(item.IdempotencyKey!.Trim());
        }
        catch (AppException ex)
        {
            inboxItem.Status = ex.StatusCode == 409 ? "conflict" : "failed";
            inboxItem.ErrorMessage = ex.Message;
            failed.Add(item.IdempotencyKey!.Trim());
        }
        catch (Exception)
        {
            inboxItem.Status = "failed";
            inboxItem.ErrorMessage = "Không thể thực hiện thao tác đồng bộ.";
            failed.Add(item.IdempotencyKey!.Trim());
        }
    }

    async Task ApplyUpdateCrab(
        SyncBatchItem item, SyncInboxItem inbox, List<string> processed, List<string> failed)
    {
        var payload = SyncPayload.MergeNested(item.Payload, "crab");
        var statusRaw = SyncPayload.Str(payload, "status");
        if (statusRaw == null ||
            !Enum.TryParse<CrabStatus>(statusRaw, ignoreCase: true, out var status) ||
            !Enum.IsDefined(status) ||
            !Guid.TryParse(item.EntityId, out var crabId))
        {
            Fail(inbox, failed, item, "update_crab cần entityId + payload.status (CrabStatus).");
            return;
        }

        var crab = await _db.Crabs.FindAsync(crabId);
        if (crab == null)
        {
            Fail(inbox, failed, item, "Không tìm thấy cua theo entityId.");
            return;
        }
        var currentBoxId = crab.BoxId
            ?? (await _uow.CrabBoxAllocations.FindAsync(
                    allocation => allocation.CrabId == crab.Id
                        && allocation.EndTime == null,
                    HttpContext.RequestAborted))
                .OrderByDescending(allocation => allocation.StartTime)
                .FirstOrDefault()?.BoxId;
        if (currentBoxId is not Guid scopedBoxId)
        {
            Fail(inbox, failed, item, "Không xác định được khu hiện tại của cua.");
            return;
        }
        await _areas.EnsureBoxAsync(
            scopedBoxId, manage: false, HttpContext.RequestAborted);
        if (status is not (CrabStatus.Alive or CrabStatus.Molting)
            || crab.Status is not (CrabStatus.Alive or CrabStatus.Molting))
        {
            Fail(inbox, failed, item,
                "Sync chỉ cập nhật cua sống/đang lột; trạng thái kết thúc, mất dấu và cách ly cần quy trình nghiệp vụ có audit.");
            return;
        }

        if (ServerWins(item, crab.UpdatedAt ?? crab.CreatedAt))
        {
            Conflict(inbox, failed, item);
            return;
        }

        var oldStatus = crab.Status;
        var oldCondition = crab.Condition;
        var stage = SyncPayload.Str(payload, "moltingStage", "moltingStatus") ?? crab.MoltingStage;
        var condition = CrabConditions.FromMoltingAndStatus(stage, status);
        if (CrabConditions.ToLifecycle(condition) != status)
        {
            Fail(inbox, failed, item, "Trạng thái cua không khớp giai đoạn lột.");
            return;
        }
        crab.Status = status;
        crab.MoltingStage = stage;
        crab.Condition = condition;
        crab.UpdatedAt = DateTime.UtcNow;
        _db.CrabStatusHistories.Add(new CrabStatusHistory
        {
            CrabId = crab.Id,
            OldCondition = oldCondition,
            NewCondition = crab.Condition,
            OldStatus = oldStatus,
            NewStatus = status,
            ChangedAt = DateTime.UtcNow,
            Source = "offline-sync",
            ChangedByUserId = (await _areas.CurrentUserAsync(
                HttpContext.RequestAborted))?.Id
        });
        Done(inbox, processed, item);
    }

    async Task ApplyCreateCrab(
        SyncBatchItem item, SyncInboxItem inbox, List<string> processed, List<string> failed)
    {
        var payload = SyncPayload.MergeNested(item.Payload, "crab");
        if (!Guid.TryParse(item.EntityId, out var crabId))
        {
            Fail(inbox, failed, item, "create_crab cần entityId Guid.");
            return;
        }

        var crab = await _db.Crabs.FindAsync(crabId);
        if (crab == null)
        {
            var targetBoxRaw = SyncPayload.Str(payload, "boxId")
                ?? SyncPayload.Str(item.Payload ?? new(), "boxId");
            if (!Guid.TryParse(targetBoxRaw, out var targetBoxId) || targetBoxId == Guid.Empty)
            {
                Fail(inbox, failed, item, "create_crab cần boxId hợp lệ.");
                return;
            }
            try
            {
                await _areas.EnsureBoxAsync(targetBoxId, manage: false, HttpContext.RequestAborted);
            }
            catch (AppException ex)
            {
                Fail(inbox, failed, item, ex.Message);
                return;
            }

            var targetBox = await _uow.Boxes.GetByIdAsync(targetBoxId, HttpContext.RequestAborted);
            var targetRow = targetBox is null
                ? null
                : await _uow.FarmingRows.GetByIdAsync(
                    targetBox.FarmingRowId, HttpContext.RequestAborted);
            if (targetRow is null)
            {
                Fail(inbox, failed, item, "Không xác định được khu của hộp đích.");
                return;
            }

            var linkedLotIds = (await _uow.CrabLotAreas.FindAsync(
                    link => link.FarmingAreaId == targetRow.FarmingAreaId,
                    HttpContext.RequestAborted))
                .Select(link => link.CrabLotId)
                .ToHashSet();
            var lots = (await _uow.CrabLots.FindAsync(
                    lot => linkedLotIds.Contains(lot.Id)
                           && lot.ClosedAt == null,
                    HttpContext.RequestAborted))
                .Where(lot => linkedLotIds.Contains(lot.Id)
                    && lot.ClosedAt is null
                    && !string.Equals(lot.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var requestedLotRaw = SyncPayload.Str(payload, "crabLotId")
                ?? SyncPayload.Str(item.Payload ?? new(), "crabLotId");
            if (!string.IsNullOrWhiteSpace(requestedLotRaw)
                && (!Guid.TryParse(requestedLotRaw, out _) || Guid.Parse(requestedLotRaw) == Guid.Empty))
            {
                Fail(inbox, failed, item, "CrabLotId không hợp lệ.");
                return;
            }
            Guid? requestedLotId = Guid.TryParse(requestedLotRaw, out var parsedLotId)
                && parsedLotId != Guid.Empty
                    ? parsedLotId
                    : null;
            var validLots = new List<CrabLot>();

            foreach (var candidate in lots)
            {
                if (requestedLotId.HasValue
                    && candidate.Id != requestedLotId.Value)
                {
                    continue;
                }

                // Automatic selection must only consider
                // eligible registration candidates.
                if (!requestedLotId.HasValue
                    && !CrabLotRegistrationGuard
                        .IsRegistrationCandidate(candidate))
                {
                    continue;
                }

                var remaining =
                    await CrabLotRegistrationGuard.RemainingCapacityAsync(
                        _uow,
                        candidate,
                        HttpContext.RequestAborted);

                if (remaining > 0)
                {
                    validLots.Add(candidate);
                }
            }
            if (validLots.Count == 0)
            {
                Fail(inbox, failed, item,
                    "Không có Crab Lot đang mở, thuộc khu hộp đích và còn sức chứa.");
                return;
            }
            if (!requestedLotId.HasValue && validLots.Count > 1)
            {
                Fail(inbox, failed, item,
                    "Có nhiều Crab Lot hợp lệ; client phải truyền CrabLotId.");
                return;
            }
            var selectedLot = validLots.Single();
            var lotId = selectedLot.Id;
            try
            {
                _ = await CrabLotRegistrationGuard.EnsureCanRegisterAsync(
                    _uow, lotId, adding: 1, HttpContext.RequestAborted);
                _ = await CrabLotRegistrationGuard.EnsureLotAllowsBoxAsync(
                    _uow, lotId, targetBoxId, HttpContext.RequestAborted);
            }
            catch (AppException ex)
            {
                Fail(inbox, failed, item, ex.Message);
                return;
            }

            if (_farming is null) throw new AppException("Farming registration unavailable.", 503);
            var statusRaw = SyncPayload.Str(payload, "status");
            if (statusRaw is not null && (!Enum.TryParse<CrabStatus>(statusRaw, true, out var status)
                || status is not (CrabStatus.Alive or CrabStatus.Molting)))
            {
                Fail(inbox, failed, item, "Chỉ đăng ký cua sống hoặc đang lột.");
                return;
            }
            var stage = SyncPayload.Str(payload, "moltingStatus", "moltingStage");
            var condition = SyncPayload.Str(payload, "condition") ??
                (string.Equals(statusRaw, "Molting", StringComparison.OrdinalIgnoreCase) ? "molting" : null);
            await _farming.CreateCrabWithIdAsync(crabId, new CreateCrabRequest(
                lotId, BoxId: targetBoxId,
                Tag: SyncPayload.Str(payload, "tag"),
                WeightGram: SyncPayload.Dec(payload, "weight", "weightGram"),
                MoltingStage: stage,
                CrabType: SyncPayload.Str(payload, "crabType"),
                Gender: SyncPayload.Str(payload, "gender"),
                CarapaceWidthMm: SyncPayload.Dec(payload, "carapaceWidthMm"),
                CarapaceLengthMm: SyncPayload.Dec(payload, "carapaceLengthMm"),
                InitialCondition: SyncPayload.Str(payload, "initialCondition"),
                Condition: condition,
                Notes: SyncPayload.Str(payload, "notes")), HttpContext.RequestAborted);
            Done(inbox, processed, item);
            return;
        }
        else
        {
            // A repeated create is not a transfer/overwrite and cannot reveal
            // or acknowledge an existing crab outside the actor's assignment.
            var existingBoxId = crab.BoxId ?? (await _uow.CrabBoxAllocations.FindAsync(
                allocation => allocation.CrabId == crab.Id && allocation.EndTime == null,
                HttpContext.RequestAborted)).OrderByDescending(a => a.StartTime).FirstOrDefault()?.BoxId;
            if (existingBoxId is not Guid scopedBox || crab.Status is not (CrabStatus.Alive or CrabStatus.Molting))
            {
                Fail(inbox, failed, item, "Không thể đăng ký lại cua đã tồn tại hoặc không có hộp hợp lệ.");
                return;
            }
            await _areas.EnsureBoxAsync(scopedBox, manage: false, HttpContext.RequestAborted);
            // Exact replays are already acknowledged by the actor+key inbox.
            // Another key claiming the same UUID is a conflict, not a new creation.
            Conflict(inbox, failed, item);
            return;
        }

    }

    async Task ApplyTransfer(
        SyncBatchItem item, SyncInboxItem inbox, List<string> processed, List<string> failed)
    {
        if (!Guid.TryParse(item.EntityId, out var crabId))
        {
            Fail(inbox, failed, item, "transfer_crab cần entityId Guid.");
            return;
        }

        var payload = item.Payload ?? new Dictionary<string, object?>();
        if (!Guid.TryParse(SyncPayload.Str(payload, "destinationBoxId"), out var dest) || dest == Guid.Empty)
        {
            Fail(inbox, failed, item, "transfer_crab cần destinationBoxId.");
            return;
        }

        if (!Guid.TryParse(SyncPayload.Str(payload, "sourceBoxId"), out var source) || source == Guid.Empty)
        {
            Fail(inbox, failed, item, "transfer_crab cần sourceBoxId để tránh ghi đè lần chuyển mới hơn.");
            return;
        }
        var crab = await _db.Crabs.FindAsync(crabId);
        if (crab is null) { Fail(inbox, failed, item, "Không tìm thấy cua."); return; }
        if (crab.BoxId is not Guid current) { Fail(inbox, failed, item, "Cua không có hộp hiện tại."); return; }
        await _areas.EnsureBoxAsync(current, false, HttpContext.RequestAborted);
        if (current != source || ServerWins(item, crab.UpdatedAt ?? crab.CreatedAt))
        {
            Conflict(inbox, failed, item); return;
        }
        await _farmHistory.TransferCrabInExistingTransactionAsync(
    new MobileTransferCrabRequest(
        crabId,
        dest,
        source),
    HttpContext.RequestAborted);
        Done(inbox, processed, item);
    }

    async Task ApplyUpdateBox(
        SyncBatchItem item, SyncInboxItem inbox, List<string> processed, List<string> failed)
    {
        var payload = SyncPayload.MergeNested(item.Payload, "box");
        if (!Guid.TryParse(item.EntityId, out var boxId))
        {
            Fail(inbox, failed, item, "update_box cần entityId Guid.");
            return;
        }

        var box = await _db.Boxes.FindAsync(boxId);
        if (box == null)
        {
            Fail(inbox, failed, item, "Không tìm thấy hộp.");
            return;
        }
        await _areas.EnsureBoxAsync(
            box.Id, manage: false, HttpContext.RequestAborted);

        if (ServerWins(item, box.UpdatedAt ?? box.CreatedAt))
        {
            Conflict(inbox, failed, item);
            return;
        }

        var code = SyncPayload.Str(payload, "code", "qrCode");
        if (!string.IsNullOrWhiteSpace(code))
        {
            Fail(inbox, failed, item,
                "Farm Staff không được sửa mã hộp qua đồng bộ vận hành.");
            return;
        }
        var status = SyncPayload.Str(payload, "status");
        if (string.IsNullOrWhiteSpace(status))
        {
            Fail(inbox, failed, item, "update_box cần payload.status.");
            return;
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!BoxStatuses.IsValid(status))
            {
                Fail(inbox, failed, item,
                    $"Trạng thái hộp không hợp lệ: {status}.");
                return;
            }
            var oldStatus = box.Status;
            var nextStatus = BoxStatuses.Normalize(status);
            var hasCrab = await _db.CrabBoxAllocations.AnyAsync(x => x.BoxId == box.Id && x.EndTime == null, HttpContext.RequestAborted)
                || await _db.Crabs.AnyAsync(x => x.BoxId == box.Id && (x.Status == CrabStatus.Alive || x.Status == CrabStatus.Molting || x.Status == CrabStatus.Quarantined || x.Status == CrabStatus.PendingDeath), HttpContext.RequestAborted);
            if (!SyncMutationPolicy.IsBoxStatusConsistent(nextStatus, hasCrab) || box.IsOccupied != hasCrab)
            {
                Fail(inbox, failed, item, "Trạng thái hộp không khớp phân bổ cua; dùng luồng chuyển hộp/thu hoạch.");
                return;
            }
            box.Status = nextStatus;
            if (!string.Equals(oldStatus, nextStatus, StringComparison.OrdinalIgnoreCase))
            {
                _db.BoxStatusHistories.Add(new BoxStatusHistory
                {
                    BoxId = box.Id,
                    OldStatus = oldStatus,
                    NewStatus = nextStatus,
                    OldIsOccupied = box.IsOccupied,
                    NewIsOccupied = box.IsOccupied,
                    ChangedAt = DateTime.UtcNow,
                    Reason = "Offline sync",
                    ChangedByUserId = (await _areas.CurrentUserAsync(
                        HttpContext.RequestAborted))?.Id
                });
            }
        }
        box.UpdatedAt = DateTime.UtcNow;
        Done(inbox, processed, item);
    }

    private static readonly JsonSerializerOptions OperationJson = new(JsonSerializerDefaults.Web);

    private async Task ApplyOperationLog(
        SyncBatchItem item, SyncInboxItem inbox, List<string> processed, List<string> failed, bool create)
    {
        if (!Guid.TryParse(item.EntityId, out var id) || id == Guid.Empty)
            throw AppException.BadRequest("Mã phiếu công việc không hợp lệ.");

        var ct = HttpContext.RequestAborted;
        var payload = SyncPayload.MergeNested(item.Payload, "operation");
        var json = JsonSerializer.SerializeToElement(payload);
        var request = json.Deserialize<CreateFarmOperationRequest>(OperationJson)
            ?? throw AppException.BadRequest("Thiếu thông tin phiếu công việc.");
        var actor = await _areas.CurrentUserAsync(ct) ?? throw AppException.Unauthorized();
        if (request.Id.HasValue && request.Id != id ||
            request.OperatorId.HasValue && request.OperatorId != actor.Id)
            throw AppException.Forbidden("Mã phiếu hoặc người ghi không khớp.");

        if (create)
        {
            await _operations.CreateAsync(request with { Id = id }, ct);
        }
        else
        {
            var op = await _uow.FarmOperations.GetByIdAsync(id, ct)
                ?? throw AppException.NotFound("Farm operation");
            if (op.OperatorId != actor.Id)
                throw AppException.Forbidden("Chỉ nhân viên tạo phiếu được sửa.");
            if (ServerWins(item, op.UpdatedAt ?? op.CreatedAt))
            {
                Conflict(inbox, failed, item);
                return;
            }
            await _operations.UpdateAsync(id, json.Deserialize<UpdateFarmOperationRequest>(OperationJson)!, ct);
        }
        Done(inbox, processed, item);
    }
}
