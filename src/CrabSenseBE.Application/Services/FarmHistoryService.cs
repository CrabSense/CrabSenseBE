using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.DTOs.Media;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
namespace CrabSenseBE.Application.Services;

/// <summary>
/// Lịch sử nuôi: allocation cua↔box, molting, trạng thái hộp + timeline.
/// </summary>
public class FarmHistoryService : IFarmHistoryService
{
    private readonly IUnitOfWork _uow;
    private readonly IPublicImageStorage _images;
    private readonly ICurrentUserService? _currentUser;
    private readonly FarmAreaScope _areas;

    public FarmHistoryService(
        IUnitOfWork uow,
        IPublicImageStorage images,
        ICurrentUserService? currentUser)
    {
        _uow = uow;
        _images = images;
        _currentUser = currentUser;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    // ─── Allocation ─────────────────────────────────────────────────────────

    public Task<ApiResponse<CrabBoxAllocationDto>> AllocateCrabAsync(
        AllocateCrabRequest req,
        CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt => AllocateCrabCoreAsync(req, transactionCt),
            ct);
    }

    private async Task<ApiResponse<CrabBoxAllocationDto>> AllocateCrabCoreAsync(
        AllocateCrabRequest req,
        CancellationToken ct)
    {
        var boxId = req.DestinationBoxId is Guid dest && dest != Guid.Empty
            ? dest
            : req.BoxId;
        if (boxId == Guid.Empty)
            throw AppException.BadRequest("BoxId / DestinationBoxId is required.");
        if (req.CrabId == Guid.Empty)
            throw AppException.BadRequest("CrabId is required.");

        var crab = await _uow.Crabs.GetByIdAsync(req.CrabId, ct)
            ?? throw AppException.NotFound("Crab");
        if (!IsCrabAlive(crab))
            throw AppException.BadRequest(
                crab.Status == CrabStatus.Harvested || crab.Status == CrabStatus.Sold
                    ? "Cua này đã được thu hoạch."
                    : "Không thể chuyển hộp cho cua đã chết.");

        await EnsureCrabAreaAsync(crab, ct);
        var previousBoxId = GetCrabBoxId(crab);
        if (previousBoxId == Guid.Empty && _currentUser is not null)
            previousBoxId = (await _uow.CrabBoxAllocations.FindAsync(a => a.CrabId == crab.Id && a.EndTime == null, ct))
                .OrderByDescending(a => a.StartTime).FirstOrDefault()?.BoxId ?? Guid.Empty;
        if (previousBoxId != Guid.Empty && previousBoxId == boxId)
            throw AppException.BadRequest("Không thể chuyển cua vào chính hộp hiện tại.");

        var box = await _uow.Boxes.GetByIdAsync(boxId, ct)
            ?? throw AppException.NotFound("Box");
        await _areas.EnsureBoxAsync(box.Id, manage: false, ct);
        if (previousBoxId != Guid.Empty)
            await _areas.EnsureBoxAsync(previousBoxId, manage: false, ct);
        if (IsBoxUnusable(box.Status))
            throw AppException.BadRequest($"Hộp '{box.Code}' không thể sử dụng.");
        var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct)
            ?? throw AppException.NotFound("FarmingRow");
        if (!row.IsActive)
            throw AppException.BadRequest($"Farming row '{row.Name}' is inactive.");

        var areaId = req.FarmingAreaId is Guid fa && fa != Guid.Empty ? fa : row.FarmingAreaId;
        var rowId = req.FarmingRowId is Guid fr && fr != Guid.Empty ? fr : row.Id;

        if (rowId != row.Id)
            throw AppException.BadRequest("FarmingRowId does not match box.");
        if (areaId != row.FarmingAreaId)
            throw AppException.BadRequest("FarmingAreaId does not match box row.");

        var area = await _uow.FarmingAreas.GetByIdAsync(areaId, ct)
            ?? throw AppException.NotFound("FarmingArea");
        if (!area.IsActive)
            throw AppException.BadRequest($"Farming area '{area.Name}' is inactive.");

        if (crab.CrabLotId == Guid.Empty)
            throw AppException.BadRequest("Cua chưa được gắn Crab Lot.");
        _ = await CrabLotRegistrationGuard.EnsureLotAllowsBoxAsync(
            _uow, crab.CrabLotId, boxId, ct);
        if (previousBoxId != Guid.Empty)
        {
            _ = await CrabLotRegistrationGuard.EnsureLotAllowsBoxAsync(
                _uow, crab.CrabLotId, previousBoxId, ct);
        }

        if (req.SourceBoxId is Guid src && src != Guid.Empty)
        {
            if (previousBoxId != src)
                throw AppException.Conflict("Crab is not in the given sourceBoxId.");
        }

        if (await HarvestLifecycleGuard.HasOpenReservationAsync(_uow, [crab.Id], ct))
            throw AppException.Conflict("Cua đang có nhiệm vụ hoặc phiếu thu hoạch chưa kết thúc. Cần xử lý trước khi chuyển hộp.");

        await CrabRegistrationRules.EnsureAvailableAsync(_uow, box, ct);

        // Use one timestamp for both the previous allocation closure
        // and the destination allocation start.
        var allocationChangedAt = DateTime.UtcNow;

        var open = (await _uow.CrabBoxAllocations.FindAsync(
            a => a.CrabId == req.CrabId && a.EndTime == null,
            ct)).ToList();

        // Multiple open allocations indicate historical integrity
        // corruption and must not be silently repaired by a transfer.
        if (open.Count > 1)
        {
            throw AppException.Conflict(
                "The crab has multiple open box allocations. "
                + "Allocation integrity must be reconciled before transfer.");
        }

        foreach (var allocation in open)
        {
            if (allocation.StartTime > allocationChangedAt)
            {
                throw AppException.Conflict(
                    "The existing allocation has an invalid start timestamp.");
            }

            allocation.EndTime = allocationChangedAt;

            _uow.CrabBoxAllocations.Update(allocation);
        }

        // Persist the previous allocation closure before inserting
        // a replacement allocation. Both persistence phases remain
        // inside the same serializable transaction.
        if (open.Count > 0)
        {
            await _uow.SaveChangesAsync(ct);
        }


        if (previousBoxId != Guid.Empty && previousBoxId != boxId)
        {
            var prevBox = await _uow.Boxes.GetByIdAsync(previousBoxId, ct);
            if (prevBox is not null)
            {
                var stillAlloc = await _uow.CrabBoxAllocations.FindAsync(
                    a => a.BoxId == prevBox.Id && a.EndTime == null && a.CrabId != crab.Id, ct);
                if (!stillAlloc.Any() && !await _uow.Crabs.AnyAsync(c =>
                    c.BoxId == prevBox.Id && c.Id != crab.Id &&
                    (c.Status == CrabStatus.Alive || c.Status == CrabStatus.Molting || c.Status == CrabStatus.Quarantined), ct))
                    await ApplyBoxStatusAsync(prevBox, BoxStatuses.Empty, false, "Crab moved out", ct);
            }
        }

        var alloc = new CrabBoxAllocation
        {
            CrabId = req.CrabId,
            BoxId = boxId,
            StartTime = allocationChangedAt,
            Notes = req.Notes
        };
        await _uow.CrabBoxAllocations.AddAsync(alloc, ct);

