using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

public sealed partial class HarvestAssignmentService : IHarvestAssignmentService
{
    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly FarmAreaScope _areas;
    private readonly HarvestRecorder _harvestRecorder;
    private readonly HarvestWeightReviewService _weightReviews;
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
        ILogger<HarvestAssignmentService>? logger = null,
        TimeProvider? timeProvider = null)
    {
        _uow = uow;
        _currentUser = currentUser;
        _harvestRecorder = harvestRecorder;
        _weightReviews = new HarvestWeightReviewService(uow, currentUser);
        _areas = new FarmAreaScope(uow, currentUser);
        _notifications = notifications;
        _sizeConfiguration = sizeConfiguration;
        _mediaStorage = mediaStorage;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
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

        // Dùng cùng điều kiện lô nhận cua với bước hoàn tất nhiệm vụ.
        await HarvestPolicy.OpenLotAsync(_uow, request.FarmingAreaId, ct);

        var assignment = new HarvestAssignment
        {
            // Mã ngắn hơn giới hạn 40 ký tự trong mapping.
            AssignmentCode = $"HA-{Guid.NewGuid():N}".ToUpperInvariant(),
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime,
            FarmingAreaId = request.FarmingAreaId,
            AssignedByUserId = manager.Id,
            AssignedToUserId = assigneeId,
            Status = HarvestAssignmentStatus.Assigned,
            Notes = NormalizeNullable(request.RearingLimit
                ? $"Đến hạn 45 ngày. {request.Notes}".Trim()
                : request.Notes)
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

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            DateTime? deadline = null;
            if (request.RearingLimit)
            {
                // Tuổi nuôi được kiểm tra lại trên server, độc lập với cảnh báo AI.
                if (!HarvestRearingLimit.IsDue(crab.StockedAt, nowUtc))
                    throw AppException.Conflict($"Cua {crab.Code} chưa đủ 45 ngày nuôi.");
                if (request.MoltCrabIds?.Count > 0)
                    throw AppException.BadRequest("Không trộn cua đến hạn nuôi với lựa chọn từ cảnh báo lột.");
                // Luồng 45 ngày dùng chung hạn thu hoạch và nhập kho, tính từ lúc giao việc.
                deadline = assignment.CreatedAt.AddHours(3);
            }
            else
            {
                // Chỉ lấy cảnh báo thuộc lượt nuôi hiện tại, không tin hạn do ứng dụng gửi.
                var source = box.Id.ToString("D");
                var alerts = await _uow.Alerts.FindAsync(x => x.SourceType == "Box" && x.SourceId == source
                    && x.IncidentType == "crab_molting" && (x.FarmingAreaId == null || x.FarmingAreaId == request.FarmingAreaId), ct);
                var currentAlerts = alerts.Where(alert => alert.ReviewCrabId == crab.Id &&
                    alert.CreatedAt >= crab.StockedAt && alert.CreatedAt <= nowUtc &&
                    alert.CreatedAt.Add(AiMoltingCycle.Window) > nowUtc).ToList();
                var fromAi = request.MoltCrabIds?.Contains(crab.Id) == true ||
                    currentAlerts.Any(alert => alert.Status is AlertStatus.Active or
                        AlertStatus.Acknowledged or AlertStatus.InProgress);
                if (fromAi && !currentAlerts.Any(alert => alert.Status == AlertStatus.Resolved &&
                    alert.ResolutionReason == "Molt confirmed" && alert.ResolvedBy.HasValue &&
                    alert.ResolvedAt <= nowUtc))
                    throw AppException.Conflict($"Cua {crab.Code} cần được Manager xác nhận tình trạng trước khi giao nhiệm vụ.");

                deadline = HarvestSchedule.Deadline(alerts, crab, nowUtc);
                if (deadline <= nowUtc && request.MoltCrabIds?.Contains(crab.Id) != true &&
                    crab.Condition is not (CrabCondition.Softshell or CrabCondition.Molting) &&
                    !alerts.Any(x => x.CreatedAt >= crab.StockedAt &&
                        x.Status is AlertStatus.Active or AlertStatus.Acknowledged or AlertStatus.InProgress))
                    deadline = null; // Không áp dụng chu kỳ đã đóng cho thu hoạch thường.
                if (deadline <= nowUtc || (deadline == null && request.MoltCrabIds?.Contains(crab.Id) == true))
                    throw AppException.Conflict($"Box {box.Code} không còn cảnh báo lột hợp lệ.");

            }

            // Lưu snapshot vị trí và mã cua tại thời điểm Manager giao việc.
            assignment.Lines.Add(new HarvestAssignmentLine
            {
                HarvestAssignmentId = assignment.Id,
                CrabId = crab.Id,
                MoltDeadlineUtc = deadline,
                CrabCode = crab.Code,
                BoxId = box.Id,
                BoxCode = box.Code,
                Status = HarvestAssignmentLineStatus.Assigned
            });
        }

        if (!request.SelfPerform)
            await CheckScheduleAsync(assigneeId, assignment.Lines.ToList(), request.ConfirmUrgent, ct);
        if (request.SelfPerform)
            AppendAudit(assignment, "self-assigned", newStaffId: assigneeId);
        // API tạo nhiệm vụ giữ khóa giao dịch Harvest cho tới khi lưu tên.
        assignment.DisplayName = await AllocateAssignmentNameAsync(assignment, ct);
        await _uow.HarvestAssignments.AddAsync(assignment, ct);
        await _uow.SaveChangesAsync(ct);
        // Chỉ thông báo khi giao nhiệm vụ cho Staff.
        if (!request.SelfPerform)
            await _notifications.NotifyAfterSaveAsync(
    NotificationTypeCodes.AssignmentAssigned,
    (assignment.Lines.Any(x => x.MoltDeadlineUtc <= _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(HarvestSchedule.UrgentMinutes))
        ? "Khẩn cấp, còn tối đa 30 phút. " : "") +
    $"Bạn được giao nhiệm vụ “{ReadAssignmentName(assignment)}”, gồm {assignment.Lines.Count} cua cần kiểm tra và xử lý.",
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
            assignment.Lines.Count)
        {
            DisplayName = ReadAssignmentName(assignment)
        };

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
            if (assignmentLine.MoltDeadlineUtc <= DateTime.UtcNow)
                throw AppException.Conflict($"Box {assignmentLine.BoxCode} đã hết hạn thu hoạch.");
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
                if (result.WeightGram is > 10_000)
                    throw AppException.BadRequest("Cân nặng phải lớn hơn 0 và không quá 10.000 g.");
                if (!HarvestRecorder.IsValidCarapaceMeasurement(result.CarapaceLengthMm))
                    throw AppException.BadRequest("Chiều dài mai phải lớn hơn 0 và không quá 1.000 mm.");

                if (!HarvestRecorder.IsValidCarapaceMeasurement(result.CarapaceWidthMm))
                    throw AppException.BadRequest("Chiều rộng mai phải lớn hơn 0 và không quá 1.000 mm.");

                if (!result.HarvestedAt.HasValue)
                    throw AppException.BadRequest("Cần nhập ngày giờ thu hoạch.");

            }

            // Staff phải có 1–3 ảnh minh chứng cho mỗi kết quả.
            var requiresPhotos = staffRequiresPhotos;
            if (requiresPhotos || result.PhotoUrls is not null)
                validatedPhotos[assignmentLine.Id] = await ValidateAssignmentPhotosAsync(
                    assignmentLine, result.PhotoUrls, completing: false, ct, required: requiresPhotos,
                    harvestPhoto: result.Outcome == HarvestAssignmentOutcome.Harvested);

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
            {
                EnsureHarvestTime(crab, result.HarvestedAt!.Value.UtcDateTime, now);
                if (staffRequiresPhotos)
                    await _weightReviews.RequireApprovedAsync(assignment.FarmingAreaId, crab,
                        assignmentLine.Id, assignment.AssignedToUserId, result.WeightGram!.Value, ct);
            }


            if (result.Outcome == HarvestAssignmentOutcome.ContinueRaising
                && HarvestRearingLimit.IsDue(crab.StockedAt, now))
            {
                throw AppException.Conflict(
                    $"Cua {assignmentLine.CrabCode} đã đủ 45 ngày từ ngày thả nuôi; không thể tiếp tục nuôi.");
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

            var previousOutcome = line.Outcome;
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
                if (validatedPhotos.TryGetValue(line.Id, out var evidence))
                    line.HarvestPhotoUrlsJson = JsonStringList.Serialize(evidence);
                else if (previousOutcome != result.Outcome)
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
                if (validatedPhotos.TryGetValue(line.Id, out var evidence))
                    line.HarvestPhotoUrlsJson = JsonStringList.Serialize(evidence);
                else if (previousOutcome != result.Outcome)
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
        CancellationToken ct = default,
        int? page = null,
        int? pageSize = null,
        bool? finished = null,
        string? search = null)
    {
        var pageNumber = page ?? 1;
        var size = pageSize ?? 20;
        if (pageNumber is < 1 or > 100000 || size is < 1 or > 100)
            throw AppException.BadRequest("Trang nhiệm vụ không hợp lệ.");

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
        var isManager = caller.Role == UserRole.FarmManager;
        System.Linq.Expressions.Expression<Func<HarvestAssignment, bool>> scope =
            assignment => allowedAreaIds.Contains(assignment.FarmingAreaId)
                && (isManager || assignment.AssignedToUserId == caller.Id);
        var term = (search ?? string.Empty).Trim().ToLowerInvariant();
        if (term.Length > 100)
            throw AppException.BadRequest("Nội dung tìm nhiệm vụ tối đa 100 ký tự.");

        List<HarvestAssignment> assignments;
        if (page.HasValue || pageSize.HasValue || finished.HasValue || term.Length > 0)
        {
            var query = _uow.HarvestAssignments.Query().AsNoTracking().Where(scope);
            if (term.Length > 0)
                query = query.Where(assignment => assignment.AssignmentCode.ToLower().Contains(term)
                    || (assignment.DisplayName != null && assignment.DisplayName.ToLower().Contains(term)));
            if (finished is bool closed)
                query = query.Where(assignment =>
                    (assignment.Status == HarvestAssignmentStatus.Completed ||
                     assignment.Status == HarvestAssignmentStatus.Expired ||
                     assignment.Status == HarvestAssignmentStatus.PartiallyCompleted ||
                     assignment.Status == HarvestAssignmentStatus.Cancelled) == closed);
            var ordered = query.OrderByDescending(assignment => assignment.CreatedAt)
                .ThenByDescending(assignment => assignment.Id);
            assignments = await (page.HasValue || pageSize.HasValue
                ? ordered.Skip((pageNumber - 1) * size).Take(size)
                : ordered).ToListAsync(ct);
        }
        else
        {
            assignments = (await _uow.HarvestAssignments.FindAsync(scope, ct))
                .OrderByDescending(assignment => assignment.CreatedAt)
                .ThenByDescending(assignment => assignment.Id)
                .ToList();
        }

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
                        || x.Status == HarvestAssignmentLineStatus.Died))
            {
                DisplayName = ReadAssignmentName(assignment)
            };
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

        var detailCrabIds = lines.Select(l => l.CrabId).Distinct().ToArray();
        var detailCrabs = (await _uow.Crabs.FindAsync(c => detailCrabIds.Contains(c.Id), ct))
            .ToDictionary(c => c.Id);
        var detailNow = _timeProvider.GetUtcNow().UtcDateTime;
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
                people.GetValueOrDefault(line.CheckedByUserId.GetValueOrDefault()),
                line.MoltDeadlineUtc, line.ExpiredAtUtc,
                detailCrabs.TryGetValue(line.CrabId, out var detailCrab) &&
                HarvestRearingLimit.IsDue(detailCrab.StockedAt, detailNow));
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

        var crabLabels = new List<HarvestCrabLabelDto>();
        if (assignment.Status == HarvestAssignmentStatus.Completed && vouchers.Count > 0)
        {
            var voucherIds = vouchers.Select(voucher => voucher.Id).ToHashSet();
            var harvestLineIds = harvestLines
                .Where(line => voucherIds.Contains(line.HarvestVoucherId))
                .Select(line => line.Id)
                .ToArray();
            if (harvestLineIds.Length > 0)
            {
                var items = await _uow.FrozenCrabItems.FindAsync(
                    item => harvestLineIds.Contains(item.HarvestLineId), ct);
                crabLabels.AddRange(items.Select(item => new HarvestCrabLabelDto(
                    item.Id, item.CrabId, item.CrabCode, item.BarcodeValue)));
            }
        }

        var farmingArea = await _uow.FarmingAreas.GetByIdAsync(assignment.FarmingAreaId, ct);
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
                ?.Role.ToString())
        {
            DisplayName = ReadAssignmentName(assignment),
            FarmingAreaName = farmingArea?.Name,
            CrabLabels = crabLabels
        };

        return ApiResponse<HarvestAssignmentDetailDto>.Ok(response);
    }
    private static DateTime AssignmentMinute(DateTime time) =>
        time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMinute));

    public static string ReadAssignmentName(HarvestAssignment assignment) =>
        assignment.DisplayName ?? FormatAssignmentName(AssignmentMinute(assignment.CreatedAt), 1);

    private async Task<string> AllocateAssignmentNameAsync(HarvestAssignment assignment, CancellationToken ct)
    {
        var minute = AssignmentMinute(assignment.CreatedAt);
        var prefix = FormatAssignmentName(minute, 1);
        var suffixPrefix = prefix + " #";
        var peers = await _uow.HarvestAssignments.FindAsync(
            x => x.FarmingAreaId == assignment.FarmingAreaId && x.DisplayName != null &&
                (x.DisplayName == prefix || x.DisplayName.StartsWith(suffixPrefix)), ct);
        var lastNumber = 0;
        foreach (var peer in peers)
        {
            if (peer.DisplayName == prefix)
                lastNumber = Math.Max(lastNumber, 1);
            else if (peer.DisplayName is not null && peer.DisplayName.StartsWith(suffixPrefix, StringComparison.Ordinal) &&
                int.TryParse(peer.DisplayName.AsSpan(suffixPrefix.Length), out var number))
                lastNumber = Math.Max(lastNumber, number);
        }

        return FormatAssignmentName(minute, lastNumber + 1);
    }

    private static string FormatAssignmentName(DateTime utcMinute, int number)
    {
        var date = utcMinute.AddHours(7).ToString("dd/MM/yyyy HH:mm",
            System.Globalization.CultureInfo.InvariantCulture);
        return number == 1 ? $"Thu hoạch cua – {date}" : $"Thu hoạch cua – {date} #{number:00}";
    }
}
