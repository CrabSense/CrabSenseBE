using Microsoft.Extensions.Logging;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;


public sealed partial class HarvestAssignmentService
{
    //--------------------------------
    // Staff nhận task được giao
    //--------------------------------
    public async Task<ApiResponse<HarvestAssignmentDto>> AcceptAssignmentAsync(
    Guid assignmentId,
    CancellationToken ct = default)
    {
        var assignment = await _uow.HarvestAssignments.GetByIdAsync(assignmentId, ct)
            ?? throw AppException.NotFound("HarvestAssignment");

        if (assignment.AssignedToUserId != _currentUser.UserId)
            throw AppException.Forbidden("Bạn không được giao nhiệm vụ này.");

        await _areas.EnsureAsync(assignment.FarmingAreaId, manage: false, ct);

        if (assignment.Status != HarvestAssignmentStatus.Assigned)
            throw AppException.Conflict("Assignment không ở trạng thái chờ nhận.");

        var now = DateTime.UtcNow;
        assignment.Status = HarvestAssignmentStatus.InProgress;
        assignment.StartedAt = now;

        var lines = (await _uow.HarvestAssignmentLines.FindAsync(
            x => x.HarvestAssignmentId == assignmentId,
            ct)).ToList();

        if (lines.Count == 0)
            throw AppException.Conflict("Assignment không có cua được giao.");

        foreach (var item in lines) HarvestSchedule.Expire(item, now);
        if (!lines.Any(IsActiveLine))
            throw AppException.Conflict("Nhiệm vụ đã hết hạn.");
        // Giữ tất cả cua trong task đang mở cho đến khi Staff nộp task.
        foreach (var line in lines.Where(IsActiveLine))
        {
            line.Status = HarvestAssignmentLineStatus.InProgress;
            _uow.HarvestAssignmentLines.Update(line);
        }

        _uow.HarvestAssignments.Update(assignment);
        await _uow.SaveChangesAsync(ct);

        return ApiResponse<HarvestAssignmentDto>.Ok(
            new HarvestAssignmentDto(
                assignment.Id,
                assignment.AssignmentCode,
                assignment.FarmingAreaId,
                assignment.AssignedToUserId,
                assignment.Status.ToString(),
                lines.Count),
            "Đã nhận nhiệm vụ thu hoạch.");
    }