        crab.BoxId = boxId;
        crab.BoxAllocations.Add(alloc);
        _uow.Crabs.Update(crab);

        await ApplyBoxStatusAsync(box, crab.Status == CrabStatus.Quarantined ? BoxStatuses.Quarantine
            : crab.Status == CrabStatus.Molting || crab.Condition == CrabCondition.Softshell ? BoxStatuses.Molting : BoxStatuses.Active,
            true, "Crab allocated", ct);
        await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
        {
            CrabId = crab.Id,
            OldCondition = crab.Condition,
            NewCondition = crab.Condition,
            OldStatus = crab.Status,
            NewStatus = crab.Status,
            ChangedByUserId = _currentUser is null ? null : CurrentUserId(),
            Source = previousBoxId == Guid.Empty ? "assignment" : "transfer",
            Reason = previousBoxId == Guid.Empty
                ? $"Gán cua vào hộp {box.Code}"
                : string.IsNullOrWhiteSpace(req.Notes)
                    ? $"Chuyển cua sang hộp {box.Code}"
                    : $"Chuyển cua sang hộp {box.Code}|{req.Notes}"
        }, ct);

        var administratorId = CurrentUserId();
        if (administratorId != Guid.Empty)
        {
            await _uow.OperationLogs.AddAsync(new OperationLog
            {
                UserId = administratorId,
                Action = previousBoxId == Guid.Empty ? "crab_assigned" : "crab_transferred",
                EntityType = "Crab",
                EntityId = crab.Id,
                Details = previousBoxId == Guid.Empty
                    ? $"Gán cua {crab.Code} vào hộp {box.Code}"
                    : string.IsNullOrWhiteSpace(req.Notes)
                        ? $"Chuyển cua {crab.Code} sang hộp {box.Code}"
                        : $"Chuyển cua {crab.Code} sang hộp {box.Code} — {req.Notes}"
            }, ct);
        }

        await _uow.SaveChangesAsync(ct);
        return ApiResponse<CrabBoxAllocationDto>.Ok(MapAlloc(alloc), "Allocated.");
    }

    public Task<ApiResponse<CrabBoxAllocationDto>>
    TransferCrabAsync(
        MobileTransferCrabRequest req,
        CancellationToken ct = default)
{
    return AllocateCrabAsync(
        BuildTransferAllocationRequest(req),
        ct);
}

/// <inheritdoc />
public Task<ApiResponse<CrabBoxAllocationDto>>
    TransferCrabInExistingTransactionAsync(
        MobileTransferCrabRequest req,
        CancellationToken ct = default)
{
    ct.ThrowIfCancellationRequested();

    _uow.EnsureActiveDatabaseTransaction();

    return AllocateCrabCoreAsync(
        BuildTransferAllocationRequest(req),
        ct);
}

