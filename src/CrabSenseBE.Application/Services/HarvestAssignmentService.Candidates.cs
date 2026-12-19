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
        var reviewNow = DateTime.UtcNow;
        var stocked = crabs.Where(c => c.BoxId.HasValue).GroupBy(c => c.BoxId!.Value.ToString("D"))
            .ToDictionary(g => g.Key, g => g.Max(c => c.StockedAt));
        var deadlinesByBox = (await _uow.Alerts.FindAsync(
                alert => alert.IncidentType == "crab_molting"
                    && alert.SourceType == "Box"
                    && alert.SourceId != null
                    && currentBoxSources.Contains(alert.SourceId)
                    // Legacy alerts can omit the area. The box ID and its current row
                    // are independently checked against the authorized area.
                    && (alert.FarmingAreaId == null || alert.FarmingAreaId == farmingAreaId),
                ct))
            .GroupBy(alert => alert.SourceId!)
            .ToDictionary(group => group.Key,
                group => AiMoltingCycle.ActiveDeadline(group, reviewNow, stocked.GetValueOrDefault(group.Key)), StringComparer.Ordinal);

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
                    IsBoxLevelMoltingDetection: !hasCrabDetection,
                    MoltingReviewExpiresAt: string.Equals(detection.DetectionType, "molt", StringComparison.OrdinalIgnoreCase)
                        && (detection.BoxId == null || detection.BoxId == currentBox.Id)
                        ? deadlinesByBox.GetValueOrDefault(currentBox.Id.ToString("D"))
                        : null);
            })
            .Where(candidate => !string.Equals(candidate.DetectionType, "molt", StringComparison.OrdinalIgnoreCase)
                || candidate.Condition is "molting" or "softshell"
                || !deadlinesByBox.TryGetValue(candidate.BoxId.ToString("D"), out var deadline)
                || deadline.HasValue)
            .OrderByDescending(candidate => candidate.DetectedAt)
            .Take(take)
            .ToList();

        return ApiResponse<IEnumerable<AiHarvestCandidateDto>>.Ok(result);
    }

    public async Task<ApiResponse<IEnumerable<MoltingAiHistoryDto>>> GetMoltingHistoryAsync(
        Guid farmingAreaId,
        DateOnly? from,
        DateOnly? to,
        string? outcome,
        string? search,
        CancellationToken ct = default)
    {
        if (farmingAreaId == Guid.Empty)
            throw AppException.BadRequest("Cần chọn khu nuôi.");
        await _areas.EnsureReadAsync(farmingAreaId, ct);

        var zone = TimeZoneInfo.TryFindSystemTimeZoneById("Asia/Ho_Chi_Minh", out var found)
            ? found
            : TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
        var startDay = from ?? today.AddDays(-29);
        var endDay = to ?? today;
        if (endDay < startDay)
            throw AppException.BadRequest("Ngày kết thúc phải sau ngày bắt đầu.");
        var start = TimeZoneInfo.ConvertTimeToUtc(startDay.ToDateTime(TimeOnly.MinValue), zone);
        var end = TimeZoneInfo.ConvertTimeToUtc(endDay.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);

        var detections = (await _uow.AiDetections.FindAsync(
                detection => detection.FarmingAreaId == farmingAreaId
                    && detection.Status == "completed"
                    && detection.ModelVersion != "heuristic-box-state"
                    && detection.DetectedAt >= start
                    && detection.DetectedAt < end,
                ct))
            .OrderByDescending(detection => detection.DetectedAt)
            .Take(200)
            .ToList();
        if (detections.Count == 0)
            return ApiResponse<IEnumerable<MoltingAiHistoryDto>>.Ok(Array.Empty<MoltingAiHistoryDto>());

        var boxIds = detections.Where(d => d.BoxId.HasValue).Select(d => d.BoxId!.Value).Distinct().ToList();
        var boxSources = boxIds.Select(id => id.ToString("D")).ToList();
        var alerts = boxSources.Count == 0
            ? []
            : (await _uow.Alerts.FindAsync(
                alert => alert.IncidentType == "crab_molting"
                    && alert.SourceType == "Box"
                    && alert.SourceId != null
                    && boxSources.Contains(alert.SourceId),
                ct)).ToList();
        var crabIds = detections.Where(d => d.CrabId.HasValue).Select(d => d.CrabId!.Value).Distinct().ToList();
        var crabs = crabIds.Count == 0
            ? new Dictionary<Guid, Crab>()
            : (await _uow.Crabs.FindAsync(crab => crabIds.Contains(crab.Id), ct)).ToDictionary(crab => crab.Id);
        var boxes = boxIds.Count == 0
            ? new Dictionary<Guid, Box>()
            : (await _uow.Boxes.FindAsync(box => boxIds.Contains(box.Id), ct)).ToDictionary(box => box.Id);
        var histories = crabIds.Count == 0
            ? []
            : (await _uow.CrabStatusHistories.FindAsync(
                history => crabIds.Contains(history.CrabId) && history.Source == "manual",
                ct)).ToList();

        var now = DateTime.UtcNow;
        var needle = search?.Trim();
        var wanted = outcome?.Trim().ToLowerInvariant();
        var rows = new List<MoltingAiHistoryDto>();
        foreach (var detection in detections)
        {
            Alert? alert = null;
            if (detection.BoxId is Guid boxId)
            {
                alert = alerts
                    .Where(item => string.Equals(item.SourceId, boxId.ToString("D"), StringComparison.OrdinalIgnoreCase)
                        && (item.CreatedAt - detection.DetectedAt).Duration() <= TimeSpan.FromMinutes(10))
                    .OrderBy(item => (item.CreatedAt - detection.DetectedAt).Duration())
                    .FirstOrDefault();
            }

            var (code, label, reviewedAt) = DescribeMoltingOutcome(alert, detection.CrabId, histories, now);
            if (wanted is { Length: > 0 } && code != wanted)
                continue;

            crabs.TryGetValue(detection.CrabId ?? Guid.Empty, out var crab);
            boxes.TryGetValue(detection.BoxId ?? Guid.Empty, out var box);
            if (!string.IsNullOrWhiteSpace(needle)
                && !(crab?.Code.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)
                && !(box?.Code.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false))
                continue;

            rows.Add(new MoltingAiHistoryDto(
                detection.Id,
                alert?.Id,
                detection.CrabId,
                crab?.Code,
                detection.BoxId,
                box?.Code,
                detection.DetectionType,
                detection.Confidence,
                detection.DetectedAt,
                code,
                label,
                reviewedAt,
                $"/api/ai/detections/{detection.Id}/image"));
        }

        return ApiResponse<IEnumerable<MoltingAiHistoryDto>>.Ok(rows);
    }

    private static (string Code, string Label, DateTime? ReviewedAt) DescribeMoltingOutcome(
        Alert? alert,
        Guid? crabId,
        IReadOnlyList<CrabStatusHistory> histories,
        DateTime now)
    {
        if (alert is null)
            return ("recorded", "Không tạo cảnh báo", null);
        if (alert.Status is AlertStatus.Active or AlertStatus.Acknowledged or AlertStatus.InProgress)
        {
            return alert.CreatedAt <= now - AiMoltingCycle.Window
                ? ("expired", "Hết 3 giờ, giữ nguyên", alert.CreatedAt + AiMoltingCycle.Window)
                : ("pending", "Chờ xác nhận", null);
        }

        if (alert.ResolutionReason == "AI false positive")
            return ("rejected", "Báo sai", alert.ResolvedAt);
        if (alert.ResolutionReason == "Molting confirmation window expired")
            return ("expired", "Hết 3 giờ, giữ nguyên", alert.ResolvedAt);
        if (alert.ResolutionReason == "Molt confirmed" && crabId is Guid confirmedCrabId && alert.ResolvedAt is DateTime resolvedAt)
        {
            var history = histories
                .Where(item => item.CrabId == confirmedCrabId
                    && (item.ChangedAt - resolvedAt).Duration() <= TimeSpan.FromMinutes(2))
                .OrderBy(item => (item.ChangedAt - resolvedAt).Duration())
                .FirstOrDefault();
            return history?.NewCondition == CrabCondition.Softshell
                ? ("softshell", "Cua lột mềm", resolvedAt)
                : ("molting", "Đang lột", resolvedAt);
        }

        return ("recorded", alert.ResolutionReason ?? "Đã đóng", alert.ResolvedAt);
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