    //--------------------------------
    // Staff hoàn tất task được giao
    //--------------------------------
    public async Task<ApiResponse<HarvestAssignmentResultDto>> CompleteAssignmentAsync(
        Guid assignmentId,
        CompleteHarvestAssignmentRequest request,
        CancellationToken ct = default)
    {
        var assignment = await _uow.HarvestAssignments.GetByIdAsync(assignmentId, ct)
            ?? throw AppException.NotFound("HarvestAssignment");
        var caller = await _areas.CurrentUserAsync(ct) ?? throw AppException.Unauthorized();
        if (caller.Role is not (UserRole.FarmStaff or UserRole.FarmManager)
            || assignment.AssignedToUserId != caller.Id)
            throw AppException.Forbidden("Bạn không được giao nhiệm vụ này.");
        await _areas.EnsureAsync(assignment.FarmingAreaId, manage: false, ct);

        if (assignment.Status is not (HarvestAssignmentStatus.InProgress or HarvestAssignmentStatus.PendingReview))
            throw AppException.Conflict("Chỉ có thể hoàn tất nhiệm vụ đang xử lý.");

        var now = DateTime.UtcNow;
        var (lines, harvestedLines, deferredLines, diedLines) =
            await ValidateCompletionAsync(assignment, now, ct);
        if (caller.Role == UserRole.FarmStaff)
            foreach (var line in harvestedLines)
            {
                var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
                    ?? throw AppException.NotFound("Crab");
                await _weightReviews.RequireApprovedAsync(assignment.FarmingAreaId, crab,
                    line.Id, caller.Id, line.HarvestWeightGram!.Value, ct);
                await ValidateStaffHarvestPhotosAsync(line, null, completing: true, ct);
            }
        //Gán cua vào lot cấp đông nếu có cua được thu hoạch
        FrozenLot? openLot = null;
        var createdCrabItems = new List<FrozenCrabItem>();

        if (harvestedLines.Count > 0)
        {
            // Lô quá hạn phải ngừng nhận cua ngay cả khi worker chưa đổi trạng thái.
            openLot = await HarvestPolicy.OpenLotAsync(_uow, assignment.FarmingAreaId, ct);
            await FrozenStorageService.EnsureCapacityForHarvestAsync(
                _uow, openLot, harvestedLines.Sum(line => line.HarvestWeightGram!.Value), ct);

            // Chỉ cho dùng các grade đã thống nhất với Harvest Line.
            var allowedCrabGrades = new HashSet<string>(
                ["XS", "S", "M", "L", "XL", "XXL", "A", "B", "C"],
                StringComparer.OrdinalIgnoreCase);

            if (harvestedLines.Any(line =>
                    string.IsNullOrWhiteSpace(line.HarvestGrade)
                    || !allowedCrabGrades.Contains(line.HarvestGrade.Trim())))
                throw AppException.BadRequest(
                    "Grade của cua thu hoạch không hợp lệ.");
        }
        assignment.SubmittedAt ??= now;
        assignment.SubmissionNotes = NormalizeNullable(request.VoucherNotes);
        AppendAudit(assignment, "completed", assignment.SubmissionNotes);

        HarvestVoucher? voucher = null;
        var createdHarvestLines = new List<HarvestLine>();
        if (harvestedLines.Count > 0)
        {
            var staff = await _uow.Users.GetByIdAsync(assignment.AssignedToUserId, ct);
            voucher = new HarvestVoucher
            {
                VoucherCode = await _harvestRecorder.GenerateVoucherCodeAsync(ct),
                HarvestAssignmentId = assignment.Id,
                HarvestDate = harvestedLines.Max(line => line.PendingHarvestedAt!.Value),
                Status = HarvestStatus.Completed,
                CreatedBy = assignment.AssignedToUserId,
                PerformedByUserId = assignment.AssignedToUserId,
                PerformedByName = staff?.FullName,
                FarmingAreaId = assignment.FarmingAreaId,
                ExecutionCompletedAt = now,
                Notes = assignment.SubmissionNotes
            };

            foreach (var line in harvestedLines)
            {
                var lineRequest = new HarvestLineRequest(
                    CrabId: line.CrabId,
                    WeightGram: line.HarvestWeightGram!.Value,
                    Grade: line.HarvestGrade,
                    IsSoftshell: line.HarvestIsSoftshell ?? true,
                    Notes: line.HarvestNotes,
                    ConditionLabel: line.HarvestConditionLabel,
                    PhotoUrls: JsonStringList.Parse(line.HarvestPhotoUrlsJson),
                    Result: "passed");

                var harvestLine = await _harvestRecorder.BuildLineAsync(
                    voucher.Id,
                    lineRequest,
                    ct);

                // Giữ mã từ kết quả đã nộp, kể cả phiếu cũ dùng A/B/C.
                harvestLine.Grade = line.HarvestGrade ?? harvestLine.Grade;
                harvestLine.SizeConfigVersionId = line.SizeConfigVersionId;
                harvestLine.HarvestAssignmentLineId = line.Id;
                harvestLine.AssignmentLine = line;
                line.HarvestLine = harvestLine;
                harvestLine.CarapaceLengthMm = line.HarvestCarapaceLengthMm;
                harvestLine.CarapaceWidthMm = line.HarvestCarapaceWidthMm;
                harvestLine.HarvestedAt = line.PendingHarvestedAt;

                line.Status = HarvestAssignmentLineStatus.Harvested;
                line.HarvestedAt = line.PendingHarvestedAt;
                line.EligibilityReason = null;
                voucher.Lines.Add(harvestLine);
                createdHarvestLines.Add(harvestLine);
            }

            voucher.TotalQuantity = createdHarvestLines.Count;
            voucher.TotalWeightKg = CalculateTotalWeightKg(createdHarvestLines);
            await _uow.HarvestVouchers.AddAsync(voucher, ct);

            foreach (var line in harvestedLines)
                await ApplyMoltConfirmationAsync(assignment, line, now, ct);

            await _harvestRecorder.ApplyHarvestAsync(
                voucher,
                createdHarvestLines,
                ct);
        }
        //Tạo barcode
        if (openLot is not null && voucher is not null)
        {
            foreach (var harvestLine in createdHarvestLines)
            {
                var assignmentLine = harvestedLines.Single(
                    line => line.Id == harvestLine.HarvestAssignmentLineId);

                var itemGrade = assignmentLine.HarvestGrade?.Trim();

                if (string.IsNullOrWhiteSpace(itemGrade))
                    throw AppException.BadRequest(
                        "Cua thu hoạch chưa có grade hợp lệ.");

                var crab = await _uow.Crabs.GetByIdAsync(
                    assignmentLine.CrabId, ct)
                    ?? throw AppException.Conflict(
                        "Không tìm thấy cua của Harvest Line.");

                var item = new FrozenCrabItem
                {
                    FrozenLotId = openLot.Id,
                    HarvestLineId = harvestLine.Id,
                    CrabId = crab.Id,
                    BarcodeValue = $"FC-{Guid.NewGuid():N}".ToUpperInvariant(),
                    LotCode = openLot.LotCode,
                    CrabCode = crab.Code,
                    HarvestVoucherCode = voucher.VoucherCode,
                    HarvestDate = harvestLine.HarvestedAt ?? voucher.HarvestDate,
                    FrozenDate = harvestLine.HarvestedAt is DateTime at && at > now ? at : now,
                    ExpiryDate = openLot.ExpiryDate,
                    WeightGram = harvestLine.WeightGram,
                    Grade = itemGrade.ToUpperInvariant(),
                    // Chưa tính vào tồn kho cho đến khi phiếu nhập được duyệt và thực thi.
                    StockState = "PendingInbound"
                };

                await _uow.FrozenCrabItems.AddAsync(item, ct);
                createdCrabItems.Add(item);
            }

            // Token giúp phát hiện hai Assignment cập nhật cùng lot đồng thời.
            openLot.ConcurrencyVersion++;
            _uow.FrozenLots.Update(openLot);
        }

        foreach (var line in deferredLines)
        {
            var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
                ?? throw AppException.Conflict($"Không tìm thấy cua {line.CrabCode}.");

            if (crab.Status is not (CrabStatus.Alive or CrabStatus.Molting))
                throw AppException.Conflict(
                    $"Cua {line.CrabCode} không còn sống để tiếp tục nuôi.");

            var oldStatus = crab.Status;
            var oldCondition = crab.Condition;
            var oldMoltingStage = crab.MoltingStage;

            crab.Status = CrabStatus.Alive;
            if (line.PendingMoltConfirmed)
            {
                crab.Condition = CrabCondition.Normal;
                crab.MoltingStage = "hard-shell";
            }
            if (line.PendingCondition.HasValue)
                crab.Condition = line.PendingCondition.Value;
            if (line.PendingMoltingStage is not null)
                crab.MoltingStage = line.PendingMoltingStage;

            var statusOrConditionChanged =
                oldStatus != crab.Status || oldCondition != crab.Condition;
            if (statusOrConditionChanged || oldMoltingStage != crab.MoltingStage)
            {
                _uow.Crabs.Update(crab);
            }

            if (statusOrConditionChanged)
            {
                await _uow.CrabStatusHistories.AddAsync(
                    new CrabStatusHistory
                    {
                        CrabId = crab.Id,
                        OldStatus = oldStatus,
                        NewStatus = crab.Status,
                        OldCondition = oldCondition,
                        NewCondition = crab.Condition,
                        ChangedAt = now,
                        Source = "harvest-assignment",
                        Reason = assignment.AssignmentCode,
                        ChangedByUserId = line.CheckedByUserId
                            ?? assignment.AssignedToUserId
                    },
                    ct);
            }

            await ApplyMoltConfirmationAsync(assignment, line, now, ct);
            line.Status = HarvestAssignmentLineStatus.Deferred;
        }

        foreach (var line in diedLines)
        {
            await ApplyMoltConfirmationAsync(assignment, line, now, ct);
            line.Status = HarvestAssignmentLineStatus.Died;
        }

        var hasExpired = (await _uow.HarvestAssignmentLines.FindAsync(x =>
            x.HarvestAssignmentId == assignment.Id, ct)).Any(x => x.Status == HarvestAssignmentLineStatus.Expired);
        assignment.Status = hasExpired ? HarvestAssignmentStatus.PartiallyCompleted : HarvestAssignmentStatus.Completed;
        assignment.CompletedAt = now;
        foreach (var line in lines)
            _uow.HarvestAssignmentLines.Update(line);

        _uow.HarvestAssignments.Update(assignment);
        await SaveCompletedAssignmentAsync(voucher, ct);
        // Gửi thông báo cho Manager nhiệm vụ đã hoàn tất.
        // Chỉ gửi thông báo hoàn tất cho Manager đã giao nhiệm vụ.
        await _notifications.NotifyAfterSaveAsync(
            NotificationTypeCodes.AssignmentCompleted,
            $"Nhân viên đã hoàn thành nhiệm vụ thu hoạch {assignment.AssignmentCode}: " +
            $"{harvestedLines.Count} cua thu hoạch, " +
            $"{deferredLines.Count} cua tiếp tục nuôi, " +
            $"{diedLines.Count} cua đã chết.",
            areaId: assignment.FarmingAreaId,
            tokens: new Dictionary<string, string?>
            {
                ["targetType"] = "harvest_assignment",
                ["targetId"] = assignment.Id.ToString()
            },
            ct: ct,
            recipientUserIds: [assignment.AssignedByUserId]);

        return ApiResponse<HarvestAssignmentResultDto>.Ok(
            new HarvestAssignmentResultDto(
                assignment.Id,
                assignment.AssignmentCode,
                assignment.Status.ToString(),
                voucher?.Id,
                voucher?.VoucherCode,
                harvestedLines.Count,
                deferredLines.Count,
                openLot?.Id,
createdCrabItems
    .Select(item => new HarvestCrabLabelDto(
        item.Id,
        item.CrabId,
        item.CrabCode,
        item.BarcodeValue))
    .ToList(),
                diedLines.Count),
            "Đã hoàn tất nhiệm vụ thu hoạch.");
    }

