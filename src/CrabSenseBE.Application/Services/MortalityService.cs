using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Mortality;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using System.Text.Json;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Service xử lý việc ghi nhận cua chết.
/// Mỗi bản ghi lưu kèm snapshot lúc chết (cân, kích thước mai, hộp)
/// vì cua bị gỡ khỏi hộp và có thể bị sửa dữ liệu sau đó.
/// </summary>
public class MortalityService : IMortalityService
{
    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService? _currentUser;
    private readonly INotificationService? _notifications;
    private readonly FarmAreaScope _areas;

    public MortalityService(
        IUnitOfWork uow,
        ICurrentUserService? currentUser,
        INotificationService? notifications = null)
    {
        _uow = uow;
        _currentUser = currentUser;
        _notifications = notifications;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    /// <summary>
    /// Ghi nhận một cá thể cua chết.
    /// </summary>
    public async Task<MortalityRecordDto> RecordMortalityAsync(
        Guid recordedBy,
        RecordMortalityRequest request,
        CancellationToken cancellationToken = default)
    {
        // 1. Tìm cá thể cua
        var crab = await _uow.GetCrabWithDetailsAsync(request.CrabId, cancellationToken);

        if (crab is null)
            throw AppException.NotFoundMessage("Không tìm thấy cá thể cua.");

        if (crab.Status == CrabStatus.PendingDeath)
            throw AppException.Conflict("Cua đang chờ quản lý xác nhận chết.");
        if (crab.Status is not (CrabStatus.Alive or CrabStatus.Molting or CrabStatus.Quarantined))
            throw AppException.Conflict("Không ghi tử vong cho cua đã kết thúc vòng đời hoặc mất dấu.");

        var boxId = ResolveBoxId(crab);
        if (boxId == Guid.Empty)
        {
            if (await _areas.CurrentUserAsync(cancellationToken) is not null)
                throw AppException.Forbidden("Không xác định được khu của cua.");
        }
        if (boxId != Guid.Empty)
            await _areas.EnsureBoxAsync(boxId, manage: false, cancellationToken);

        ValidateMortality(request.MortalityDate, request.Cause, request.WeightGram, request.CarapaceWidthMm, request.CarapaceLengthMm);
        if (request.MortalityDate is DateTime at && at < crab.StockedAt)
            throw AppException.BadRequest("Thời điểm tử vong không được trước khi thả cua.");

        if (await HarvestLifecycleGuard.HasPendingAssignmentEvidenceAsync(
                _uow,
                crab.Id,
                cancellationToken,
                allowConfirmedMoltForContinueRaising: true))
            throw AppException.Conflict("Cua có bằng chứng thu hoạch/lột đang chờ xác nhận. Cần đối soát trước khi ghi nhận tử vong.");

        // 2. Tạo bản ghi mortality kèm snapshot lúc chết.
        //    Client không gửi thì lấy số đo hiện tại của cua.
        var mortalityRecord = new CrabMortalityRecord
        {
            CrabId = crab.Id,
            MortalityDate = request.MortalityDate ?? DateTime.UtcNow,
            Cause = request.Cause,
            Notes = request.Notes,
            RecordedBy = recordedBy,
            WeightGram = request.WeightGram ?? crab.WeightGram,
            CarapaceWidthMm = request.CarapaceWidthMm ?? crab.CarapaceWidthMm,
            CarapaceLengthMm = request.CarapaceLengthMm ?? crab.CarapaceLengthMm,
            BoxId = boxId == Guid.Empty ? null : boxId,
            ConfirmationStatus = "Pending"
        };

        var harvestOpen = await _uow.HarvestAssignmentLines.AnyAsync(
            line => line.CrabId == crab.Id
                && line.Status == HarvestAssignmentLineStatus.InProgress,
            cancellationToken);
        if (harvestOpen)
            await MarkDeadAsync(crab, mortalityRecord, recordedBy, request.Notes, recordedBy, cancellationToken);
        else
            await MarkPendingAsync(crab, recordedBy, request.Notes, cancellationToken);

        await _uow.CrabMortalityRecords.AddAsync(mortalityRecord, cancellationToken);
        await _uow.SaveChangesAsync(cancellationToken);
        var dto = await ToDtoAsync(mortalityRecord, crab, boxId, cancellationToken);
        await NotifyPendingAsync(mortalityRecord, crab, dto, cancellationToken);
        return dto;
    }

    public async Task<MortalityRecordDto> ConfirmMortalityAsync(
        Guid id,
        Guid confirmedBy,
        ConfirmMortalityRequest request,
        CancellationToken cancellationToken = default)
    {
        var record = await _uow.CrabMortalityRecords.GetByIdAsync(id, cancellationToken)
            ?? throw AppException.NotFound("Mortality record");
        var crab = await _uow.GetCrabWithDetailsAsync(record.CrabId, cancellationToken)
            ?? throw AppException.NotFoundMessage("Không tìm thấy cá thể cua.");
        if (crab.Status != CrabStatus.PendingDeath)
            throw AppException.Conflict("Cua không còn trạng thái chờ xác nhận chết.");
        // Cột DB default Confirmed; cua PendingDeath mới là nguồn chờ xác nhận.
        var boxId = record.BoxId ?? ResolveBoxId(crab);
        if (boxId != Guid.Empty)
            await _areas.EnsureBoxAsync(boxId, manage: false, cancellationToken);

        if (request.Confirmed)
            await MarkDeadAsync(crab, record, record.RecordedBy, record.Notes, confirmedBy, cancellationToken);
        else
            await RejectPendingAsync(crab, record, confirmedBy, cancellationToken);

        _uow.CrabMortalityRecords.Update(record);
        await _uow.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(record, crab, boxId, cancellationToken);
    }

    public async Task<MortalityRecordDto> ConfirmPendingByCrabAsync(
        Guid crabId,
        Guid confirmedBy,
        ConfirmMortalityRequest request,
        CancellationToken cancellationToken = default)
    {
        var crab = await _uow.GetCrabWithDetailsAsync(crabId, cancellationToken)
            ?? throw AppException.NotFoundMessage("Không tìm thấy cá thể cua.");
        if (crab.Status != CrabStatus.PendingDeath)
            throw AppException.Conflict("Cua không còn trạng thái chờ xác nhận chết.");
        var rows = (await _uow.CrabMortalityRecords.FindAsync(
            r => r.CrabId == crabId, cancellationToken)).ToList();
        var pending = rows
            .Where(r => string.Equals(r.ConfirmationStatus, "Pending", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.MortalityDate)
            .FirstOrDefault()
            ?? rows.OrderByDescending(r => r.MortalityDate).FirstOrDefault()
            ?? throw AppException.NotFoundMessage("Không có báo cáo chết đang chờ.");
        return await ConfirmMortalityAsync(pending.Id, confirmedBy, request, cancellationToken);
    }

    /// <summary>
    /// Lấy toàn bộ lịch sử cua chết, mới nhất trước.
    /// </summary>
    public async Task<IReadOnlyList<MortalityRecordDto>> GetMortalityRecordsAsync(
        CancellationToken cancellationToken = default)
    {
        var records = await _uow.GetMortalityRecordsWithDetailsAsync(cancellationToken);
        var allowedAreas = await _areas.AreaIdsAsync(cancellationToken);

        return records
        .Where(record => allowedAreas is null
            || (record.Box?.FarmingRow is { } row
                && allowedAreas.Contains(row.FarmingAreaId)))
        .Select(x =>
        {
            var box = x.Box;
            var row = box?.FarmingRow;
            return MapDto(x, x.Crab?.Tag, box, row, row?.FarmingArea);
        }).ToList();
    }

    public async Task<MortalityRecordDto> CorrectMortalityAsync(
        Guid id,
        Guid correctedBy,
        CorrectMortalityRequest request,
        CancellationToken cancellationToken = default)
    {
        var record = await _uow.CrabMortalityRecords.GetByIdAsync(id, cancellationToken)
            ?? throw AppException.NotFound("Mortality record");
        if (record.BoxId is not Guid boxId)
            throw AppException.Forbidden("Bản ghi tử vong chưa xác định khu.");
        await _areas.EnsureBoxAsync(boxId, manage: false, cancellationToken);
        var reason = string.IsNullOrWhiteSpace(request.Reason)
            ? null
            : request.Reason.Trim();
        if (reason is null)
            throw AppException.BadRequest("Cần ghi lý do chỉnh sửa sự kiện tử vong.");
        ValidateMortality(request.MortalityDate, request.Cause, request.WeightGram, request.CarapaceWidthMm, request.CarapaceLengthMm);
        var previous = JsonSerializer.Serialize(record);

        if (request.MortalityDate.HasValue) record.MortalityDate = request.MortalityDate.Value;
        if (request.Cause.HasValue) record.Cause = request.Cause.Value;
        if (request.Notes is not null) record.Notes = request.Notes;
        if (request.WeightGram.HasValue) record.WeightGram = request.WeightGram;
        if (request.CarapaceWidthMm.HasValue) record.CarapaceWidthMm = request.CarapaceWidthMm;
        if (request.CarapaceLengthMm.HasValue) record.CarapaceLengthMm = request.CarapaceLengthMm;

        _uow.CrabMortalityRecords.Update(record);
        if (_uow.CrabEventCorrections is not null)
        {
            await _uow.CrabEventCorrections.AddAsync(new CrabEventCorrection
            {
                CrabId = record.CrabId,
                EventType = "mortality",
                EventId = record.Id,
                Action = "update",
                PreviousDataJson = previous,
                NewDataJson = JsonSerializer.Serialize(record),
                Reason = reason,
                CorrectedByUserId = correctedBy,
                CorrectedAt = DateTime.UtcNow
            }, cancellationToken);
        }
        await _uow.SaveChangesAsync(cancellationToken);

        var box = await _uow.Boxes.GetByIdAsync(boxId, cancellationToken);
        var row = box is null
            ? null
            : await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, cancellationToken);
        var area = row is null
            ? null
            : await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, cancellationToken);
        return MapDto(record, null, box, row, area);
    }

