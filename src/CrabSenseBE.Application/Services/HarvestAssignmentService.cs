using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public sealed class HarvestAssignmentService : IHarvestAssignmentService
{
    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly FarmAreaScope _areas;
    private readonly HarvestRecorder _harvestRecorder;
    private readonly INotificationService _notifications;
    private readonly HarvestSizeConfiguration? _sizeConfiguration;
    private readonly IMediaStorageService? _mediaStorage;
    private readonly ILogger<HarvestAssignmentService>? _logger;

    public HarvestAssignmentService(
        IUnitOfWork uow,
        ICurrentUserService currentUser,
        HarvestRecorder harvestRecorder,
        INotificationService notifications,
        HarvestSizeConfiguration? sizeConfiguration = null,
        IMediaStorageService? mediaStorage = null,
        ILogger<HarvestAssignmentService>? logger = null)
    {
        _uow = uow;
        _currentUser = currentUser;
        _harvestRecorder = harvestRecorder;
        _areas = new FarmAreaScope(uow, currentUser);
        _notifications = notifications;
        _sizeConfiguration = sizeConfiguration;
        _mediaStorage = mediaStorage;
        _logger = logger;
    }

    //--------------------------------
    // Manager tạo task
    //--------------------------------
    public async Task<ApiResponse<HarvestAssignmentDto>> CreateAssignmentAsync(
    CreateHarvestAssignmentRequest request, CancellationToken ct = default)
    {
        if (request.FarmingAreaId == Guid.Empty)
            throw AppException.BadRequest("Cần chọn khu nuôi.");

        if (!request.SelfPerform && request.AssignedToUserId == Guid.Empty)
            throw AppException.BadRequest("Cần chọn nhân viên.");

        if (request.CrabIds is null || request.CrabIds.Count == 0)
            throw AppException.BadRequest("Assignment phải có ít nhất một con cua.");

        var crabIds = request.CrabIds.Distinct().ToList();
        if (crabIds.Count != request.CrabIds.Count)
            throw AppException.BadRequest("Danh sách cua có mã bị trùng.");

        var manager = await _uow.Users.GetByIdAsync(_currentUser.UserId, ct)
            ?? throw AppException.Unauthorized("Không xác định được Manager.");

        if (!manager.IsActive || manager.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ Farm Manager đang hoạt động mới được giao task.");

        // Xác nhận Manager được phân công vào khu này.
        await _areas.EnsureAsync(
            request.FarmingAreaId,
            manage: false,
            ct);

        // Tự thực hiện luôn lấy ID Manager từ phiên hiện tại.
        var assigneeId = request.SelfPerform ? manager.Id : request.AssignedToUserId;
        if (!request.SelfPerform)
        {
            var staff = await _uow.Users.GetByIdAsync(assigneeId, ct);
            if (staff is null || !staff.IsActive || staff.Role != UserRole.FarmStaff)
                throw AppException.BadRequest("Nhân viên không tồn tại, không hoạt động hoặc không phải Farm Staff.");
            var staffAssignment = await _uow.FarmStaffAssignments.FirstOrDefaultAsync(
                x => x.StaffUserId == assigneeId
                    && x.ManagerUserId == manager.Id
                    && x.FarmingAreaId == request.FarmingAreaId, ct);
            if (staffAssignment is null)
                throw AppException.Forbidden("Nhân viên không thuộc Manager và khu được chọn.");
        }

        var assignment = new HarvestAssignment
        {
            // Mã ngắn hơn giới hạn 40 ký tự trong mapping.
            AssignmentCode = $"HA-{Guid.NewGuid():N}".ToUpperInvariant(),
            FarmingAreaId = request.FarmingAreaId,
            AssignedByUserId = manager.Id,
            AssignedToUserId = assigneeId,
            Status = HarvestAssignmentStatus.Assigned,
            Notes = NormalizeNullable(request.Notes)
        };

        foreach (var crabId in crabIds)
        {
            var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
                ?? throw AppException.NotFound("Crab");

            if (crab.Status is not (CrabStatus.Alive or CrabStatus.Molting))
            {
                throw AppException.Conflict(
                    $"Cua {crab.Code} phải đang nuôi hoặc đang lột xác để được giao nhiệm vụ.");
            }

            if (crab.BoxId is not Guid boxId)
            {
                throw AppException.Conflict($"Cua {crab.Code} chưa thuộc Box nào.");
            }

            var box = await _uow.Boxes.GetByIdAsync(boxId, ct)
                ?? throw AppException.Conflict($"Không tìm thấy Box của cua {crab.Code}.");

            var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct);

            if (row is null)
            {
                throw AppException.Conflict($"Không tìm thấy dãy nuôi của cua {crab.Code}.");
            }

            if (row.FarmingAreaId != request.FarmingAreaId)
            {
                throw AppException.BadRequest($"Cua {crab.Code} không thuộc khu được giao.");
            }

            // Không giao cua đang nằm trong một Assignment chưa xử lý xong.
            var hasOpenAssignment =
                await _uow.HarvestAssignmentLines.AnyAsync(
                    line => line.CrabId == crab.Id
                        && (line.Status == HarvestAssignmentLineStatus.Assigned
                            || line.Status == HarvestAssignmentLineStatus.Eligible
                            || line.Status == HarvestAssignmentLineStatus.InProgress), ct);

            if (hasOpenAssignment)
            {
                throw AppException.Conflict($"Cua {crab.Code} đang nằm trong một task chưa hoàn tất.");
            }

            await _harvestRecorder.ValidateCrabsAsync([crab.Id], request.FarmingAreaId,
                checkAlreadyHarvested: true, currentVoucherId: null, ct: ct);

            // Lưu snapshot vị trí và mã cua tại thời điểm Manager giao việc.
            assignment.Lines.Add(new HarvestAssignmentLine
            {
                HarvestAssignmentId = assignment.Id,
                CrabId = crab.Id,
                CrabCode = crab.Code,
                BoxId = box.Id,
                BoxCode = box.Code,
                Status = HarvestAssignmentLineStatus.Assigned
            });
        }

        if (request.SelfPerform)
            AppendAudit(assignment, "self-assigned", newStaffId: assigneeId);
        await _uow.HarvestAssignments.AddAsync(assignment, ct);
        await _uow.SaveChangesAsync(ct);
        // Chỉ thông báo khi giao nhiệm vụ cho Staff.
        if (!request.SelfPerform)
            await _notifications.NotifyAsync(
    NotificationTypeCodes.AssignmentAssigned,
    $"Bạn được giao Assignment {assignment.AssignmentCode}, gồm {assignment.Lines.Count} cua cần kiểm tra và xử lý.",
    areaId: assignment.FarmingAreaId,
    tokens: new Dictionary<string, string?>
    {
        ["targetType"] = "harvest_assignment",
        ["targetId"] = assignment.Id.ToString(),
        ["assignmentCode"] = assignment.AssignmentCode,
        ["crabCount"] = assignment.Lines.Count.ToString()
    },
    ct: ct,
    recipientUserIds: [assignment.AssignedToUserId]);

        var response = new HarvestAssignmentDto(
            assignment.Id,
            assignment.AssignmentCode,
            assignment.FarmingAreaId,
            assignment.AssignedToUserId,
            assignment.Status.ToString(),
            assignment.Lines.Count);

        return ApiResponse<HarvestAssignmentDto>.Ok(response, "Đã tạo nhiệm vụ thu hoạch.");
    }
    //--------------------------------
    // Người được giao lưu kết quả xử lý từng cua.
    // Voucher chỉ được tạo trong CompleteAssignmentAsync.
    //--------------------------------
    public async Task<ApiResponse<HarvestAssignmentResultDto>>
        SubmitAssignmentResultsAsync(
            Guid assignmentId,
            SubmitHarvestAssignmentResultsRequest request,
            CancellationToken ct = default)
    {
        var assignment = await _uow.HarvestAssignments.GetByIdAsync(
            assignmentId,
            ct);

        if (assignment is null)
            throw AppException.NotFound("HarvestAssignment");

        // Chỉ người đang được giao mới được ghi kết quả.
        if (assignment.AssignedToUserId != _currentUser.UserId)
            throw AppException.Forbidden("Bạn không được giao nhiệm vụ này.");

        await _areas.EnsureAsync(
            assignment.FarmingAreaId,
            manage: false,
            ct);

        // Người được giao phải bắt đầu nhiệm vụ trước khi ghi kết quả.
        if (assignment.Status != HarvestAssignmentStatus.InProgress)
            throw AppException.Conflict("Cần nhận Assignment trước khi xử lý.");

        var submitted = request.Lines?.ToList() ?? [];

        if (submitted.Count == 0)
            throw AppException.BadRequest("Cần gửi ít nhất một kết quả.");

        if (submitted.Select(x => x.AssignmentLineId).Distinct().Count()
            != submitted.Count)
        {
            throw AppException.BadRequest("Không được gửi trùng Assignment Line.");
        }

        var assignmentLines =
            (await _uow.HarvestAssignmentLines.FindAsync(
                line => line.HarvestAssignmentId == assignmentId,
                ct))
            .ToList();

        if (assignmentLines.Count == 0)
            throw AppException.Conflict("Assignment không có cua được giao.");

        var linesById = assignmentLines.ToDictionary(line => line.Id);
        var staffRequiresPhotos = (await _areas.CurrentUserAsync(ct))?.Role == UserRole.FarmStaff;
        var validatedPhotos = new Dictionary<Guid, IReadOnlyList<string>>();

        var now = DateTime.UtcNow;
        var pendingCrabStates =
            new Dictionary<Guid, (CrabCondition? Condition, string? MoltingStage)>();


        // Kiểm tra toàn bộ request trước khi sửa entity.
        foreach (var result in submitted)
        {
            if (!Enum.IsDefined(
                    typeof(HarvestAssignmentOutcome),
                    result.Outcome))
            {
                throw AppException.BadRequest("Outcome không hợp lệ.");
            }

            if (!linesById.TryGetValue(
                    result.AssignmentLineId,
                    out var assignmentLine))
            {
                throw AppException.BadRequest("Có Assignment Line không thuộc nhiệm vụ này.");
            }

            // Chỉ nhận kết quả cho các dòng thuộc task Staff đã nhận.
            // Cho phép cập nhật lại kết quả khi task vẫn đang InProgress.
            if (assignmentLine.Status != HarvestAssignmentLineStatus.InProgress)
            {
                throw AppException.Conflict("Dòng cua không thuộc Assignment đang được xử lý.");
            }

            if (result.Outcome == HarvestAssignmentOutcome.ContinueRaising
                && string.IsNullOrWhiteSpace(result.Reason))
            {
                throw AppException.BadRequest("Cần ghi lý do chọn nuôi tiếp.");
            }

            if (result.Outcome == HarvestAssignmentOutcome.Harvested
                && (!result.WeightGram.HasValue || result.WeightGram.Value <= 0))
            {
                throw AppException.BadRequest("Cua thu hoạch phải có khối lượng lớn hơn 0.");
            }

            if (result.Outcome == HarvestAssignmentOutcome.Harvested)
            {
                if (!HarvestRecorder.IsValidCarapaceMeasurement(result.CarapaceLengthMm))
                    throw AppException.BadRequest("Chiều dài mai phải lớn hơn 0 và không quá 1.000 mm.");

                if (!HarvestRecorder.IsValidCarapaceMeasurement(result.CarapaceWidthMm))
                    throw AppException.BadRequest("Chiều rộng mai phải lớn hơn 0 và không quá 1.000 mm.");

                if (!result.HarvestedAt.HasValue)
                    throw AppException.BadRequest("Cần nhập ngày giờ thu hoạch.");

                if (staffRequiresPhotos)
                    validatedPhotos[assignmentLine.Id] = await ValidateStaffHarvestPhotosAsync(
                        assignmentLine, result.PhotoUrls, completing: false, ct);
            }

            var currentConditionProvided =
                !string.IsNullOrWhiteSpace(result.CurrentCondition);
            var currentStageProvided =
                !string.IsNullOrWhiteSpace(result.CurrentMoltingStage);
            if (result.Outcome != HarvestAssignmentOutcome.ContinueRaising
                && (currentConditionProvided || currentStageProvided))
                throw AppException.BadRequest(
                    "Chỉ nhập tình trạng hiện tại cho cua được chọn nuôi tiếp.");

            if (result.Outcome == HarvestAssignmentOutcome.ContinueRaising)
            {
                CrabCondition? currentCondition = currentConditionProvided
                    ? ParseCurrentCondition(result.CurrentCondition!)
                    : null;
                var currentStage = NormalizeCurrentMoltingStage(
                    result.CurrentMoltingStage);

                if (currentCondition is CrabCondition.Dead
                    or CrabCondition.Harvested
                    or CrabCondition.Sold)
                    throw AppException.BadRequest(
                        "Condition hiện tại không hợp lệ cho cua được chọn nuôi tiếp.");

                if (currentStage is not null)
                {
                    var stageCondition = CrabConditions.FromMoltingAndStatus(
                        currentStage, CrabStatus.Alive);
                    if (currentCondition.HasValue
                        && currentCondition.Value is not (
                            CrabCondition.Problem or CrabCondition.Weak)
                        && currentCondition.Value != stageCondition)
                        throw AppException.BadRequest(
                            "CurrentCondition không khớp với CurrentMoltingStage.");

                    currentCondition ??= stageCondition;
                }

                if (currentCondition.HasValue && currentStage is null)
                    currentStage = MoltingStageForCondition(currentCondition.Value);

                pendingCrabStates[result.AssignmentLineId] =
                    (currentCondition, currentStage);
            }

            var crab = await _uow.Crabs.GetByIdAsync(assignmentLine.CrabId, ct)
                ?? throw AppException.Conflict($"Không tìm thấy cua {assignmentLine.CrabCode}.");
            if (result.Outcome == HarvestAssignmentOutcome.Died)
            {
                var hasMortalityRecord = await _uow.CrabMortalityRecords.AnyAsync(
                    record => record.CrabId == crab.Id,
                    ct);

                if (crab.Status != CrabStatus.Dead || !hasMortalityRecord)
                    throw AppException.Conflict(
                        "Hãy ghi nhận tử vong trước khi đánh dấu cua đã chết trong Assignment.");

                continue;
            }

            EnsureAssignmentLocation(assignmentLine, crab);
            if (result.Outcome == HarvestAssignmentOutcome.Harvested)
                EnsureHarvestTime(crab, result.HarvestedAt!.Value.UtcDateTime, now);

            var hasMolted = result.MoltConfirmed || crab.MoltedAt.HasValue;

            if (result.Outcome == HarvestAssignmentOutcome.ContinueRaising
                && !hasMolted
                && now > crab.StockedAt.AddDays(45))
            {
                throw AppException.Conflict(
                    $"Cua {assignmentLine.CrabCode} đã quá 45 ngày từ ngày thả nuôi và chưa lột; bắt buộc thu hoạch.");
            }
        }

        // Xác nhận các cua gửi lên vẫn thuộc khu và chưa bị thu hoạch ở nơi khác.
        var submittedCrabIds = submitted
            .Where(result => result.Outcome != HarvestAssignmentOutcome.Died)
            .Select(result => linesById[result.AssignmentLineId].CrabId)
            .Distinct()
            .ToList();
        if (submittedCrabIds.Count > 0)
        {
            await _harvestRecorder.ValidateCrabsAsync(
            submittedCrabIds,
            assignment.FarmingAreaId,
            checkAlreadyHarvested: true,
            currentVoucherId: null,
            ct: ct,
            currentAssignmentId: assignment.Id);
        }


        // Chạy các kiểm tra thu hoạch chỉ trên những cua Staff chọn thu hoạch.
        var harvestedResults = submitted
            .Where(result => result.Outcome == HarvestAssignmentOutcome.Harvested)
            .ToList();

        var sizeConfig = new HarvestSizeConfig(0, null, HarvestSizeThresholds.Default);
        if (harvestedResults.Count > 0)
        {
            if (_sizeConfiguration is not null)
                sizeConfig = await _sizeConfiguration.CurrentAsync(assignment.FarmingAreaId, ct);
            foreach (var result in harvestedResults)
                HarvestSizeConfiguration.VerifyVersion(sizeConfig, result.SizeConfigVersion);

            var harvestRequests = harvestedResults
                .Select(result =>
                {
                    var assignmentLine = linesById[result.AssignmentLineId];

                    return new HarvestLineRequest(
                        CrabId: assignmentLine.CrabId,
                        WeightGram: result.WeightGram!.Value,
                        Grade: null,
                        IsSoftshell: result.IsSoftshell,
                        Notes: result.Notes,
                        ConditionLabel: result.ConditionLabel,
                        PhotoUrls: result.PhotoUrls,
                        Result: "passed");
                })
                .ToList();

            _harvestRecorder.ValidateHarvestLines(
                harvestRequests,
                requirePositiveWeight: true);
        }


        // Chỉ lưu lựa chọn và thông tin tạm trên Assignment Line.
        // Giữ Status = InProgress để cua vẫn được giữ trong task đang mở.
        foreach (var result in submitted)
        {
            var line = linesById[result.AssignmentLineId];

            line.Outcome = result.Outcome;
            line.CheckedAt = now;
            line.CheckedByUserId = _currentUser.UserId;
            line.Notes = NormalizeNullable(result.Notes);
            line.PendingMoltConfirmed = result.MoltConfirmed;

            // Chưa thu hoạch thật ở bước này nên chưa ghi HarvestedAt.
            line.HarvestedAt = null;
            if (result.Outcome == HarvestAssignmentOutcome.Died)
            {
                line.EligibilityReason = null;
                line.HarvestWeightGram = null;
                line.HarvestGrade = null;
                line.SizeConfigVersionId = null;
                line.HarvestCarapaceLengthMm = null;
                line.HarvestCarapaceWidthMm = null;
                line.PendingHarvestedAt = null;
                line.PendingCondition = null;
                line.PendingMoltingStage = null;
                line.HarvestIsSoftshell = null;
                line.HarvestConditionLabel = null;
                line.HarvestNotes = null;
                line.HarvestPhotoUrlsJson = "[]";

                _uow.HarvestAssignmentLines.Update(line);
                continue;
            }

            if (result.Outcome == HarvestAssignmentOutcome.ContinueRaising)
            {
                line.EligibilityReason = NormalizeNullable(result.Reason);

                // Xóa dữ liệu thu hoạch cũ nếu Staff đổi lựa chọn sang nuôi tiếp.
                line.HarvestWeightGram = null;
                line.HarvestGrade = null;
                line.SizeConfigVersionId = null;
                line.HarvestCarapaceLengthMm = null;
                line.HarvestCarapaceWidthMm = null;
                line.PendingHarvestedAt = null;
                line.HarvestIsSoftshell = null;
                line.HarvestConditionLabel = null;
                line.HarvestNotes = null;
                line.HarvestPhotoUrlsJson = "[]";

                var pendingState = pendingCrabStates[result.AssignmentLineId];
                if (pendingState.Condition.HasValue
                    || pendingState.MoltingStage is not null)
                {
                    line.PendingCondition = pendingState.Condition;
                    line.PendingMoltingStage = pendingState.MoltingStage;
                }
            }
            else
            {
                line.EligibilityReason = null;
                line.PendingCondition = null;
                line.PendingMoltingStage = null;
                line.HarvestWeightGram = result.WeightGram;
                // Ghi cỡ theo cân nặng khi nhân viên nộp kết quả.
                line.HarvestGrade = HarvestSize.FromWeightGram(result.WeightGram!.Value, sizeConfig.Thresholds);
                line.SizeConfigVersionId = sizeConfig.VersionId;
                line.HarvestCarapaceLengthMm = result.CarapaceLengthMm;
                line.HarvestCarapaceWidthMm = result.CarapaceWidthMm;
                line.PendingHarvestedAt = result.HarvestedAt!.Value.UtcDateTime;
                line.HarvestIsSoftshell = result.IsSoftshell;
                line.HarvestConditionLabel =
                    NormalizeNullable(result.ConditionLabel);
                line.HarvestNotes = NormalizeNullable(result.Notes);
                line.HarvestPhotoUrlsJson =
                    JsonStringList.Serialize(validatedPhotos.TryGetValue(line.Id, out var photos)
                        ? photos : result.PhotoUrls);
            }

            _uow.HarvestAssignmentLines.Update(line);
        }

        await _uow.SaveChangesAsync(ct);

        // Trả số lượng kết quả đã lưu trên toàn task, không chỉ request lần này.
        var harvestedCount = assignmentLines.Count(
            line => IsActiveLine(line) && line.Outcome == HarvestAssignmentOutcome.Harvested);

        var deferredCount = assignmentLines.Count(
            line => IsActiveLine(line) && line.Outcome == HarvestAssignmentOutcome.ContinueRaising);
        var diedCount = assignmentLines.Count(
            line => IsActiveLine(line) && line.Outcome == HarvestAssignmentOutcome.Died);

        return ApiResponse<HarvestAssignmentResultDto>.Ok(
            new HarvestAssignmentResultDto(
                assignment.Id,
                assignment.AssignmentCode,
                assignment.Status.ToString(),
                VoucherId: null,
                VoucherCode: null,
                HarvestedCount: harvestedCount,
                DeferredCount: deferredCount,
                DiedCount: diedCount),
            "Đã lưu kết quả xử lý cua.");
    }

    //--------------------------------
    // Manager xem task trong khu của mình; Staff chỉ xem task được giao cho mình
    //--------------------------------
    public async Task<ApiResponse<IEnumerable<HarvestAssignmentListItemDto>>>
    GetAssignmentsAsync(
        Guid? farmingAreaId = null,
        CancellationToken ct = default)
    {
        var caller = await _areas.CurrentUserAsync(ct)
            ?? throw AppException.Unauthorized();

        if (caller.Role is not UserRole.FarmManager
            and not UserRole.FarmStaff)
        {
            throw AppException.Forbidden("Chỉ Farm Manager hoặc Farm Staff được xem Assignment.");
        }

        // Lấy danh sách khu từ phân công trong database, không tin khu do client gửi.
        var allowedAreaIds = await _areas.AreaIdsAsync(ct)
            ?? new HashSet<Guid>();

        if (farmingAreaId.HasValue)
        {
            await _areas.EnsureAsync(
                farmingAreaId.Value,
                manage: false,
                ct);

            allowedAreaIds.IntersectWith(new[] { farmingAreaId.Value });
        }

        if (allowedAreaIds.Count == 0)
        {
            return ApiResponse<IEnumerable<HarvestAssignmentListItemDto>>.Ok(
                Array.Empty<HarvestAssignmentListItemDto>());
        }

        // Manager xem task trong khu mình quản lý.
        // Staff chỉ xem task được giao cho chính mình.
        var assignments = caller.Role == UserRole.FarmManager
            ? (await _uow.HarvestAssignments.FindAsync(
                    x => allowedAreaIds.Contains(x.FarmingAreaId),
                    ct))
                .ToList()
            : (await _uow.HarvestAssignments.FindAsync(
                    x => x.AssignedToUserId == caller.Id
                        && allowedAreaIds.Contains(x.FarmingAreaId),
                    ct))
                .ToList();

        assignments = assignments
            .OrderByDescending(x => x.CreatedAt)
            .ToList();

        if (assignments.Count == 0)
        {
            return ApiResponse<IEnumerable<HarvestAssignmentListItemDto>>.Ok(
                Array.Empty<HarvestAssignmentListItemDto>());
        }

        var assignmentIds = assignments
            .Select(x => x.Id)
            .ToList();

        var lines = (await _uow.HarvestAssignmentLines.FindAsync(
            x => assignmentIds.Contains(x.HarvestAssignmentId),
            ct)).ToList();

        var vouchers = (await _uow.HarvestVouchers.FindAsync(
            x => x.HarvestAssignmentId.HasValue
                && assignmentIds.Contains(x.HarvestAssignmentId.Value),
            ct)).ToList();

        var linesByAssignment = lines
            .GroupBy(x => x.HarvestAssignmentId)
            .ToDictionary(x => x.Key, x => x.ToList());

        var vouchersByAssignment = vouchers
            .Where(x => x.HarvestAssignmentId.HasValue)
            .GroupBy(x => x.HarvestAssignmentId!.Value)
            .ToDictionary(x => x.Key, x => x.Count());

        var result = assignments.Select(assignment =>
        {
            var assignmentLines = linesByAssignment.TryGetValue(
                assignment.Id,
                out var foundLines)
                    ? foundLines
                    : new List<HarvestAssignmentLine>();

            return new HarvestAssignmentListItemDto(
                assignment.Id,
                assignment.AssignmentCode,
                assignment.FarmingAreaId,
                assignment.AssignedToUserId,
                assignment.Status.ToString(),
                assignment.CreatedAt,
                assignment.StartedAt,
                assignment.CompletedAt,
                assignmentLines.Count,
                assignmentLines.Count(
                    x => IsActiveLine(x) && x.Outcome == HarvestAssignmentOutcome.Harvested
                        || x.Status == HarvestAssignmentLineStatus.Harvested),

                assignmentLines.Count(
                    x => IsActiveLine(x) && x.Outcome == HarvestAssignmentOutcome.ContinueRaising
                        || x.Status == HarvestAssignmentLineStatus.Deferred),
                vouchersByAssignment.GetValueOrDefault(assignment.Id),
                assignmentLines.Count(
                    x => x.Status == HarvestAssignmentLineStatus.Skipped
                        && x.Outcome != HarvestAssignmentOutcome.Died),
                assignmentLines.Count(
                    x => x.Outcome == HarvestAssignmentOutcome.Died
                        || x.Status == HarvestAssignmentLineStatus.Died));
        }).ToList();

        return ApiResponse<IEnumerable<HarvestAssignmentListItemDto>>.Ok(result);
    }

    //--------------------------------
    // Manager xem task trong khu của mình; Staff chỉ xem task được giao cho mình (ID)
    //--------------------------------
    public async Task<ApiResponse<HarvestAssignmentDetailDto>>
        GetAssignmentByIdAsync(
            Guid assignmentId,
            CancellationToken ct = default)
    {
        var assignment = await _uow.HarvestAssignments.GetByIdAsync(
            assignmentId,
            ct);

        if (assignment is null)
            throw AppException.NotFound("HarvestAssignment");

        var caller = await _areas.CurrentUserAsync(ct)
            ?? throw AppException.Unauthorized();

        // Manager chỉ xem Assignment thuộc khu được phân công.
        if (caller.Role == UserRole.FarmManager)
        {
            await _areas.EnsureAsync(
                assignment.FarmingAreaId,
                manage: false,
                ct);
        }
        // Staff chỉ xem Assignment của mình.
        else if (caller.Role == UserRole.FarmStaff)
        {
            if (assignment.AssignedToUserId != caller.Id)
                throw AppException.Forbidden(
                    "Assignment này không được giao cho bạn.");

            await _areas.EnsureAsync(
                assignment.FarmingAreaId,
                manage: false,
                ct);
        }
        else
        {
            throw AppException.Forbidden(
                "Chỉ Farm Manager hoặc Farm Staff được xem Assignment.");
        }

        var lines = (await _uow.HarvestAssignmentLines.FindAsync(
            x => x.HarvestAssignmentId == assignment.Id,
            ct)).ToList();

        var lineIds = lines.Select(x => x.Id).ToList();

        // Chỉ lấy HarvestLine liên quan tới các dòng của Assignment này.
        var harvestLines = lineIds.Count == 0
            ? new List<HarvestLine>()
            : (await _uow.HarvestLines.FindAsync(
                x => x.HarvestAssignmentLineId.HasValue
                    && lineIds.Contains(x.HarvestAssignmentLineId.Value),
                ct)).ToList();

        var harvestLinesByAssignmentLine = harvestLines
            .Where(x => x.HarvestAssignmentLineId.HasValue)
            .ToDictionary(
                x => x.HarvestAssignmentLineId!.Value,
                x => x);

        var vouchers = (await _uow.HarvestVouchers.FindAsync(
            x => x.HarvestAssignmentId == assignment.Id,
            ct)).ToList();

        // Tra tên người giao, người được giao và người đã thao tác trong cùng lượt.
        var audit = ReadAudit(assignment);
        var personIds = lines
            .Select(line => line.CheckedByUserId.GetValueOrDefault())
            .Concat(audit.Select(entry => entry.ActorId))
            .Append(assignment.AssignedByUserId)
            .Append(assignment.AssignedToUserId)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();
        var users = await _uow.Users.FindAsync(user => personIds.Contains(user.Id), ct);
        var people = users.Where(user => !string.IsNullOrWhiteSpace(user.FullName))
            .ToDictionary(user => user.Id, user => user.FullName.Trim());

        var lineDtos = lines.Select(line =>
        {
            harvestLinesByAssignmentLine.TryGetValue(
                line.Id,
                out var harvestLine);

            return new HarvestAssignmentLineDetailDto(
                line.Id,
                line.CrabId,
                line.CrabCode,
                line.BoxId,
                line.BoxCode,
                line.Status.ToString(),
                line.CheckedAt,
                line.CheckedByUserId,
                line.EligibilityReason,
                line.HarvestedAt,
                line.Notes,
                harvestLine?.Id,
                harvestLine?.WeightGram,
                harvestLine?.Grade,
                line.Outcome,
                line.HarvestWeightGram,
                line.HarvestGrade,
                line.HarvestIsSoftshell,
                line.HarvestConditionLabel,
                line.HarvestNotes,
                line.HarvestCarapaceLengthMm,
                line.HarvestCarapaceWidthMm,
                line.PendingHarvestedAt,
                JsonStringList.Parse(line.HarvestPhotoUrlsJson),
                line.PendingMoltConfirmed,
                line.PendingCondition?.ToString(),
                line.PendingMoltingStage,
                people.GetValueOrDefault(line.CheckedByUserId.GetValueOrDefault()));
        }).ToList();

        var voucherDtos = vouchers
            .OrderBy(x => x.HarvestDate)
            .Select(voucher => new HarvestAssignmentVoucherDto(
                voucher.Id,
                voucher.VoucherCode,
                voucher.Status.ToString(),
                voucher.HarvestDate,
                voucher.TotalQuantity,
                voucher.TotalWeightKg))
            .ToList();

        var response = new HarvestAssignmentDetailDto(
            assignment.Id,
            assignment.AssignmentCode,
            assignment.FarmingAreaId,
            assignment.AssignedByUserId,
            assignment.AssignedToUserId,
            assignment.Status.ToString(),
            assignment.CreatedAt,
            assignment.StartedAt,
            assignment.CompletedAt,
            assignment.Notes,
            lineDtos,
            voucherDtos,
            assignment.SubmittedAt, assignment.SubmissionNotes, assignment.ReviewedAt,
            assignment.ReviewedByUserId, assignment.ReviewNotes,
            audit.Select(entry => entry with
            {
                ActorName = people.GetValueOrDefault(entry.ActorId) ?? entry.ActorName
            }).ToList(),
            AssignedByName: people.GetValueOrDefault(assignment.AssignedByUserId),
            AssignedToName: people.GetValueOrDefault(assignment.AssignedToUserId),
            AssignedToRole: users.FirstOrDefault(user => user.Id == assignment.AssignedToUserId)
                ?.Role.ToString());

        return ApiResponse<HarvestAssignmentDetailDto>.Ok(response);
    }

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
                await ValidateStaffHarvestPhotosAsync(line, null, completing: true, ct);
        //Gán cua vào lot cấp đông nếu có cua được thu hoạch
        FrozenLot? openLot = null;
        var createdCrabItems = new List<FrozenCrabItem>();

        if (harvestedLines.Count > 0)
        {
            // Lô quá hạn phải ngừng nhận cua ngay cả khi worker chưa đổi trạng thái.
            var businessDate = FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow);
            var openLots = (await _uow.FrozenLots.FindAsync(
                x => x.FarmingAreaId == assignment.FarmingAreaId
                     && x.IsOpenForInbound
                     && x.Status == FrozenLotStatus.Available
                     && x.ExpiryDate >= businessDate,
                ct)).ToList();

            if (openLots.Count == 0)
                throw AppException.Conflict(
                    "Khu chưa có lô cấp đông còn hạn đang mở. Vui lòng liên hệ Manager tạo lô.");

            if (openLots.Count != 1)
                throw AppException.Conflict(
                    "Dữ liệu Frozen Lot không hợp lệ: khu phải có đúng một lot đang mở.");

            openLot = openLots[0];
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
                    FrozenDate = openLot.FrozenDate,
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
                crab.MoltingStartedAt = null;
                crab.MoltedAt = line.CheckedAt ?? now;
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

        assignment.Status = HarvestAssignmentStatus.Completed;
        assignment.CompletedAt = now;
        foreach (var line in lines)
            _uow.HarvestAssignmentLines.Update(line);

        _uow.HarvestAssignments.Update(assignment);
        await SaveCompletedAssignmentAsync(voucher, ct);
        // Gửi thông báo cho Manager nhiệm vụ đã hoàn tất.
        // Chỉ gửi thông báo hoàn tất cho Manager đã giao nhiệm vụ.
        await _notifications.NotifyAsync(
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
        await _notifications.NotifyAsync(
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
        await _notifications.NotifyAsync(
    NotificationTypeCodes.AssignmentChanged,
    $"Assignment {assignment.AssignmentCode} đã được giao lại cho nhân viên khác.",
    areaId: assignment.FarmingAreaId,
    tokens: new Dictionary<string, string?> { ["targetType"] = "harvest_assignment", ["targetId"] = assignment.Id.ToString() },
    ct: ct,
    recipientUserIds: [previous]);

        await _notifications.NotifyAsync(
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
        await _notifications.NotifyAsync(NotificationTypeCodes.AssignmentChanged,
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
        if (line.HarvestAssignmentId != assignment.Id || !IsActiveLine(line))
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

    public async Task<ApiResponse<IEnumerable<HarvestAssignmentStaffDto>>>
    GetStaffForAreaAsync(
        Guid farmingAreaId,
        CancellationToken ct = default)
    {
        if (farmingAreaId == Guid.Empty)
            throw AppException.BadRequest("Cần chọn khu nuôi.");

        var manager = await _areas.CurrentUserAsync(ct)
            ?? throw AppException.Unauthorized("Không xác định được Manager.");

        if (manager.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ Farm Manager được xem nhân viên trong khu.");

        // Chỉ cho phép truy vấn các khu được gán cho Manager hiện tại.
        await _areas.EnsureAsync(farmingAreaId, manage: false, ct);

        var staffIds = (await _uow.FarmStaffAssignments.FindAsync(
                x => x.ManagerUserId == manager.Id
                    && x.FarmingAreaId == farmingAreaId,
                ct))
            .Select(x => x.StaffUserId)
            .Distinct()
            .ToList();

        if (staffIds.Count == 0)
        {
            return ApiResponse<IEnumerable<HarvestAssignmentStaffDto>>.Ok(
                Array.Empty<HarvestAssignmentStaffDto>());
        }

        var staff = await _uow.Users.FindAsync(
            x => staffIds.Contains(x.Id)
                && x.Role == UserRole.FarmStaff
                && x.IsActive,
            ct);

        var result = staff
            .OrderBy(x => x.FullName)
            .Select(x => new HarvestAssignmentStaffDto(
                x.Id,
                x.FullName,
                x.UserCode))
            .ToList();

        return ApiResponse<IEnumerable<HarvestAssignmentStaffDto>>.Ok(result);
    }
    // Danh sách cua được AI gợi ý thu hoạch, chưa có trong bất kỳ Assignment nào đang mở, statusCrab = Alive
    public async Task<ApiResponse<IEnumerable<AiHarvestCandidateDto>>> GetAiCandidatesAsync(
    Guid farmingAreaId,
    Guid? boxId = null,
    int take = 100,
    CancellationToken ct = default)
    {
        if (farmingAreaId == Guid.Empty)
            throw AppException.BadRequest("Cần chọn khu nuôi.");

        var caller = await _areas.CurrentUserAsync(ct)
            ?? throw AppException.Unauthorized();

        if (caller.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ Farm Manager được xem ứng viên thu hoạch.");

        await _areas.EnsureAsync(farmingAreaId, manage: false, ct);

        if (boxId == Guid.Empty)
            throw AppException.BadRequest("BoxId không hợp lệ.");

        if (boxId is Guid requestedBoxId)
        {
            var requestedBox = await _uow.Boxes.GetByIdAsync(requestedBoxId, ct)
                ?? throw AppException.NotFound("Box");

            var requestedRow = await _uow.FarmingRows.GetByIdAsync(
                requestedBox.FarmingRowId, ct)
                ?? throw AppException.NotFound("Farming row");

            if (requestedRow.FarmingAreaId != farmingAreaId)
                throw AppException.BadRequest("Box không thuộc khu được chọn.");
        }

        take = Math.Clamp(take, 1, 200);

        var completedDetections = (await _uow.AiDetections.FindAsync(
                detection => detection.FarmingAreaId == farmingAreaId
                    && detection.Status == "completed"
                    && (detection.CrabId != null
                        || (detection.BoxId != null
                            && (boxId == null || detection.BoxId == boxId))),
                ct))
            .Where(detection =>
                detection.InferenceJobId.HasValue
                || !string.Equals(
                    detection.ModelVersion,
                    "crabsense-heuristic-v1",
                    StringComparison.OrdinalIgnoreCase))
            .ToList();

        var latestDetections = completedDetections
            .Where(detection => detection.CrabId.HasValue)
            .GroupBy(detection => detection.CrabId!.Value)
            .Select(group => group
                .OrderByDescending(detection => detection.DetectedAt)
                .ThenByDescending(detection => detection.CreatedAt)
                .First())
            // Chọn detection mới nhất trước khi loại no_detection, để một phát hiện
            // no_detection mới không làm cua tiếp tục xuất hiện từ kết quả cũ hơn.
            .Where(detection => !string.Equals(
                detection.DetectionType,
                "no_detection",
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        var latestBoxDetections = completedDetections
            .Where(detection =>
                detection.BoxId.HasValue
                && (boxId == null || detection.BoxId == boxId))
            .GroupBy(detection => detection.BoxId!.Value)
            .Select(group => group
                .OrderByDescending(detection => detection.DetectedAt)
                .ThenByDescending(detection => detection.CreatedAt)
                .First())
            .Where(detection => string.Equals(
                detection.DetectionType,
                "molt",
                StringComparison.OrdinalIgnoreCase))
            .ToDictionary(detection => detection.BoxId!.Value);

        if (latestDetections.Count == 0 && latestBoxDetections.Count == 0)
        {
            return ApiResponse<IEnumerable<AiHarvestCandidateDto>>.Ok(
                Array.Empty<AiHarvestCandidateDto>());
        }

        var crabIds = latestDetections
            .Select(detection => detection.CrabId!.Value)
            .Distinct()
            .ToList();

        var boxIds = latestBoxDetections.Keys.ToList();
        var crabs = (await _uow.Crabs.FindAsync(
                crab => (crabIds.Contains(crab.Id)
                        || (crab.BoxId != null && boxIds.Contains(crab.BoxId.Value)))
                    && crab.Status == CrabStatus.Alive // Chỉ chọn cua còn sống
                    && crab.BoxId != null,
                ct))
            .Where(crab => boxId == null || crab.BoxId == boxId)
            .ToList();

        if (crabs.Count == 0)
        {
            return ApiResponse<IEnumerable<AiHarvestCandidateDto>>.Ok(
                Array.Empty<AiHarvestCandidateDto>());
        }

        var candidateCrabIds = crabs.Select(crab => crab.Id).ToList();
        var openLines = await _uow.HarvestAssignmentLines.FindAsync(
            line => candidateCrabIds.Contains(line.CrabId)
                && (line.Status == HarvestAssignmentLineStatus.Assigned
                    || line.Status == HarvestAssignmentLineStatus.Eligible
                    || line.Status == HarvestAssignmentLineStatus.InProgress),
            ct);

        var assignedCrabIds = openLines
            .Select(line => line.CrabId)
            .ToHashSet();

        crabs = crabs
            .Where(crab => !assignedCrabIds.Contains(crab.Id))
            .ToList();

        if (crabs.Count == 0)
        {
            return ApiResponse<IEnumerable<AiHarvestCandidateDto>>.Ok(
                Array.Empty<AiHarvestCandidateDto>());
        }

        var currentBoxIds = crabs
            .Where(crab => crab.BoxId.HasValue)
            .Select(crab => crab.BoxId!.Value)
            .Distinct()
            .ToList();

        var boxes = (await _uow.Boxes.FindAsync(
                box => currentBoxIds.Contains(box.Id),
                ct))
            .ToDictionary(box => box.Id);

        var rowIds = boxes.Values
            .Select(box => box.FarmingRowId)
            .Distinct()
            .ToList();

        var rows = (await _uow.FarmingRows.FindAsync(
                row => rowIds.Contains(row.Id)
                    && row.FarmingAreaId == farmingAreaId,
                ct))
            .ToDictionary(row => row.Id);

        var detectionByCrab = latestDetections
            .ToDictionary(detection => detection.CrabId!.Value);
        var currentBoxSources = currentBoxIds.Select(id => id.ToString("D")).ToList();
        var closedMoltBoxes = (await _uow.Alerts.FindAsync(
                alert => alert.IncidentType == "crab_molting"
                    && alert.SourceType == "Box"
                    && alert.SourceId != null
                    && currentBoxSources.Contains(alert.SourceId),
                ct))
            .GroupBy(alert => alert.SourceId!)
            .Where(group => group.All(alert =>
                alert.Status is not (AlertStatus.Active or AlertStatus.Acknowledged or AlertStatus.InProgress)))
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        var result = crabs
            .Where(crab =>
                crab.BoxId.HasValue
                && boxes.TryGetValue(crab.BoxId.Value, out var currentBox)
                && rows.ContainsKey(currentBox.FarmingRowId)
                && (detectionByCrab.ContainsKey(crab.Id)
                    || latestBoxDetections.ContainsKey(currentBox.Id)))
            .Select(crab =>
            {
                var currentBox = boxes[crab.BoxId!.Value];
                var hasCrabDetection = detectionByCrab.TryGetValue(
                    crab.Id,
                    out var crabDetection);
                var detection =
                    crabDetection ?? latestBoxDetections[currentBox.Id];

                return new AiHarvestCandidateDto(
                    crab.Id,
                    crab.Code,
                    crab.Tag,
                    currentBox.Id,
                    currentBox.Code,
                    crab.WeightGram,
                    CrabConditions.ToApi(crab.Condition),
                    crab.MoltingStage,
                    detection.Id,
                    detection.DetectionType,
                    detection.Confidence,
                    detection.DetectedAt,
                    detection.ModelVersion,
                    detection.MediaId,
                    detection.MediaId is Guid mediaId
                        ? $"/api/media/{mediaId}/content"
                        : null,
                    detection.ResultJson,
                    IsBoxLevelMoltingDetection: !hasCrabDetection);
            })
            .Where(candidate => !string.Equals(candidate.DetectionType, "molt", StringComparison.OrdinalIgnoreCase)
                || !closedMoltBoxes.Contains(candidate.BoxId.ToString("D")))
            .OrderByDescending(candidate => candidate.DetectedAt)
            .Take(take)
            .ToList();

        return ApiResponse<IEnumerable<AiHarvestCandidateDto>>.Ok(result);
    }
    private static string? NormalizeNullable(string? value)
    => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static CrabCondition ParseCurrentCondition(string value)
    {
        if (!Enum.TryParse<CrabCondition>(value.Trim(), ignoreCase: true, out var condition)
            || !Enum.IsDefined(condition))
            throw AppException.BadRequest("CurrentCondition không hợp lệ.");

        return condition;
    }

    private static string? NormalizeCurrentMoltingStage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var stage = value.Trim().ToLowerInvariant()
            .Replace("_", "-", StringComparison.Ordinal)
            .Replace(" ", "-", StringComparison.Ordinal);
        return stage switch
        {
            "hard-shell" or "hardshell" => "hard-shell",
            "pre-molt" or "premolt" or "pre" => "pre-molt",
            "molting" or "molt" => "molting",
            "softshell" or "soft-shell" or "soft" => "softshell",
            "post-molt" or "postmolt" or "post" => "post-molt",
            _ => throw AppException.BadRequest("CurrentMoltingStage không hợp lệ.")
        };
    }

    private static string? MoltingStageForCondition(CrabCondition condition)
        => condition switch
        {
            CrabCondition.Normal => "hard-shell",
            CrabCondition.Premolt => "pre-molt",
            CrabCondition.Molting => "molting",
            CrabCondition.Softshell => "softshell",
            _ => null
        };

    private static decimal CalculateTotalWeightKg(
        IEnumerable<HarvestLine> lines)
        => decimal.Round(
            lines.Sum(line => line.WeightGram) / 1000m,
            3,
            MidpointRounding.AwayFromZero);

    private async Task<string> ResolveUserNameAsync(CancellationToken ct)
    {
        var user = await _uow.Users.GetByIdAsync(_currentUser.UserId, ct);
        return string.IsNullOrWhiteSpace(user?.FullName)
            ? "Owner"
            : user.FullName.Trim();
    }
    private static void EnsureAssignmentLocation(HarvestAssignmentLine line, Crab crab)
    {
        if (crab.BoxId is null || crab.BoxId != line.BoxId)
            throw AppException.Conflict($"Cua {line.CrabCode} đã đổi vị trí so với nhiệm vụ; cần đối soát trước khi tiếp tục.");
    }

    private static void EnsureHarvestTime(Crab crab, DateTime at, DateTime now)
    {
        if (at < crab.StockedAt || at > now.AddMinutes(5))
            throw AppException.BadRequest($"Thời điểm thu hoạch của cua {crab.Code} phải sau khi thả và không ở tương lai.");
    }

    private async Task ApplyMoltConfirmationAsync(
    HarvestAssignment assignment,
    HarvestAssignmentLine line,
    DateTime now,
    CancellationToken ct)
    {
        if (!line.PendingMoltConfirmed)
            return;

        var crab = await _uow.Crabs.GetByIdAsync(line.CrabId, ct)
            ?? throw AppException.Conflict($"Không tìm thấy cua {line.CrabCode}.");

        var deathRecordedForOutcome = line.Outcome == HarvestAssignmentOutcome.Died
            && crab.Status == CrabStatus.Dead;
        if (crab.Status is not (CrabStatus.Alive or CrabStatus.Molting)
            && !deathRecordedForOutcome)
        {
            throw AppException.Conflict(
                $"Cua {line.CrabCode} không còn ở trạng thái hợp lệ để xác nhận lột.");
        }

        var confirmedAt = line.CheckedAt ?? now;
        if (confirmedAt < crab.StockedAt)
        {
            throw AppException.Conflict(
                $"Thời điểm xác nhận lột của cua {line.CrabCode} không hợp lệ.");
        }

        if (crab.MoltedAt.HasValue && confirmedAt < crab.MoltedAt.Value)
        {
            throw AppException.Conflict(
                $"Thời điểm xác nhận lột của cua {line.CrabCode} cũ hơn lần lột trước.");
        }

        var mortalityRecord = deathRecordedForOutcome
            ? await _uow.CrabMortalityRecords.FirstOrDefaultAsync(
                record => record.CrabId == crab.Id,
                ct)
            : null;
        if (deathRecordedForOutcome && mortalityRecord is null)
            throw AppException.Conflict(
                $"Không tìm thấy bản ghi tử vong của cua {line.CrabCode}.");

        var oldStatus = crab.Status;
        var oldCondition = crab.Condition;

        var record = new MoltingRecord
        {
            CrabId = crab.Id,
            BoxId = mortalityRecord?.BoxId ?? crab.BoxId ?? line.BoxId,
            MoltTime = confirmedAt,
            WeightAfterGram = line.HarvestWeightGram,
            ShellWidthAfterMm = line.HarvestCarapaceWidthMm,
            ShellLengthAfterMm = line.HarvestCarapaceLengthMm,
            Result = "success",
            Source = deathRecordedForOutcome
                ? "mortality-observation"
                : "harvest-assignment",
            Notes = deathRecordedForOutcome
                ? $"Staff observed molt signs at {confirmedAt:O} while recording mortality. {line.Notes ?? assignment.AssignmentCode}"
                : line.Notes ?? assignment.AssignmentCode,
            PhotoUrlsJson = line.HarvestPhotoUrlsJson
        };

        await _uow.MoltingRecords.AddAsync(record, ct);

        crab.MoltedAt = confirmedAt;
        crab.MoltingStartedAt = null;
        _uow.Crabs.Update(crab);

        if (oldStatus != crab.Status || oldCondition != crab.Condition)
        {
            await _uow.CrabStatusHistories.AddAsync(
                new CrabStatusHistory
                {
                    CrabId = crab.Id,
                    OldStatus = oldStatus,
                    NewStatus = crab.Status,
                    OldCondition = oldCondition,
                    NewCondition = crab.Condition,
                    ChangedAt = confirmedAt,
                    Source = "harvest-assignment",
                    Reason = assignment.AssignmentCode,
                    ChangedByUserId = line.CheckedByUserId ?? assignment.AssignedToUserId
                },
                ct);
        }
    }
}