    private async Task<IReadOnlyList<string>> ValidateStaffHarvestPhotosAsync(
        HarvestAssignmentLine line, IReadOnlyList<string>? submitted, bool completing, CancellationToken ct)
    {
        var saved = JsonStringList.Parse(line.HarvestPhotoUrlsJson);
        var photos = JsonStringList.Normalize(submitted ?? saved, int.MaxValue);
        AppException Invalid(string message) => completing
            ? AppException.Conflict($"{line.CrabCode}: {message}")
            : AppException.BadRequest(message);

        if (photos.Count == 0)
            throw Invalid("Vui lòng chụp hoặc chọn ít nhất 1 ảnh thu hoạch.");
        if (photos.Count > 3)
            throw Invalid("Mỗi con cua chỉ được lưu tối đa 3 ảnh thu hoạch.");

        var mediaIds = new HashSet<Guid>();
        var validated = new List<string>(photos.Count);
        foreach (var url in photos)
        {
            if (!MediaReferenceGuard.TryParseContentId(url, out var id))
            {
                // Chỉ giữ URL đã tồn tại trên dòng cũ, không nhận URL ngoài mới.
                if (!saved.Contains(url, StringComparer.OrdinalIgnoreCase))
                    throw Invalid("Ảnh thu hoạch chưa được tải lên.");
                validated.Add(url);
                continue;
            }

            if (!mediaIds.Add(id))
                throw Invalid("Ảnh thu hoạch bị trùng.");
            var asset = await _uow.MediaAssets.GetByIdAsync(id, ct);
            if (asset is null || asset.Category != "image" || asset.IsShared ||
                asset.CrabId != line.CrabId || asset.RelatedEntityType != "crab" ||
                asset.RelatedEntityId != line.CrabId || string.IsNullOrWhiteSpace(asset.StorageKey))
                throw Invalid("Ảnh thu hoạch chưa được tải lên hoặc không thuộc con cua này.");
            validated.Add(MediaReferenceGuard.ContentUrl(id));
        }
        return validated;
    }