/// <summary>
/// Builds the same allocation request for both online
/// and offline crab transfers.
/// </summary>
private AllocateCrabRequest BuildTransferAllocationRequest(
    MobileTransferCrabRequest req)
{
    var dest =
        req.TargetBoxId is Guid target &&
        target != Guid.Empty
            ? target
            : req.DestinationBoxId;

    if (string.Equals(
            (req.ReasonCode ?? "").Trim(),
            "OTHER",
            StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrWhiteSpace(req.ReasonText)
        && string.IsNullOrWhiteSpace(req.Notes)
        && string.IsNullOrWhiteSpace(req.Note))
    {
        throw AppException.BadRequest(
            "Nhập lý do chuyển hộp.");
    }

    var notes = ComposeTransferNotes(req);

    return new AllocateCrabRequest(
        req.CrabId,
        dest,
        FarmingAreaId: req.TargetFarmAreaId,
        FarmingRowId: req.TargetRowId,
        Notes: notes,
        SourceBoxId: req.SourceBoxId,
        DestinationBoxId: dest);
}

    public async Task<ApiResponse<IEnumerable<CrabBoxAllocationDto>>> GetAllocationsByCrabAsync(
        Guid crabId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var list = await _uow.CrabBoxAllocations.FindAsync(a => a.CrabId == crabId, ct);
        return ApiResponse<IEnumerable<CrabBoxAllocationDto>>.Ok(
            FilterByRange(list, a => a.StartTime, from, to).Select(MapAlloc));
    }

    public async Task<ApiResponse<IEnumerable<CrabBoxAllocationDto>>> GetAllocationsByBoxAsync(
        Guid boxId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        await _areas.EnsureBoxAsync(boxId, manage: false, ct);
        var list = await _uow.CrabBoxAllocations.FindAsync(a => a.BoxId == boxId, ct);
        return ApiResponse<IEnumerable<CrabBoxAllocationDto>>.Ok(
            FilterByRange(list, a => a.StartTime, from, to).Select(MapAlloc));
    }


    public Task<ApiResponse<CrabBoxAllocationDto>>
        UpdateAllocationAsync(
            Guid id,
            UpdateAllocationRequest req,
            CancellationToken ct = default)
    {
        return _uow.ExecuteSerializableAsync(
            transactionCt =>
                UpdateAllocationCoreAsync(
                    id,
                    req,
                    transactionCt),
            ct);
    }

    private async Task<ApiResponse<CrabBoxAllocationDto>>
        UpdateAllocationCoreAsync(
            Guid id,
            UpdateAllocationRequest req,
            CancellationToken ct)
    {

        var a = await _uow.CrabBoxAllocations.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Allocation");
        await _areas.EnsureBoxAsync(a.BoxId, manage: false, ct);
        // Protect the original allocation identity and timestamps
// used by the canonical stocking summary.
var registeredCrab =
    await _uow.Crabs.GetByIdAsync(a.CrabId, ct)
    ?? throw AppException.Conflict(
        "The crab associated with the allocation is missing.");

if (registeredCrab.InitialRegistrationDataVersion is 1 or 2 &&
    registeredCrab.InitialBoxAllocationId == a.Id)
{
    if (req.StartTime.HasValue &&
        req.StartTime.Value != a.StartTime)
    {
        throw AppException.Conflict(
            "The canonical initial allocation start time " +
            "cannot be modified.");
    }

    if (req.EndTime.HasValue &&
        req.EndTime.Value != a.EndTime)
    {
        throw AppException.Conflict(
            "The canonical initial allocation end time " +
            "cannot be modified through history correction.");
    }
}
        var previous = JsonSerializer.Serialize(a);
        if (a.EndTime is null && req.EndTime.HasValue)
            throw AppException.Conflict("Không đóng phân bổ đang hoạt động qua sửa lịch sử; dùng chuyển hộp hoặc kết thúc vòng đời.");
        if (req.StartTime > DateTime.UtcNow.AddMinutes(5) || req.EndTime > DateTime.UtcNow.AddMinutes(5))
            throw AppException.BadRequest("Thời điểm phân bổ không được ở tương lai.");

        if (req.StartTime.HasValue)
            a.StartTime = req.StartTime.Value;
        if (req.EndTime.HasValue)
            a.EndTime = req.EndTime.Value;
        // explicit null end = reopen? only set when provided; allow clear via MinValue hack — keep simple: EndTime nullable only update when HasValue
        if (req.Notes is not null)
            a.Notes = req.Notes;

        if (a.EndTime.HasValue && a.EndTime.Value < a.StartTime)
            throw AppException.BadRequest("EndTime must be >= StartTime.");

        _uow.CrabBoxAllocations.Update(a);
        await AddCorrectionAsync(
            a.CrabId, "allocation", a.Id, "update",
            previous, JsonSerializer.Serialize(a),
            string.IsNullOrWhiteSpace(req.Notes)
                ? "Farm Manager corrected allocation history."
                : req.Notes.Trim(),
            ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<CrabBoxAllocationDto>.Ok(MapAlloc(a), "Allocation updated.");
    }

    public async Task<ApiResponse> DeleteAllocationAsync(Guid id, CancellationToken ct = default)
    {
        var a = await _uow.CrabBoxAllocations.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("Allocation");
        await _areas.EnsureBoxAsync(a.BoxId, manage: false, ct);
        if (a.EndTime is null)
            throw AppException.BadRequest(
                "Cannot delete an open allocation (EndTime=null). Close it first or move the crab.");
        throw AppException.Conflict(
            "Lịch sử phân hộp đã xác nhận không được xóa vĩnh viễn. Hãy sửa bản ghi để giữ audit.");
    }

    // ─── Molting ────────────────────────────────────────────────────────────

    public async Task<ApiResponse<MoltingRecordDto>> CreateMoltingAsync(
        CreateMoltingRecordRequest req, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(req.CrabId, ct)
            ?? throw AppException.NotFound("Crab");

        await EnsureCrabAreaAsync(crab, ct);
        if (crab.Status is not (CrabStatus.Alive or CrabStatus.Molting))
            throw AppException.Conflict("Không ghi lột xác cho cua đã kết thúc, mất dấu hoặc đang cách ly.");
        var moltTime = req.MoltTime ?? DateTime.UtcNow;
        ValidateMoltMeasurements(moltTime, req.StartedAt, req.CompletedAt, req.WeightBeforeGram, req.WeightAfterGram,
            req.ShellWidthBeforeMm, req.ShellLengthBeforeMm, req.ShellWidthAfterMm, req.ShellLengthAfterMm);
        if (moltTime < crab.StockedAt || (crab.MoltedAt.HasValue && moltTime < crab.MoltedAt.Value))
            throw AppException.Conflict("Không ghi sự kiện lột cũ đè lên trạng thái hiện tại.");
        var result = NormalizeMoltResult(req.Result);
        var source = "manual";
        var currentBox = GetCrabBoxIdOrNull(crab);
        if (currentBox is null && _currentUser is not null)
            currentBox = (await _uow.CrabBoxAllocations.FindAsync(a => a.CrabId == crab.Id && a.EndTime == null, ct))
                .OrderByDescending(a => a.StartTime).FirstOrDefault()?.BoxId;
        if (req.BoxId is Guid requested && requested != currentBox)
            throw AppException.BadRequest("Hộp lột xác phải là hộp hiện tại của cua.");
        Guid? boxId = currentBox;
        Box? box = null;
        if (boxId is Guid resolvedBox)
        {
            box = await _uow.Boxes.GetByIdAsync(resolvedBox, ct)
                ?? throw AppException.NotFound("Box");
            await _areas.EnsureBoxAsync(resolvedBox, manage: false, ct);
        }
        else
            await EnsureCrabAreaAsync(crab, ct);

        if (req.CompletedAt.HasValue && req.StartedAt.HasValue && req.CompletedAt < req.StartedAt)
            throw AppException.BadRequest("CompletedAt must be greater than or equal to StartedAt.");

        var record = new MoltingRecord
        {
            CrabId = req.CrabId,
            BoxId = boxId,
            MoltTime = moltTime,
            StartedAt = req.StartedAt,
            CompletedAt = req.CompletedAt,
            WeightBeforeGram = req.WeightBeforeGram,
            WeightAfterGram = req.WeightAfterGram,
            ShellWidthBeforeMm = req.ShellWidthBeforeMm,
            ShellLengthBeforeMm = req.ShellLengthBeforeMm,
            ShellWidthAfterMm = req.ShellWidthAfterMm,
            ShellLengthAfterMm = req.ShellLengthAfterMm,
            CameraId = string.IsNullOrWhiteSpace(req.CameraId) ? null : req.CameraId.Trim(),
            Result = result,
            Source = source,
            Notes = req.Notes,
            PhotoUrlsJson = "[]"
        };
        await _uow.MoltingRecords.AddAsync(record, ct);

        var actor = await _areas.CurrentUserAsync(ct);
        if (actor != null)
            await BoxActivityLog.AddAsync(_uow, boxId, actor.Id, "box_molting", moltTime, ct);
        if (result == "success")
        {
            crab.MoltedAt = req.CompletedAt ?? moltTime;
            crab.MoltingStage = "softshell";
            var oldCondition = crab.Condition;
            var oldStatus = crab.Status;
            crab.Condition = CrabCondition.Softshell;
            crab.Status = CrabConditions.ToLifecycle(crab.Condition);
            await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
            {
                CrabId = crab.Id,
                OldCondition = oldCondition,
                NewCondition = crab.Condition,
                OldStatus = oldStatus,
                NewStatus = crab.Status,
                ChangedAt = moltTime,
                Source = source,
                ChangedByUserId = _currentUser is null ? null : CurrentUserId(),
                Reason = "Molting success"
            }, ct);
        }
        // A non-success observation does not prove a completed molt or death.
        if (result != "success")
        {
            var oldCondition = crab.Condition;
            var oldStatus = crab.Status;
            crab.Condition = CrabCondition.Problem;
            crab.Status = CrabStatus.Alive;
            crab.MoltingStage = "unknown";
            await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
            {
                CrabId = crab.Id, OldCondition = oldCondition, NewCondition = crab.Condition,
                OldStatus = oldStatus, NewStatus = crab.Status, ChangedAt = moltTime,
                Source = source, ChangedByUserId = actor?.Id,
                Reason = "Molting " + result + "; cần kiểm tra lại"
            }, ct);
        }
        if (req.WeightAfterGram.HasValue) crab.WeightGram = req.WeightAfterGram;
        if (req.ShellWidthAfterMm.HasValue) crab.CarapaceWidthMm = req.ShellWidthAfterMm;
        if (req.ShellLengthAfterMm.HasValue) crab.CarapaceLengthMm = req.ShellLengthAfterMm;
        if (crab.WeightGram is decimal measuredWeight &&
            (req.WeightAfterGram.HasValue || req.ShellWidthAfterMm.HasValue || req.ShellLengthAfterMm.HasValue))
        {
            await _uow.CrabWeightHistories.AddAsync(new CrabWeightHistory
            {
                CrabId = crab.Id,
                WeightGram = measuredWeight,
                CarapaceWidthMm = crab.CarapaceWidthMm,
                CarapaceLengthMm = crab.CarapaceLengthMm,
                MeasuredAt = req.CompletedAt ?? moltTime,
                RecordedByName = actor is null ? null : string.IsNullOrWhiteSpace(actor.FullName) ? actor.Username : actor.FullName,
                Source = source,
                Notes = req.Notes ?? "Molting observation"
            }, ct);
        }
        _uow.Crabs.Update(crab);

        if (box is not null)
            await ApplyBoxStatusAsync(box, result == "success" ? BoxStatuses.Molting : BoxStatuses.Watch,
                true, "Molting " + result + " recorded", ct);

        await _uow.SaveChangesAsync(ct);
        return ApiResponse<MoltingRecordDto>.Ok(MapMolt(record), "Molting recorded.");
    }

    public async Task<ApiResponse<IEnumerable<MoltingRecordDto>>> GetMoltingsByCrabAsync(
        Guid crabId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
        var list = await _uow.MoltingRecords.FindAsync(m => m.CrabId == crabId, ct);
        return ApiResponse<IEnumerable<MoltingRecordDto>>.Ok(
            FilterByRange(list, m => m.MoltTime, from, to).Select(MapMolt));
    }

    public async Task<ApiResponse<IEnumerable<MoltingRecordDto>>> GetMoltingsByBoxAsync(
        Guid boxId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        await _areas.EnsureBoxAsync(boxId, manage: false, ct);
        var list = await _uow.MoltingRecords.FindAsync(m => m.BoxId == boxId, ct);
        return ApiResponse<IEnumerable<MoltingRecordDto>>.Ok(
            FilterByRange(list, m => m.MoltTime, from, to).Select(MapMolt));
    }

    public async Task<ApiResponse<MoltingRecordDto>> UpdateMoltingAsync(
        Guid id, UpdateMoltingRecordRequest req, CancellationToken ct = default)
    {
        var record = await _uow.MoltingRecords.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("MoltingRecord");
        await EnsureMoltingAreaAsync(record, ct);
        if (record.IsVoided)
            throw AppException.Conflict("Bản ghi lột xác đã bị vô hiệu hóa.");
        var reason = string.IsNullOrWhiteSpace(req.CorrectionReason)
            ? null
            : req.CorrectionReason.Trim();
        if (reason is null)
            throw AppException.BadRequest("Cần ghi lý do chỉnh sửa lịch sử lột xác.");
        var previous = JsonSerializer.Serialize(record);

        if (req.BoxId.HasValue && req.BoxId != record.BoxId)
            throw AppException.Conflict("Không chuyển lịch sử lột sang hộp khác qua sửa bản ghi.");
        if (req.MoltTime.HasValue)
            record.MoltTime = req.MoltTime.Value;
        if (req.WeightAfterGram.HasValue)
            record.WeightAfterGram = req.WeightAfterGram.Value;
        if (req.Result is not null)
            record.Result = NormalizeMoltResult(req.Result);
        if (req.Source is not null && !string.Equals(req.Source, record.Source, StringComparison.OrdinalIgnoreCase))
            throw AppException.BadRequest("Không thay nguồn gốc bản ghi lột.");
        if (req.Notes is not null)
            record.Notes = req.Notes;
        if (req.StartedAt.HasValue) record.StartedAt = req.StartedAt;
        if (req.CompletedAt.HasValue) record.CompletedAt = req.CompletedAt;
        if (req.WeightBeforeGram.HasValue) record.WeightBeforeGram = req.WeightBeforeGram;
        if (req.ShellWidthBeforeMm.HasValue) record.ShellWidthBeforeMm = req.ShellWidthBeforeMm;
        if (req.ShellLengthBeforeMm.HasValue) record.ShellLengthBeforeMm = req.ShellLengthBeforeMm;
        if (req.ShellWidthAfterMm.HasValue) record.ShellWidthAfterMm = req.ShellWidthAfterMm;
        if (req.ShellLengthAfterMm.HasValue) record.ShellLengthAfterMm = req.ShellLengthAfterMm;
        if (req.CameraId is not null)
            record.CameraId = string.IsNullOrWhiteSpace(req.CameraId) ? null : req.CameraId.Trim();
        ValidateMoltMeasurements(record.MoltTime, record.StartedAt, record.CompletedAt, record.WeightBeforeGram,
            record.WeightAfterGram, record.ShellWidthBeforeMm, record.ShellLengthBeforeMm, record.ShellWidthAfterMm, record.ShellLengthAfterMm);

        _uow.MoltingRecords.Update(record);
        await AddCorrectionAsync(
            record.CrabId, "molting", record.Id, "update",
            previous, JsonSerializer.Serialize(record), reason, ct);
        // Historical correction does not overwrite the current observed lifecycle or weight.
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<MoltingRecordDto>.Ok(MapMolt(record), "Molting updated.");
    }

    public async Task<ApiResponse<MoltingRecordDto>> VoidMoltingAsync(
        Guid id, VoidCrabEventRequest req, CancellationToken ct = default)
    {
        var record = await _uow.MoltingRecords.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("MoltingRecord");
        await EnsureMoltingAreaAsync(record, ct);
        if (record.IsVoided)
            throw AppException.Conflict("Bản ghi lột xác đã bị vô hiệu hóa.");
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim();
        if (reason is null)
            throw AppException.BadRequest("Cần ghi lý do vô hiệu hóa.");
        var previous = JsonSerializer.Serialize(record);
        record.IsVoided = true;
        record.VoidedAt = DateTime.UtcNow;
        record.VoidedByUserId = CurrentUserId();
        record.VoidReason = reason;
        _uow.MoltingRecords.Update(record);
        await AddCorrectionAsync(
            record.CrabId, "molting", record.Id, "void",
            previous, JsonSerializer.Serialize(record), reason, ct);
        // Historical correction does not overwrite the current observed lifecycle or weight.
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<MoltingRecordDto>.Ok(
            MapMolt(record), "Molting record voided; history retained.");
    }

    // ─── Box farming status / history ───────────────────────────────────────

    public async Task<ApiResponse<BoxFarmingStatusDto>> GetBoxFarmingStatusAsync(
        Guid boxId, CancellationToken ct = default)
    {
        var box = await _uow.Boxes.GetByIdAsync(boxId, ct)
            ?? throw AppException.NotFound("Box");
        await _areas.EnsureBoxAsync(boxId, manage: false, ct);
        var dto = await BuildFarmingStatusAsync(box, ct);
        return ApiResponse<BoxFarmingStatusDto>.Ok(dto);
    }

    public async Task<ApiResponse<IEnumerable<BoxFarmingStatusDto>>> ListBoxesFarmingStatusAsync(
        Guid? farmingAreaId = null, Guid? farmingRowId = null, string? status = null, CancellationToken ct = default)
    {
        var allowedAreas = await _areas.SelectionAsync(farmingAreaId, ct);
        var boxes = (await _uow.Boxes.GetAllAsync(ct)).AsEnumerable();
        var rows = (await _uow.FarmingRows.GetAllAsync(ct)).ToDictionary(r => r.Id);
        if (allowedAreas is not null)
            boxes = boxes.Where(box =>
                rows.TryGetValue(box.FarmingRowId, out var row)
                && allowedAreas.Contains(row.FarmingAreaId));

        if (farmingRowId.HasValue)
            boxes = boxes.Where(b => b.FarmingRowId == farmingRowId.Value);
        if (farmingAreaId.HasValue)
            boxes = boxes.Where(b =>
                rows.TryGetValue(b.FarmingRowId, out var r) && r.FarmingAreaId == farmingAreaId.Value);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = status.Trim();
            boxes = boxes.Where(b => string.Equals(b.Status, st, StringComparison.OrdinalIgnoreCase));
        }

        var list = new List<BoxFarmingStatusDto>();
        foreach (var box in boxes.OrderBy(b => b.Code))
            list.Add(await BuildFarmingStatusAsync(box, ct));

        return ApiResponse<IEnumerable<BoxFarmingStatusDto>>.Ok(list);
    }

    public async Task<ApiResponse<IEnumerable<BoxStatusHistoryDto>>> GetBoxStatusHistoryAsync(
        Guid boxId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        _ = await _uow.Boxes.GetByIdAsync(boxId, ct) ?? throw AppException.NotFound("Box");
        await _areas.EnsureBoxAsync(boxId, manage: false, ct);
        var list = await _uow.BoxStatusHistories.FindAsync(h => h.BoxId == boxId, ct);
        return ApiResponse<IEnumerable<BoxStatusHistoryDto>>.Ok(
            FilterByRange(list, h => h.ChangedAt, from, to)
                .Select(MapStatusHist));
    }

    public async Task<ApiResponse<IEnumerable<BoxStatusHistoryDayDto>>> GetDailyBoxStatusHistoryAsync(
        int days = 7, CancellationToken ct = default)
    {
        var dayCount = Math.Clamp(days, 1, 31);
        var today = DateTime.UtcNow.Date;
        var allowedBoxIds = await ScopedBoxIdsAsync(ct);
        var boxQuery = _uow.Boxes.Query().AsNoTracking();
        if (allowedBoxIds is not null)
            boxQuery = boxQuery.Where(b => allowedBoxIds.Contains(b.Id));
        var boxes = await boxQuery.Select(b => new { b.Id, b.Status, b.IsOccupied }).ReadListAsync(ct);
        var boxIds = boxes.Select(b => b.Id).ToArray();
        var crabs = await _uow.Crabs.Query().AsNoTracking()
            .Where(c => c.BoxId.HasValue && boxIds.Contains(c.BoxId.Value))
            .Select(c => new { c.BoxId, c.Condition }).ReadListAsync(ct);
        var conditionsByBox = crabs
            .GroupBy(c => c.BoxId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(c => (CrabCondition?)c.Condition)
                    .OrderByDescending(ConditionPriority)
                    .FirstOrDefault());
        var start = today.AddDays(1 - dayCount);
        var end = today.AddDays(1);
        var events = await _uow.BoxStatusHistories.Query().AsNoTracking()
            .Where(h => boxIds.Contains(h.BoxId) && h.ChangedAt >= start && h.ChangedAt < end)
            .OrderByDescending(h => h.ChangedAt).ThenByDescending(h => h.Id)
            .ReadListAsync(ct);
        var states = boxes.ToDictionary(
            b => b.Id,
            b => (
                status: b.Status,
                occupied: b.IsOccupied,
                condition: conditionsByBox.GetValueOrDefault(b.Id)));
        var result = new List<BoxStatusHistoryDayDto>(dayCount);

        for (var offset = 0; offset < dayCount; offset++)
        {
            var date = today.AddDays(-offset);
            var dailyEvents = events.Where(h => h.ChangedAt.Date == date).ToList();
            var counts = new int[5];
            if (dailyEvents.Count > 0)
            {
                foreach (var state in states.Values)
                    counts[StatusBucket(state.status, state.occupied, state.condition)]++;

                result.Add(new BoxStatusHistoryDayDto(DateOnly.FromDateTime(date),
                    counts[0], counts[1], counts[2], counts[3], counts[4]));
            }

            foreach (var history in dailyEvents)
            {
                if (states.ContainsKey(history.BoxId))
                    states[history.BoxId] = (
                        history.OldStatus ?? states[history.BoxId].status,
                        history.OldIsOccupied ?? states[history.BoxId].occupied,
                        null);
            }
        }

        return ApiResponse<IEnumerable<BoxStatusHistoryDayDto>>.Ok(
            result.OrderBy(item => item.Date));
    }

    public async Task<ApiResponse<IEnumerable<CrabStatusHistoryDayDto>>> GetDailyCrabStatusHistoryAsync(
        int days = 7, CancellationToken ct = default)
    {
        var dayCount = Math.Clamp(days, 1, 31);
        var today = DateTime.UtcNow.Date;
        var allowedBoxIds = await ScopedBoxIdsAsync(ct);
        // Current snapshot reports must not reveal a crab that has moved out
        // of the actor's area merely because it once occupied an allowed box.
        var crabQuery = _uow.Crabs.Query().AsNoTracking();
        if (allowedBoxIds is not null)
        {
            var allocations = _uow.CrabBoxAllocations.Query();
            crabQuery = crabQuery.Where(c => allowedBoxIds.Contains(c.BoxId ??
                allocations.Where(a => a.CrabId == c.Id)
                    .OrderByDescending(a => a.StartTime).ThenByDescending(a => a.Id)
                    .Select(a => (Guid?)a.BoxId).FirstOrDefault() ?? Guid.Empty));
        }
        var crabs = await crabQuery.Select(c => new { c.Id, c.Status, c.Condition }).ReadListAsync(ct);
        var crabIds = crabs.Select(c => c.Id).ToArray();
        var start = today.AddDays(1 - dayCount);
        var end = today.AddDays(1);
        var events = await _uow.CrabStatusHistories.Query().AsNoTracking()
            .Where(h => crabIds.Contains(h.CrabId) && h.ChangedAt >= start && h.ChangedAt < end)
            .OrderByDescending(h => h.ChangedAt).ThenByDescending(h => h.Id)
            .ReadListAsync(ct);
        var states = crabs.ToDictionary(
            c => c.Id,
            c => (status: c.Status, condition: c.Condition));
        var result = new List<CrabStatusHistoryDayDto>(dayCount);

        for (var offset = 0; offset < dayCount; offset++)
        {
            var date = today.AddDays(-offset);
            var dailyEvents = events.Where(h => h.ChangedAt.Date == date).ToList();
            if (dailyEvents.Count > 0)
            {
                var counts = new int[5];
                foreach (var state in states.Values)
                {
                    var occupied = state.status is CrabStatus.Alive
                        or CrabStatus.Molting
                        or CrabStatus.Quarantined;
                    counts[StatusBucket(
                        state.status.ToString(), occupied, state.condition)]++;
                }

                result.Add(new CrabStatusHistoryDayDto(
                    DateOnly.FromDateTime(date),
                    counts[0], counts[1], counts[2], counts[3], counts[4]));
            }

            foreach (var history in dailyEvents)
            {
                if (states.ContainsKey(history.CrabId))
                {
                    states[history.CrabId] = (
                        history.OldStatus ?? states[history.CrabId].status,
                        history.OldCondition ?? states[history.CrabId].condition);
                }
            }
        }

        if (result.Count == 0 && crabs.Count > 0)
        {
            var counts = new int[5];
            foreach (var state in states.Values)
            {
                var occupied = state.status is CrabStatus.Alive
                    or CrabStatus.Molting
                    or CrabStatus.Quarantined;
                counts[StatusBucket(
                    state.status.ToString(), occupied, state.condition)]++;
            }

            result.Add(new CrabStatusHistoryDayDto(
                DateOnly.FromDateTime(today),
                counts[0], counts[1], counts[2], counts[3], counts[4]));
        }

        return ApiResponse<IEnumerable<CrabStatusHistoryDayDto>>.Ok(
            result.OrderBy(item => item.Date));
    }

    private static int StatusBucket(
        string? status, bool occupied, CrabCondition? condition = null)
    {
        if (!occupied || string.Equals(status, BoxStatuses.Empty, StringComparison.OrdinalIgnoreCase))
            return 4;
        if (condition is CrabCondition.Problem)
            return 3;
        if (condition is CrabCondition.Premolt or CrabCondition.Weak)
            return 1;
        if (condition is CrabCondition.Molting or CrabCondition.Softshell)
            return 2;
        if (string.Equals(status, BoxStatuses.Molting, StringComparison.OrdinalIgnoreCase))
            return 2;
        if (string.Equals(status, BoxStatuses.Quarantine, StringComparison.OrdinalIgnoreCase))
            return 3;
        if (string.Equals(status, BoxStatuses.Maintenance, StringComparison.OrdinalIgnoreCase))
            return 1;
        return 0;
    }

    private static int ConditionPriority(CrabCondition? condition) => condition switch
    {
        CrabCondition.Problem => 5,
        CrabCondition.Molting or CrabCondition.Softshell => 4,
        CrabCondition.Premolt or CrabCondition.Weak => 3,
        CrabCondition.Normal => 2,
        _ => 0
    };

    public async Task<ApiResponse<BoxStatusHistoryDto>> UpdateBoxStatusHistoryAsync(
        Guid id, UpdateBoxStatusHistoryRequest req, CancellationToken ct = default)
    {
        var h = await _uow.BoxStatusHistories.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("BoxStatusHistory");
        await _areas.EnsureBoxAsync(h.BoxId, manage: false, ct);
        var previous = JsonSerializer.Serialize(h);

        if (req.OldStatus is not null) h.OldStatus = req.OldStatus;
        if (req.NewStatus is not null)
        {
            if (!BoxStatuses.IsValid(req.NewStatus))
                throw AppException.BadRequest(
                    $"Invalid box status '{req.NewStatus}'. Allowed: {string.Join(", ", BoxStatuses.All)}");
            h.NewStatus = BoxStatuses.Normalize(req.NewStatus);
        }
        if (req.OldIsOccupied.HasValue) h.OldIsOccupied = req.OldIsOccupied;
        if (req.NewIsOccupied.HasValue) h.NewIsOccupied = req.NewIsOccupied.Value;
        if (req.ChangedAt.HasValue) h.ChangedAt = req.ChangedAt.Value;
        if (req.Reason is not null) h.Reason = req.Reason;

        _uow.BoxStatusHistories.Update(h);
        await ConfigAudit.WriteAsync(
            _uow, CurrentUserId(), "CorrectBoxStatusHistory",
            "BoxStatusHistory", h.Id,
            JsonSerializer.Serialize(new
            {
                Previous = previous,
                Current = JsonSerializer.Serialize(h),
                Reason = req.Reason
            }),
            ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<BoxStatusHistoryDto>.Ok(MapStatusHist(h), "Box status history updated.");
    }

    public async Task<ApiResponse> DeleteBoxStatusHistoryAsync(Guid id, CancellationToken ct = default)
    {
        var h = await _uow.BoxStatusHistories.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("BoxStatusHistory");
        await _areas.EnsureBoxAsync(h.BoxId, manage: false, ct);
        throw AppException.Conflict(
            "Lịch sử trạng thái hộp đã xác nhận không được xóa vĩnh viễn. Hãy sửa bản ghi để giữ audit.");
    }

    public async Task<ApiResponse<IEnumerable<BoxFarmingEventDto>>> GetBoxFarmingTimelineAsync(
        Guid boxId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        _ = await _uow.Boxes.GetByIdAsync(boxId, ct) ?? throw AppException.NotFound("Box");
        await _areas.EnsureBoxAsync(boxId, manage: false, ct);

        var events = new List<BoxFarmingEventDto>();

        var occupantIds = (await _uow.Crabs.FindAsync(c => c.BoxId == boxId, ct))
            .Select(c => c.Id)
            .ToHashSet();

        var allocs = await _uow.CrabBoxAllocations.FindAsync(
            a => a.BoxId == boxId || occupantIds.Contains(a.CrabId), ct);

        // Bao gồm cả cua hiện tại và cua từng có allocation trong box này.
        var relatedCrabIds = occupantIds
            .Concat(allocs.Select(a => a.CrabId))
            .ToHashSet();
        foreach (var a in FilterByRange(allocs, x => x.StartTime, from, to))
        {
            events.Add(new BoxFarmingEventDto(
                "allocation_start", a.StartTime,
                $"Crab {a.CrabId} entered box", a.CrabId, a.Id));
            if (a.EndTime.HasValue && InRange(a.EndTime.Value, from, to))
            {
                events.Add(new BoxFarmingEventDto(
                    "allocation_end", a.EndTime.Value,
                    $"Crab {a.CrabId} left box", a.CrabId, a.Id));
            }
        }

        var molts = await _uow.MoltingRecords.FindAsync(
            m => m.BoxId == boxId || relatedCrabIds.Contains(m.CrabId), ct);
        foreach (var m in FilterByRange(molts, x => x.MoltTime, from, to))
        {
            events.Add(new BoxFarmingEventDto(
                "molting", m.MoltTime,
                $"Molting {m.Result} (source={m.Source})", m.CrabId, m.Id));
        }

        var statuses = await _uow.BoxStatusHistories.FindAsync(h => h.BoxId == boxId, ct);
        foreach (var h in FilterByRange(statuses, x => x.ChangedAt, from, to))
        {
            events.Add(new BoxFarmingEventDto(
                "status", h.ChangedAt,
                $"Status {h.OldStatus ?? "(none)"} → {h.NewStatus}" +
                (string.IsNullOrWhiteSpace(h.Reason) ? "" : $" ({h.Reason})"),
                null, h.Id));
        }

        //Thêm các lần đổi trạng thái cua vào timeline
        var crabStatuses = await _uow.CrabStatusHistories.FindAsync(h => relatedCrabIds.Contains(h.CrabId), ct);

        foreach (var h in FilterByRange(crabStatuses, x => x.ChangedAt, from, to))
        {
            var oldStatus = h.OldStatus?.ToString() ?? "(none)";

            events.Add(new BoxFarmingEventDto(
                "crab_status",
                h.ChangedAt,
                $"Crab status {oldStatus} → {h.NewStatus}" +
                (string.IsNullOrWhiteSpace(h.Reason) ? "" : $" ({h.Reason})"),
                h.CrabId,
                h.Id));
        }

        return ApiResponse<IEnumerable<BoxFarmingEventDto>>.Ok(
            events.OrderByDescending(e => e.At));
    }

    /// <summary>Shared helper — validate + set box status + write history (caller SaveChanges).</summary>
    public async Task ApplyBoxStatusAsync(
        Box box, string newStatus, bool isOccupied, string? reason, CancellationToken ct)
    {
        if (!BoxStatuses.IsValid(newStatus))
            throw AppException.BadRequest(
                $"Invalid box status '{newStatus}'. Allowed: {string.Join(", ", BoxStatuses.All)}");

        var normalized = BoxStatuses.Normalize(newStatus);
        var oldStatus = box.Status;
        var oldOcc = box.IsOccupied;

        if (string.Equals(oldStatus, normalized, StringComparison.OrdinalIgnoreCase)
            && oldOcc == isOccupied)
            return;

        box.Status = normalized;
        box.IsOccupied = isOccupied;
        _uow.Boxes.Update(box);

        await _uow.BoxStatusHistories.AddAsync(new BoxStatusHistory
        {
            BoxId = box.Id,
            OldStatus = oldStatus,
            NewStatus = normalized,
            OldIsOccupied = oldOcc,
            NewIsOccupied = isOccupied,
            ChangedAt = DateTime.UtcNow,
            Reason = reason
        }, ct);
    }

    private async Task<BoxFarmingStatusDto> BuildFarmingStatusAsync(Box box, CancellationToken ct)
    {
        var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct);
        FarmingArea? area = null;
        if (row is not null)
            area = await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, ct);

        var allocs = await _uow.CrabBoxAllocations.FindAsync(a => a.BoxId == box.Id && a.EndTime == null, ct);
        var liveCrabIds = allocs.Select(a => a.CrabId).ToList();
        var allCrabs = await _uow.Crabs.FindAsync(c => liveCrabIds.Contains(c.Id), ct);
        var liveCrab = allCrabs.Where(IsCrabAlive)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefault();

        var openAlloc = (await _uow.CrabBoxAllocations.FindAsync(
                a => a.BoxId == box.Id && a.EndTime == null, ct))
            .OrderByDescending(a => a.StartTime)
            .FirstOrDefault();

        var allAlloc = await _uow.CrabBoxAllocations.FindAsync(a => a.BoxId == box.Id, ct);
        var allMolt = await _uow.MoltingRecords.FindAsync(m => m.BoxId == box.Id, ct);
        var lastMolt = allMolt.OrderByDescending(m => m.MoltTime).FirstOrDefault();

        return new BoxFarmingStatusDto(
            box.Id,
            box.Code,
            box.Status,
            box.IsOccupied,
            box.FarmingRowId,
            row?.FarmingAreaId ?? Guid.Empty,
            row?.Name,
            area?.Name,
            liveCrab?.Id,
            liveCrab?.Tag,
            liveCrab?.MoltingStage,
            liveCrab?.WeightGram,
            IsCrabAlive(liveCrab),
            openAlloc?.Id,
            openAlloc?.StartTime,
            allAlloc.Count(),
            allMolt.Count(),
            lastMolt?.MoltTime,
            lastMolt?.Result);
    }

    private static void ValidateMoltMeasurements(DateTime moltTime, DateTime? started, DateTime? completed, params decimal?[] measurements)
    {
        var limit = DateTime.UtcNow.AddMinutes(5);
        if (moltTime.ToUniversalTime() > limit || started?.ToUniversalTime() > limit || completed?.ToUniversalTime() > limit)
            throw AppException.BadRequest("Thời điểm lột không được ở tương lai.");
        if (started.HasValue && completed.HasValue && completed < started)
            throw AppException.BadRequest("CompletedAt must be greater than or equal to StartedAt.");
        if (measurements.Any(x => x is <= 0))
            throw AppException.BadRequest("Số đo lột xác phải lớn hơn 0.");
    }

    private Guid CurrentUserId() =>
        _currentUser is { IsAuthenticated: true } ? _currentUser.UserId : Guid.Empty;

    private async Task EnsureCrabAreaAsync(Crab crab, CancellationToken ct)
    {
        if (_currentUser is null) return;
        _ = await _areas.CurrentUserAsync(ct);
        if (crab.BoxId is Guid boxId)
        {
            await _areas.EnsureBoxAsync(boxId, manage: false, ct);
            return;
        }
        var latest = (await _uow.CrabBoxAllocations.FindAsync(
                allocation => allocation.CrabId == crab.Id, ct))
            .OrderByDescending(allocation => allocation.StartTime)
            .FirstOrDefault();
        if (latest is null)
            throw AppException.Forbidden("Không xác định được khu của cua.");
        await _areas.EnsureBoxAsync(latest.BoxId, manage: false, ct);
    }

    private async Task EnsureMoltingAreaAsync(MoltingRecord record, CancellationToken ct)
    {
        if (record.BoxId is Guid boxId)
        {
            await _areas.EnsureBoxAsync(boxId, manage: false, ct);
            return;
        }
        var crab = await _uow.Crabs.GetByIdAsync(record.CrabId, ct)
            ?? throw AppException.NotFound("Crab");
        await EnsureCrabAreaAsync(crab, ct);
    }

    private async Task AddCorrectionAsync(
        Guid crabId,
        string eventType,
        Guid eventId,
        string action,
        string previousJson,
        string nextJson,
        string reason,
        CancellationToken ct)
    {
        if (_uow.CrabEventCorrections is null) return;
        await _uow.CrabEventCorrections.AddAsync(new CrabEventCorrection
        {
            CrabId = crabId,
            EventType = eventType,
            EventId = eventId,
            Action = action,
            PreviousDataJson = previousJson,
            NewDataJson = nextJson,
            Reason = reason,
            CorrectedByUserId = CurrentUserId(),
            CorrectedAt = DateTime.UtcNow
        }, ct);
    }

    private async Task<HashSet<Guid>?> ScopedBoxIdsAsync(CancellationToken ct)
    {
        var allowedAreas = await _areas.AreaIdsAsync(ct);
        if (allowedAreas is null) return null;
        var rowIds = (await _uow.FarmingRows.FindAsync(row => allowedAreas.Contains(row.FarmingAreaId), ct))
            .Select(row => row.Id).ToArray();
        return (await _uow.Boxes.FindAsync(box => rowIds.Contains(box.FarmingRowId), ct))
            .Select(box => box.Id).ToHashSet();
    }

    private static bool IsBoxUnusable(string? status)
    {
        var s = (status ?? "").Trim().ToLowerInvariant();
        return s is "maintenance" or "quarantine" or "harvested" or "suspended" or "closed";
    }

    private static string? ComposeTransferNotes(MobileTransferCrabRequest req)
    {
        var reason = ResolveTransferReason(req.ReasonCode, req.ReasonText);
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        if (!string.IsNullOrWhiteSpace(reason))
            return string.IsNullOrWhiteSpace(note) ? reason : $"{reason} — {note}";
        return FirstNonEmpty(req.Note, req.Notes);
    }

    private static string? ResolveTransferReason(string? code, string? text)
    {
        var key = (code ?? "").Trim().ToUpperInvariant();
        return key switch
        {
            "RELOCATION" => "Điều chỉnh vị trí nuôi",
            "BOX_FAULT" => "Hộp gặp sự cố",
            "MONITORING" => "Cua cần theo dõi",
            "PRE_MOLT" => "Chuẩn bị lột xác",
            "POST_MOLT" => "Sau lột xác",
            "AREA_ADJUST" => "Điều chỉnh khu vực nuôi",
            "OPS_REQUEST" => "Theo yêu cầu vận hành",
            "OTHER" => string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
            _ => string.IsNullOrWhiteSpace(text) ? null : text.Trim()
        };
    }

    private static string? FirstNonEmpty(string? a, string? b)
    {
        if (!string.IsNullOrWhiteSpace(a)) return a.Trim();
        if (!string.IsNullOrWhiteSpace(b)) return b.Trim();
        return null;
    }

    private static bool IsCrabAlive(Crab? c) =>
        c is not null && (c.Status == CrabStatus.Alive || c.Status == CrabStatus.Molting || c.Status == CrabStatus.Quarantined);

    private static Guid GetCrabBoxId(Crab c) =>
        GetCrabBoxIdOrNull(c) ?? Guid.Empty;

    /// <summary>Box hiện tại: cột Crab.BoxId trước, rồi allocation đang mở (nếu đã load).</summary>
    private static Guid? GetCrabBoxIdOrNull(Crab c)
    {
        if (c.BoxId is Guid snap && snap != Guid.Empty)
            return snap;
        var fromAlloc = c.BoxAllocations
            .Where(a => a.EndTime is null)
            .OrderByDescending(a => a.StartTime)
            .FirstOrDefault()?.BoxId;
        return fromAlloc is Guid id && id != Guid.Empty ? id : null;
    }

    /// <summary>
    /// Desktop gửi normal / weak / needs_watch; API chuẩn là success | failed | incomplete.
    /// </summary>
    internal static string NormalizeMoltResult(string? raw)
    {
        var key = (raw ?? string.Empty)
            .Trim()
            .ToLowerInvariant()
            .Replace("-", "_", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal);
        return key switch
        {
            "" or "success" or "normal" or "good" or "ok" or "passed"
                or "binhthuong" => "success",
            "monitoring" or "monitor" or "theodoi" or "incomplete" or "weak"
                or "needs_watch" or "needswatch" or "watch" or "poor" or "yeu" => "monitoring",
            "abnormal" or "batthuong" or "anomaly" => "abnormal",
            "failed" or "fail" or "dead" or "died" or "death" or "thatbai" => "failed",
            _ => throw AppException.BadRequest("Result must be success | monitoring | abnormal | failed.")
        };
    }

    private static IOrderedEnumerable<T> FilterByRange<T>(
        IEnumerable<T> source, Func<T, DateTime> at, DateTime? from, DateTime? to)
    {
        var q = source.AsEnumerable();
        if (from.HasValue) q = q.Where(x => at(x) >= from.Value);
        if (to.HasValue) q = q.Where(x => at(x) <= to.Value);
        return q.OrderByDescending(at);
    }

    private static bool InRange(DateTime at, DateTime? from, DateTime? to)
    {
        if (from.HasValue && at < from.Value) return false;
        if (to.HasValue && at > to.Value) return false;
        return true;
    }

    private static CrabBoxAllocationDto MapAlloc(CrabBoxAllocation a) =>
        new(a.Id, a.CrabId, a.BoxId, a.StartTime, a.EndTime, a.Notes);

    public async Task<ApiResponse<IReadOnlyList<CrabImageDto>>> UploadMoltingImagesAsync(
        Guid moltingId,
        IReadOnlyList<CrabImageFile> files,
        Guid? uploadedBy,
        CancellationToken ct = default)
    {
        ImageUploadRules.ValidateBatch(files);
        var record = await _uow.MoltingRecords.GetByIdAsync(moltingId, ct)
            ?? throw AppException.NotFound("MoltingRecord");
        await EnsureMoltingAreaAsync(record, ct);
        if (record.IsVoided)
            throw AppException.Conflict("Không thể thêm ảnh vào bản ghi đã vô hiệu hóa.");

        var existing = JsonStringList.Parse(record.PhotoUrlsJson);
        if (existing.Count + files.Count > ImageUploadRules.MaxUrls)
            throw AppException.BadRequest($"A molting record can have at most {ImageUploadRules.MaxUrls} images.");

        var crabPath = await MediaFolderCodeResolver.ResolvePathAsync(_uow, "crab", record.CrabId, ct);
        var folder = MediaFolderPath.Join(
            crabPath, MediaFolderPath.MoltFolder, record.MoltTime.ToString("yyyyMMdd"));

        var results = new List<CrabImageDto>(files.Count);
        var urls = new List<string>(files.Count);

        foreach (var file in files)
        {
            var uploaded = await _images.UploadAsync(
                file.Data, file.FileName, file.ContentType, folder, ct);
            var url = MediaPhotoResolver.PublicUrl(uploaded);

            await _uow.MediaAssets.AddAsync(new MediaAsset
            {
                Category = "image",
                FileName = file.FileName,
                ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "image/jpeg" : file.ContentType,
                SizeBytes = uploaded.SizeBytes,
                Provider = _images.ProviderName,
                StorageKey = uploaded.StorageKey,
                WebViewLink = uploaded.WebViewLink,
                WebContentLink = uploaded.WebContentLink,
                ShareLink = url,
                IsShared = true,
                CrabId = record.CrabId,
                RelatedEntityType = "MoltingRecord",
                RelatedEntityId = record.Id,
                Notes = "molting-image",
                UploadedBy = uploadedBy
            }, ct);

            results.Add(new CrabImageDto(url, uploaded.StorageKey, file.FileName, _images.ProviderName, uploaded.SizeBytes));
            urls.Add(url);
        }

        record.PhotoUrlsJson = JsonStringList.Serialize(
            JsonStringList.Merge(record.PhotoUrlsJson, urls, ImageUploadRules.MaxUrls), ImageUploadRules.MaxUrls);
        _uow.MoltingRecords.Update(record);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<IReadOnlyList<CrabImageDto>>.Ok(results, "Uploaded.");
    }

    public async Task<CrabImageContent?> GetMoltingPhotoAsync(Guid moltingId, int index, CancellationToken ct = default)
    {
        if (index < 0) return null;
        var record = await _uow.MoltingRecords.GetByIdAsync(moltingId, ct);
        if (record is null) return null;
        await EnsureMoltingAreaAsync(record, ct);

        var urls = JsonStringList.Parse(record.PhotoUrlsJson).ToList();
        var assets = (await _uow.MediaAssets.FindAsync(
                m => m.RelatedEntityId == moltingId && m.RelatedEntityType == "MoltingRecord",
                ct))
            .OrderBy(m => m.CreatedAt)
            .ToList();

        foreach (var asset in assets)
        {
            var link = asset.ShareLink ?? asset.WebContentLink ?? asset.WebViewLink;
            if (!string.IsNullOrWhiteSpace(link) && !urls.Contains(link, StringComparer.OrdinalIgnoreCase))
                urls.Add(link);
        }

        if (index >= urls.Count) return null;
        var url = urls[index];
        var assetMatch = assets.FirstOrDefault(a =>
            string.Equals(a.ShareLink, url, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.WebContentLink, url, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.WebViewLink, url, StringComparison.OrdinalIgnoreCase));

        return await MediaPhotoResolver.OpenAsync(_images, url, assetMatch, ct);
    }

    internal static MoltingRecordDto MapMolt(MoltingRecord m) =>
        new(m.Id, m.CrabId, m.BoxId, m.MoltTime, m.WeightAfterGram, m.Result, m.Source, m.Notes,
            JsonStringList.Parse(m.PhotoUrlsJson),
            m.StartedAt, m.CompletedAt, m.WeightBeforeGram,
            m.ShellWidthBeforeMm, m.ShellLengthBeforeMm,
            m.ShellWidthAfterMm, m.ShellLengthAfterMm, m.CameraId,
            m.IsVoided, m.VoidedAt, m.VoidedByUserId, m.VoidReason);

    private static BoxStatusHistoryDto MapStatusHist(BoxStatusHistory h) =>
        new(h.Id, h.BoxId, h.OldStatus, h.NewStatus,
            h.OldIsOccupied, h.NewIsOccupied, h.ChangedAt, h.Reason);
}