    private async Task MarkPendingAsync(Crab crab, Guid recordedBy, string? notes, CancellationToken cancellationToken)
    {
        var oldStatus = crab.Status;
        var oldCondition = crab.Condition;
        crab.Status = CrabStatus.PendingDeath;
        crab.Condition = CrabCondition.Problem;
        _uow.Crabs.Update(crab);
        await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
        {
            CrabId = crab.Id,
            OldCondition = oldCondition,
            NewCondition = CrabCondition.Problem,
            OldStatus = oldStatus,
            NewStatus = CrabStatus.PendingDeath,
            ChangedAt = DateTime.UtcNow,
            Source = "mortality",
            Reason = notes,
            ChangedByUserId = recordedBy
        }, cancellationToken);
    }

    private async Task MarkDeadAsync(
        Crab crab,
        CrabMortalityRecord record,
        Guid recordedBy,
        string? notes,
        Guid confirmedBy,
        CancellationToken cancellationToken)
    {
        var boxId = record.BoxId ?? ResolveBoxId(crab);
        var oldStatus = crab.Status;
        var oldCondition = crab.Condition;
        crab.Status = CrabStatus.Dead;
        crab.Condition = CrabCondition.Dead;
        crab.BoxId = null;
        if (record.WeightGram is decimal measuredWeight)
            crab.WeightGram = measuredWeight;
        _uow.Crabs.Update(crab);
        await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
        {
            CrabId = crab.Id,
            OldCondition = oldCondition,
            NewCondition = CrabCondition.Dead,
            OldStatus = oldStatus,
            NewStatus = CrabStatus.Dead,
            ChangedAt = DateTime.UtcNow,
            Source = "mortality",
            Reason = notes,
            ChangedByUserId = confirmedBy
        }, cancellationToken);
        await ReleaseBoxAsync(crab.Id, boxId, cancellationToken);
        record.ConfirmationStatus = "Confirmed";
        record.ConfirmedBy = confirmedBy;
        record.ConfirmedAt = DateTime.UtcNow;
    }

    private async Task RejectPendingAsync(
        Crab crab, CrabMortalityRecord record, Guid confirmedBy, CancellationToken cancellationToken)
    {
        var history = (await _uow.CrabStatusHistories.FindAsync(
            h => h.CrabId == crab.Id && h.Source == "mortality" && h.NewStatus == CrabStatus.PendingDeath,
            cancellationToken)).OrderByDescending(h => h.ChangedAt).FirstOrDefault();
        var oldStatus = crab.Status;
        var oldCondition = crab.Condition;
        crab.Status = history?.OldStatus ?? CrabStatus.Alive;
        crab.Condition = history?.OldCondition ?? CrabCondition.Normal;
        _uow.Crabs.Update(crab);
        await _uow.CrabStatusHistories.AddAsync(new CrabStatusHistory
        {
            CrabId = crab.Id,
            OldCondition = oldCondition,
            NewCondition = crab.Condition,
            OldStatus = oldStatus,
            NewStatus = crab.Status,
            ChangedAt = DateTime.UtcNow,
            Source = "mortality",
            Reason = "Manager rejected death report",
            ChangedByUserId = confirmedBy
        }, cancellationToken);
        record.ConfirmationStatus = "Rejected";
        record.ConfirmedBy = confirmedBy;
        record.ConfirmedAt = DateTime.UtcNow;
    }

    private async Task<MortalityRecordDto> ToDtoAsync(
        CrabMortalityRecord record, Crab crab, Guid boxId, CancellationToken cancellationToken)
    {
        var box = boxId != Guid.Empty
            ? await _uow.Boxes.GetByIdAsync(boxId, cancellationToken)
            : record.BoxId is Guid snap
                ? await _uow.Boxes.GetByIdAsync(snap, cancellationToken)
                : null;
        var row = box is not null
            ? await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, cancellationToken)
            : null;
        var area = row is not null
            ? await _uow.FarmingAreas.GetByIdAsync(row.FarmingAreaId, cancellationToken)
            : null;
        return MapDto(record, crab.Tag, box, row, area);
    }

    private async Task NotifyPendingAsync(
        CrabMortalityRecord record,
        Crab crab,
        MortalityRecordDto dto,
        CancellationToken cancellationToken)
    {
        if (_notifications is null)
            return;
        if (!string.Equals(record.ConfirmationStatus, "Pending", StringComparison.OrdinalIgnoreCase))
            return;
        Guid? areaId = dto.FarmingAreaId == Guid.Empty ? null : dto.FarmingAreaId;
        IReadOnlyCollection<Guid>? recipientIds = null;
        if (areaId is Guid aid && _uow.FarmManagerAssignments is not null)
        {
            var managers = await _uow.FarmManagerAssignments.FindAsync(
                a => a.FarmingAreaId == aid, cancellationToken);
            var ids = managers.Select(a => a.ManagerUserId).Distinct().ToList();
            if (ids.Count > 0)
                recipientIds = ids;
        }
        var boxCode = string.IsNullOrWhiteSpace(dto.BoxCode) ? "—" : dto.BoxCode;
        var crabLabel = string.IsNullOrWhiteSpace(crab.Tag) ? crab.Code : crab.Tag;
        await _notifications.NotifyAsync(
            NotificationTypeCodes.MortalityPending,
            $"Nhân viên báo cua chết tại hộp {boxCode}. Cần xác nhận.",
            areaId: areaId,
            tokens: new Dictionary<string, string?>
            {
                ["boxCode"] = boxCode,
                ["crabTag"] = crabLabel
            },
            ct: cancellationToken,
            recipientUserIds: recipientIds);
    }

    private static MortalityRecordDto MapDto(
        CrabMortalityRecord x, string? tag, Box? box, FarmingRow? row, FarmingArea? area)
        => new(
            Id: x.Id,
            CrabId: x.CrabId,
            CrabTag: tag,
            BoxId: x.BoxId ?? Guid.Empty,
            BoxCode: box?.Code ?? string.Empty,
            FarmingRowId: box?.FarmingRowId ?? Guid.Empty,
            RowName: row?.Name ?? string.Empty,
            FarmingAreaId: row?.FarmingAreaId ?? Guid.Empty,
            AreaName: area?.Name ?? string.Empty,
            MortalityDate: x.MortalityDate,
            Cause: x.Cause,
            Notes: x.Notes,
            RecordedBy: x.RecordedBy,
            WeightGram: x.WeightGram,
            CarapaceWidthMm: x.CarapaceWidthMm,
            CarapaceLengthMm: x.CarapaceLengthMm,
            ConfirmationStatus: string.IsNullOrWhiteSpace(x.ConfirmationStatus) ? "Confirmed" : x.ConfirmationStatus);

    private static void ValidateMortality(DateTime? at, MortalityCause? cause, params decimal?[] measurements)
    {
        if (at?.ToUniversalTime() > DateTime.UtcNow.AddMinutes(5))
            throw AppException.BadRequest("Thời điểm tử vong không được ở tương lai.");
        if (cause.HasValue && !Enum.IsDefined(cause.Value))
            throw AppException.BadRequest("Nguyên nhân tử vong không hợp lệ.");
        if (measurements.Any(x => x is <= 0))
            throw AppException.BadRequest("Số đo tử vong phải lớn hơn 0.");
    }

    private static Guid ResolveBoxId(Crab crab)
    {
        if (crab.BoxId is Guid boxId && boxId != Guid.Empty)
            return boxId;
        return crab.BoxAllocations
            .OrderByDescending(a => a.StartTime)
            .FirstOrDefault()?.BoxId ?? Guid.Empty;
    }

    private async Task ReleaseBoxAsync(Guid crabId, Guid boxId, CancellationToken cancellationToken)
    {
        var open = await _uow.CrabBoxAllocations.FindAsync(
            a => a.CrabId == crabId && a.EndTime == null,
            cancellationToken);
        foreach (var alloc in open)
        {
            alloc.EndTime = DateTime.UtcNow;
            _uow.CrabBoxAllocations.Update(alloc);
        }

        if (boxId == Guid.Empty)
            return;

        var box = await _uow.Boxes.GetByIdAsync(boxId, cancellationToken);
        if (box is null)
            return;

        var stillLive = (await _uow.Crabs.FindAsync(
                c => c.BoxId == boxId
                     && c.Id != crabId
                     && (c.Status == CrabStatus.Alive
                         || c.Status == CrabStatus.Molting
                         || c.Status == CrabStatus.Quarantined
                         || c.Status == CrabStatus.PendingDeath),
                cancellationToken))
            .Any();
        if (stillLive)
            return;

        var oldBoxStatus = box.Status;
        var oldOccupied = box.IsOccupied;
        box.IsOccupied = false;
        box.Status = BoxStatuses.Empty;
        _uow.Boxes.Update(box);

        if (!string.Equals(oldBoxStatus, BoxStatuses.Empty, StringComparison.OrdinalIgnoreCase)
            || oldOccupied)
        {
            await _uow.BoxStatusHistories.AddAsync(new BoxStatusHistory
            {
                BoxId = box.Id,
                OldStatus = oldBoxStatus,
                NewStatus = BoxStatuses.Empty,
                OldIsOccupied = oldOccupied,
                NewIsOccupied = false,
                ChangedAt = DateTime.UtcNow,
                Reason = "Crab mortality",
                ChangedByUserId = null
            }, cancellationToken);
        }
    }
}