    private async Task SaveCompletedAssignmentAsync(HarvestVoucher? voucher, CancellationToken ct)
    {
        var copies = new List<(string Source, string Destination)>();
        try
        {
            if (voucher is not null)
                await ArchiveHarvestPhotosAsync(voucher, copies, ct);

            await _uow.SaveChangesAsync(ct);
        }
        catch
        {
            await DeletePhotoCopiesAsync(copies.Select(copy => copy.Destination));
            throw;
        }

        // Giữ file tạm cho đến khi DB trỏ tới file trong thư mục phiếu.
        await DeletePhotoCopiesAsync(copies.Select(copy => copy.Source));
    }

    private async Task ArchiveHarvestPhotosAsync(HarvestVoucher voucher,
        List<(string Source, string Destination)> copies, CancellationToken ct)
    {
        string? folder = null;
        var archived = new HashSet<Guid>();
        foreach (var line in voucher.Lines)
        foreach (var url in JsonStringList.Parse(line.PhotoUrlsJson).Distinct())
        {
            // Giữ tham chiếu ảnh cũ, chỉ chuyển các ảnh riêng tư do hệ thống quản lý.
            if (!MediaReferenceGuard.TryParseContentId(url, out var id))
                continue;
            var asset = await _uow.MediaAssets.GetByIdAsync(id, ct)
                ?? throw AppException.Conflict("Không tìm thấy ảnh thu hoạch đã tải lên.");
            if (asset.CrabId == line.CrabId && archived.Contains(id))
                continue;
            if (asset.Category != "image" || asset.IsShared || asset.CrabId != line.CrabId ||
                asset.RelatedEntityType != "crab" || asset.RelatedEntityId != line.CrabId)
                throw AppException.Forbidden("Ảnh thu hoạch không thuộc hồ sơ cua của dòng này.");

            var storage = _mediaStorage;
            if (storage is null || asset.Provider != storage.ProviderName)
                throw AppException.Conflict("Kho ảnh thu hoạch hiện không khả dụng.");

            folder ??= await MediaFolderCodeResolver.HarvestVoucherPathAsync(
                _uow, voucher.Id, voucher.VoucherCode, voucher.FarmingAreaId, ct);
            var source = asset.StorageKey;
            await storage.EnsurePrivateAccessAsync(source, ct);
            await using var content = await storage.DownloadAsync(source, ct);
            var uploaded = await storage.UploadAsync(
                content, asset.FileName, asset.ContentType, folder, ct, publicRead: false);
            copies.Add((source, uploaded.StorageKey));

            // URL ảnh giữ nguyên để hồ sơ cua và dòng phiếu cùng đọc được ảnh.
            asset.StorageKey = uploaded.StorageKey;
            asset.SizeBytes = uploaded.SizeBytes;
            asset.RelatedEntityType = "HarvestVoucher";
            asset.RelatedEntityId = voucher.Id;
            asset.BoxId = null;
            asset.Notes = "harvest-photo";
            _uow.MediaAssets.Update(asset);
            archived.Add(id);
        }
    }

    private async Task DeletePhotoCopiesAsync(IEnumerable<string> keys)
    {
        foreach (var key in keys.Distinct())
        {
            try
            {
                await _mediaStorage!.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception error)
            {
                _logger?.LogWarning(error, "Không dọn được tệp ảnh thu hoạch sau khi chuyển thư mục.");
            }
        }
    }

    private static bool IsActiveLine(HarvestAssignmentLine line)
        => line.Status is HarvestAssignmentLineStatus.Assigned or HarvestAssignmentLineStatus.Eligible or HarvestAssignmentLineStatus.InProgress;

    private static List<HarvestAssignmentAuditDto> ReadAudit(HarvestAssignment assignment)
        => string.IsNullOrWhiteSpace(assignment.WorkflowAuditJson)
            ? []
            : JsonSerializer.Deserialize<List<HarvestAssignmentAuditDto>>(assignment.WorkflowAuditJson) ?? [];

    private void AppendAudit(HarvestAssignment assignment, string action, string? reason = null,
        Guid? lineId = null, Guid? previousStaffId = null, Guid? newStaffId = null)
    {
        var history = ReadAudit(assignment);
        history.Add(new HarvestAssignmentAuditDto(DateTime.UtcNow, _currentUser.UserId, action, reason, lineId, previousStaffId, newStaffId));
        assignment.WorkflowAuditJson = JsonSerializer.Serialize(history);
    }

    private static string RequireReason(string? value)
    {
        var reason = NormalizeNullable(value);
        if (reason is null || reason.Length > 1000)
            throw AppException.BadRequest("Cần lý do xử lý (tối đa 1000 ký tự).");
        return reason;
    }

    private async Task<HarvestAssignment> GetOpenManagerAssignmentAsync(Guid id, CancellationToken ct)
    {
        var caller = await _areas.CurrentUserAsync(ct) ?? throw AppException.Unauthorized();
        if (caller.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ Farm Manager được xử lý nhiệm vụ.");
        var assignment = await _uow.HarvestAssignments.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("HarvestAssignment");
        await _areas.EnsureAsync(assignment.FarmingAreaId, manage: false, ct);
        if (assignment.Status is not (HarvestAssignmentStatus.Assigned or HarvestAssignmentStatus.InProgress or HarvestAssignmentStatus.PendingReview))
            throw AppException.Conflict("Nhiệm vụ đã kết thúc.");
        return assignment;
    }

    private async Task<List<HarvestAssignmentLine>> GetUnworkedLinesAsync(HarvestAssignment assignment, CancellationToken ct)
    {
        if (assignment.Status == HarvestAssignmentStatus.PendingReview || assignment.SubmittedAt.HasValue)
            throw AppException.Conflict("Nhiệm vụ đã gửi kết quả; không thể hủy hoặc giao lại.");
        var lines = (await _uow.HarvestAssignmentLines.FindAsync(x => x.HarvestAssignmentId == assignment.Id, ct)).ToList();
        if (lines.Count == 0 || lines.Any(x => x.Outcome.HasValue || x.CheckedAt.HasValue || x.PendingMoltConfirmed || x.PendingHarvestedAt.HasValue))
            throw AppException.Conflict("Nhiệm vụ đã có kết quả; cần đối soát thay vì hủy hoặc giao lại.");
        if (lines.Any(l => IsActiveLine(l) && l.MoltDeadlineUtc <= DateTime.UtcNow))
            throw AppException.Conflict("Có cua vừa hết hạn. Hãy tải lại nhiệm vụ sau khi cập nhật.");
        return lines.Where(IsActiveLine).ToList();
    }

    public async Task<ApiResponse<HarvestAssignmentResultDto>> CancelAssignmentAsync(
        Guid assignmentId, ReviewHarvestAssignmentRequest request, CancellationToken ct = default)
    {
        var assignment = await GetOpenManagerAssignmentAsync(assignmentId, ct);
        var reason = RequireReason(request.Notes);
        var lines = await GetUnworkedLinesAsync(assignment, ct);
        foreach (var line in lines)
        {
            line.Status = HarvestAssignmentLineStatus.Cancelled;
            _uow.HarvestAssignmentLines.Update(line);
        }
        assignment.Status = HarvestAssignmentStatus.Cancelled;
        assignment.CompletedAt = DateTime.UtcNow;
        AppendAudit(assignment, "cancelled", reason);
        _uow.HarvestAssignments.Update(assignment);
        await _uow.SaveChangesAsync(ct);
        // Gửi thông báo cho Staff nhiệm vụ đã hủy.
        await _notifications.NotifyAfterSaveAsync(
    NotificationTypeCodes.AssignmentChanged,
    $"Assignment {assignment.AssignmentCode} đã bị hủy. Lý do: {reason}",
    areaId: assignment.FarmingAreaId,
    tokens: new Dictionary<string, string?> { ["targetType"] = "harvest_assignment", ["targetId"] = assignment.Id.ToString() },
    ct: ct,
    recipientUserIds: [assignment.AssignedToUserId]);
        return OperationResult(assignment, "Đã hủy nhiệm vụ, không thay đổi cua hoặc hộp.");
    }

    public async Task<ApiResponse<HarvestAssignmentResultDto>> ReassignAssignmentAsync(
        Guid assignmentId, ReassignHarvestAssignmentRequest request, CancellationToken ct = default)
    {
        var assignment = await GetOpenManagerAssignmentAsync(assignmentId, ct);
        var reason = RequireReason(request.Reason);
        var lines = await GetUnworkedLinesAsync(assignment, ct);
        if (lines.Count == 0)
            throw AppException.Conflict("Không còn cua cần giao.");
        var staff = await _uow.Users.GetByIdAsync(request.AssignedToUserId, ct);
        if (staff is null || !staff.IsActive || staff.Role != UserRole.FarmStaff || staff.Id == assignment.AssignedToUserId)
            throw AppException.BadRequest("Cần chọn Farm Staff khác đang hoạt động.");
        var membership = await _uow.FarmStaffAssignments.FirstOrDefaultAsync(x =>
            x.StaffUserId == staff.Id && x.ManagerUserId == _currentUser.UserId && x.FarmingAreaId == assignment.FarmingAreaId, ct);
        if (membership is null)
            throw AppException.Forbidden("Nhân viên không thuộc Manager và khu được chọn.");
        await CheckScheduleAsync(staff.Id, lines, request.ConfirmUrgent, ct);
        var previous = assignment.AssignedToUserId;
        foreach (var line in lines)
        {
            var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
                ?? throw AppException.NotFound("Crab");
            EnsureAssignmentLocation(line, crab);
        }
        await _harvestRecorder.ValidateCrabsAsync(lines.Select(x => x.CrabId).ToList(), assignment.FarmingAreaId,
            checkAlreadyHarvested: true, currentVoucherId: null, ct: ct, currentAssignmentId: assignment.Id);
        foreach (var line in lines)
        {
            line.LastReminderMinutes = null; // Nhân viên mới cần nhận nhắc hạn của mình.
            line.Status = HarvestAssignmentLineStatus.Assigned;
            _uow.HarvestAssignmentLines.Update(line);
        }
        assignment.AssignedToUserId = staff.Id;
        assignment.Status = HarvestAssignmentStatus.Assigned;
        assignment.StartedAt = null;
        AppendAudit(assignment, "reassigned", reason, previousStaffId: previous, newStaffId: staff.Id);
        _uow.HarvestAssignments.Update(assignment);
        await _uow.SaveChangesAsync(ct);
        // Gửi thông báo cho Staff cũ và Staff mới về việc giao lại nhiệm vụ.
        await _notifications.NotifyAfterSaveAsync(
    NotificationTypeCodes.AssignmentChanged,
    $"Assignment {assignment.AssignmentCode} đã được giao lại cho nhân viên khác.",
    areaId: assignment.FarmingAreaId,
    tokens: new Dictionary<string, string?> { ["targetType"] = "harvest_assignment", ["targetId"] = assignment.Id.ToString() },
    ct: ct,
    recipientUserIds: [previous]);

        await _notifications.NotifyAfterSaveAsync(
            NotificationTypeCodes.AssignmentAssigned,
            $"Bạn được giao Assignment {assignment.AssignmentCode}.",
            areaId: assignment.FarmingAreaId,
            tokens: new Dictionary<string, string?> { ["targetType"] = "harvest_assignment", ["targetId"] = assignment.Id.ToString() },
            ct: ct,
            recipientUserIds: [staff.Id]);
        return OperationResult(assignment, "Đã giao lại nhiệm vụ.");
    }

    public async Task<ApiResponse<HarvestAssignmentResultDto>> TakeOverAssignmentAsync(
        Guid assignmentId, TakeOverHarvestAssignmentRequest request, CancellationToken ct = default)
    {
        var assignment = await GetOpenManagerAssignmentAsync(assignmentId, ct);
        var reason = RequireReason(request.Reason);
        var previous = assignment.AssignedToUserId;
        var staff = await _uow.Users.GetByIdAsync(previous, ct);
        if (staff?.Role != UserRole.FarmStaff)
            throw AppException.Conflict("Chỉ tiếp nhận nhiệm vụ đang giao cho Staff.");

        // Route dùng cùng khóa giao dịch với thao tác ghi kết quả.
        var lines = await GetUnworkedLinesAsync(assignment, ct);
        if (lines.Count == 0)
            throw AppException.Conflict("Không còn cua cần xử lý.");
        foreach (var line in lines)
        {
            var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
                ?? throw AppException.NotFound("Crab");
            EnsureAssignmentLocation(line, crab);
        }
        await _harvestRecorder.ValidateCrabsAsync(lines.Select(line => line.CrabId).ToList(),
            assignment.FarmingAreaId, checkAlreadyHarvested: true,
            currentVoucherId: null, ct: ct, currentAssignmentId: assignment.Id);

        foreach (var line in lines)
        {
            line.Status = HarvestAssignmentLineStatus.Assigned;
            _uow.HarvestAssignmentLines.Update(line);
        }
        assignment.AssignedToUserId = _currentUser.UserId;
        assignment.Status = HarvestAssignmentStatus.Assigned;
        assignment.StartedAt = null;
        AppendAudit(assignment, "taken-over", reason, previousStaffId: previous,
            newStaffId: assignment.AssignedToUserId);
        _uow.HarvestAssignments.Update(assignment);
        await _uow.SaveChangesAsync(ct);
        await _notifications.NotifyAfterSaveAsync(NotificationTypeCodes.AssignmentChanged,
            $"Manager đã tiếp nhận nhiệm vụ {assignment.AssignmentCode}.",
            areaId: assignment.FarmingAreaId,
            tokens: new Dictionary<string, string?>
            {
                ["targetType"] = "harvest_assignment",
                ["targetId"] = assignment.Id.ToString()
            },
            ct: ct, recipientUserIds: [previous]);
        return OperationResult(assignment, "Đã tiếp nhận nhiệm vụ.");
    }

    public async Task<ApiResponse<HarvestAssignmentResultDto>> SkipAssignmentLineAsync(
        Guid assignmentId, Guid lineId, SkipHarvestAssignmentLineRequest request, CancellationToken ct = default)
    {
        var assignment = await GetOpenManagerAssignmentAsync(assignmentId, ct);
        var reason = RequireReason(request.Reason);
        var line = await _uow.HarvestAssignmentLines.GetByIdAsync(lineId, ct)
            ?? throw AppException.NotFound("HarvestAssignmentLine");
        if (line.HarvestAssignmentId != assignment.Id || !IsActiveLine(line) || line.MoltDeadlineUtc <= DateTime.UtcNow)
            throw AppException.Conflict("Dòng cua không thuộc nhiệm vụ đang mở.");
        var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
            ?? throw AppException.NotFound("Crab");
        var terminal = crab.Status is CrabStatus.Dead or CrabStatus.Missing;
        var moved = crab.BoxId.HasValue && crab.BoxId != line.BoxId;
        if (!terminal && !moved)
            throw AppException.Conflict("Chỉ xử lý ngoại lệ cua đã chết, thất lạc hoặc đổi vị trí.");
        if (crab.Status == CrabStatus.Dead && line.PendingMoltConfirmed)
            throw AppException.Conflict(
                "Cua có xác nhận lột chưa được ghi vào lịch sử; cần đối soát trước khi bỏ qua dòng.");
        if (!terminal && (line.Outcome == HarvestAssignmentOutcome.Harvested || line.PendingMoltConfirmed))
            throw AppException.Conflict("Cua có bằng chứng thu hoạch/lột; cần đối soát trước.");

        // Retain submitted evidence verbatim, but never count skipped results as harvest.
        // No crab/box mutation here; mortality/missing/transfer owns those changes.
        line.Status = HarvestAssignmentLineStatus.Skipped;
        AppendAudit(assignment, "line-skipped", $"{crab.Status}; {reason}", line.Id);
        _uow.HarvestAssignmentLines.Update(line);
        _uow.HarvestAssignments.Update(assignment);
        await _uow.SaveChangesAsync(ct);
        return OperationResult(assignment, "Đã xử lý ngoại lệ, giữ nguyên hồ sơ cua và kết quả đã gửi.");
    }

    private static ApiResponse<HarvestAssignmentResultDto> OperationResult(HarvestAssignment assignment, string message)
        => ApiResponse<HarvestAssignmentResultDto>.Ok(new HarvestAssignmentResultDto(
            assignment.Id, assignment.AssignmentCode, assignment.Status.ToString(), null, null, 0, 0), message);

    private async Task<(List<HarvestAssignmentLine> Lines, List<HarvestAssignmentLine> Harvested, List<HarvestAssignmentLine> Deferred, List<HarvestAssignmentLine> Died)>
        ValidateCompletionAsync(HarvestAssignment assignment, DateTime now, CancellationToken ct)
    {
        var lines = (await _uow.HarvestAssignmentLines.FindAsync(
            x => x.HarvestAssignmentId == assignment.Id,
            ct)).ToList();

        if (lines.Count == 0)
            throw AppException.Conflict("Assignment không có cua được giao.");

        foreach (var item in lines) HarvestSchedule.Expire(item, now);
        if (lines.Any(x => x.Status == HarvestAssignmentLineStatus.Expired) && !lines.Any(IsActiveLine))
            throw AppException.Conflict("Nhiệm vụ đã hết hạn.");
        // Skipped lines retain their evidence, but are not candidates for voucher creation.
        lines = lines.Where(IsActiveLine).ToList();
        if (lines.Any(x => x.Outcome is null))
            throw AppException.Conflict("Cần xử lý tất cả cua trước khi hoàn tất task.");

        var diedLines = lines
            .Where(x => x.Outcome == HarvestAssignmentOutcome.Died)
            .ToList();
        var harvestedLines = lines
            .Where(x => x.Outcome == HarvestAssignmentOutcome.Harvested)
            .ToList();

        var deferredLines = lines
            .Where(x => x.Outcome == HarvestAssignmentOutcome.ContinueRaising)
            .ToList();

        if (deferredLines.Any(x => string.IsNullOrWhiteSpace(x.EligibilityReason)))
            throw AppException.Conflict("Cần có lý do nuôi tiếp cho tất cả cua được hoãn.");

        // Revalidate ALL pending outcomes, including deferred crabs, before
        // creating a voucher or applying any molt/harvest effects.
        var livingOutcomeLines = lines
            .Where(line => line.Outcome != HarvestAssignmentOutcome.Died)
            .ToList();
        if (livingOutcomeLines.Count > 0)
        {
            await _harvestRecorder.ValidateCrabsAsync(
                livingOutcomeLines.Select(line => line.CrabId).Distinct().ToList(),
                assignment.FarmingAreaId, checkAlreadyHarvested: true,
                currentVoucherId: null, ct: ct, currentAssignmentId: assignment.Id);
        }

        foreach (var line in livingOutcomeLines)
        {
            var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
                ?? throw AppException.Conflict($"Không tìm thấy cua {line.CrabCode}.");
            EnsureAssignmentLocation(line, crab);
            if (line.Outcome == HarvestAssignmentOutcome.Harvested && line.PendingHarvestedAt is DateTime at)
                EnsureHarvestTime(crab, at, now);
        }

        foreach (var line in diedLines)
        {
            var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
                ?? throw AppException.Conflict($"Không tìm thấy cua {line.CrabCode}.");
            var hasMortalityRecord = await _uow.CrabMortalityRecords.AnyAsync(
                record => record.CrabId == crab.Id,
                ct);

            if (crab.Status != CrabStatus.Dead || !hasMortalityRecord)
                throw AppException.Conflict(
                    $"Cần có bản ghi tử vong hợp lệ cho cua {line.CrabCode} trước khi hoàn tất.");
        }

        foreach (var line in deferredLines)
        {
            var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
                ?? throw AppException.Conflict($"Không tìm thấy cua {line.CrabCode}.");

            if (!line.PendingMoltConfirmed
                && crab.MoltedAt is null
                && now > crab.StockedAt.AddDays(45))
            {
                throw AppException.Conflict(
                    $"Cua {line.CrabCode} đã quá 45 ngày và chưa lột; không thể tiếp tục nuôi.");
            }
        }

        if (harvestedLines.Count > 0)
        {
            if (harvestedLines.Any(line =>
                    !line.HarvestWeightGram.HasValue
                    || line.HarvestWeightGram.Value <= 0))
            {
                throw AppException.Conflict(
                    "Thiếu khối lượng hợp lệ của cua thu hoạch.");
            }

            if (harvestedLines.Any(line =>
                    !HarvestRecorder.IsValidCarapaceMeasurement(line.HarvestCarapaceLengthMm)
                    || !HarvestRecorder.IsValidCarapaceMeasurement(line.HarvestCarapaceWidthMm)))
            {
                throw AppException.Conflict(
                    "Chiều dài và chiều rộng mai phải lớn hơn 0 và không quá 1.000 mm. Hãy cập nhật số đo trước khi hoàn tất.");
            }

            if (harvestedLines.Any(line => !line.PendingHarvestedAt.HasValue))
            {
                throw AppException.Conflict(
                    "Thiếu thời điểm thu hoạch của cua.");
            }

            var requests = harvestedLines.Select(line =>
                new HarvestLineRequest(
                    CrabId: line.CrabId,
                    WeightGram: line.HarvestWeightGram!.Value,
                    Grade: line.HarvestGrade,
                    IsSoftshell: line.HarvestIsSoftshell ?? true,
                    Notes: line.HarvestNotes,
                    ConditionLabel: line.HarvestConditionLabel,
                    PhotoUrls: JsonStringList.Parse(line.HarvestPhotoUrlsJson),
                    Result: "passed")).ToList();

            _harvestRecorder.ValidateHarvestLines(
                requests,
                requirePositiveWeight: true);

        }

        return (lines, harvestedLines, deferredLines, diedLines);
    }
}
