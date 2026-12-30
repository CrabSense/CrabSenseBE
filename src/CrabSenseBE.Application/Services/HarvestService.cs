using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

/// <summary>
/// Quản lý phiếu thu hoạch, sản lượng và thống kê cua lột.
/// </summary>
public partial class HarvestService : IHarvestService
{
    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly FarmAreaScope _areas;

    private readonly HarvestRecorder _harvestRecorder;
    private readonly HarvestWeightReviewService _weightReviews;
    private readonly INotificationService? _notifications;
    private readonly HarvestSizeConfiguration? _sizeConfiguration;

    public HarvestService(
        IUnitOfWork uow,
        ICurrentUserService currentUser,
        HarvestRecorder harvestRecorder,
        INotificationService? notifications = null,
        HarvestSizeConfiguration? sizeConfiguration = null)
    {
        _uow = uow;
        _currentUser = currentUser;
        _areas = new FarmAreaScope(uow, currentUser);
        _harvestRecorder = harvestRecorder;
        _weightReviews = new HarvestWeightReviewService(uow, currentUser);
        _notifications = notifications;
        _sizeConfiguration = sizeConfiguration;
    }

    public async Task<ApiResponse<HarvestVoucherDetailDto>> GetByIdAsync(
    Guid id,
    CancellationToken ct = default)
    {
        var voucher = await GetVoucherOrThrowAsync(id, ct);
        await EnsureVoucherAreaAsync(voucher, ct);

        var lines = await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == id,
            ct);
        await EnsureVoucherLinesAreaAsync(voucher, lines, ct);
        var approvedLines = await ActiveApprovedLinesAsync(voucher, ct);

        return ApiResponse<HarvestVoucherDetailDto>.Ok(
            MapVoucherDetail(
                voucher, lines, await AreaNameAsync(voucher.FarmingAreaId, ct), approvedLines));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Query
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<IEnumerable<HarvestVoucherDto>>> GetAllAsync(
        Guid? farmingAreaId = null,
        CancellationToken ct = default, HarvestQuery? query = null)
    {
        var allowedAreas = await _areas.SelectionAsync(farmingAreaId, ct);
        var vouchers = (await _uow.HarvestVouchers.GetAllAsync(ct))
            .Where(voucher => allowedAreas is null
                || (voucher.FarmingAreaId is Guid areaId && allowedAreas.Contains(areaId)))
            .OrderByDescending(voucher => voucher.HarvestDate)
            .ThenByDescending(voucher => voucher.CreatedAt)
            .ToList();

        var voucherIds = vouchers
            .Select(voucher => voucher.Id)
            .ToList();

        var lines = voucherIds.Count == 0
            ? new List<HarvestLine>()
            : (
                await _uow.HarvestLines.FindAsync(
                    line => voucherIds.Contains(line.HarvestVoucherId),
                    ct))
                .ToList();

        var linesByVoucher = lines
            .GroupBy(line => line.HarvestVoucherId)
            .ToDictionary(
                group => group.Key,
                group => group.ToList());
        if (query is { } q)
        {
            if (q.Page < 1 || q.Limit is < 1 or > 250 || q.StartDate >= q.EndDate ||
                (q.Page > 1 && q.Limit is null) || (long)(q.Page - 1) * q.Limit > int.MaxValue)
                throw AppException.BadRequest("Khoảng ngày hoặc phân trang không hợp lệ.");
            var grade = q.QualityGrade?.Trim().ToUpperInvariant().Replace("GRADE_", "");
            var filtered = vouchers.Where(v =>
                (!q.StartDate.HasValue || v.HarvestDate >= NormalizeUtc(q.StartDate.Value)) &&
                (!q.EndDate.HasValue || v.HarvestDate < NormalizeUtc(q.EndDate.Value)) &&
                ((q.BoxId == null && string.IsNullOrEmpty(grade)) ||
                 (linesByVoucher.GetValueOrDefault(v.Id) ?? []).Any(l =>
                    (!q.BoxId.HasValue || l.BoxId == q.BoxId) &&
                    (string.IsNullOrEmpty(grade) || string.Equals(l.Grade, grade, StringComparison.OrdinalIgnoreCase)))));
            vouchers = (q.Limit is int limit ? filtered.Skip((q.Page - 1) * limit).Take(limit) : filtered).ToList();
        }
        foreach (var voucher in vouchers)
        {
            var voucherLines = linesByVoucher.GetValueOrDefault(voucher.Id) ?? [];
            await EnsureVoucherLinesAreaAsync(voucher, voucherLines, ct);
        }

        var areaNames = await LoadAreaNamesAsync(
            vouchers.Select(v => v.FarmingAreaId),
            ct);
        var inboundDeadlines = await FrozenInboundDeadline.AssignmentDeadlinesAsync(
            _uow, vouchers.SelectMany(voucher => linesByVoucher.GetValueOrDefault(voucher.Id) ?? []), ct);

        var result = vouchers
            .Select(voucher =>
            {
                var voucherLines = linesByVoucher.TryGetValue(
                    voucher.Id,
                    out var foundLines)
                        ? foundLines
                        : Enumerable.Empty<HarvestLine>();

                return MapVoucher(
                    voucher,
                    voucherLines,
                    areaNames.GetValueOrDefault(voucher.FarmingAreaId ?? Guid.Empty))
                    with
                    {
                        InboundDeadlineUtc = voucher.Status == HarvestStatus.Completed
                            ? FrozenInboundDeadline.Calculate(voucher, voucherLines, inboundDeadlines)
                            : null
                    };
            })
            .ToList();

        return ApiResponse<IEnumerable<HarvestVoucherDto>>.Ok(result);
    }

    public async Task<ApiResponse<HarvestOverviewDto>> GetOverviewAsync(
        Guid? farmingAreaId = null,
        CancellationToken ct = default)
    {
        var allowedAreas = await _areas.SelectionAsync(farmingAreaId, ct);
        var boxIdsInArea = await BoxIdsInAreasAsync(allowedAreas, ct);
        var crabs = (await _uow.Crabs.GetAllAsync(ct)).ToList();
        bool InArea(Crab c) =>
            boxIdsInArea is null
            || (c.BoxId is Guid bid && boxIdsInArea.Contains(bid));

        var harvestableCrabs = crabs
            .Where(c =>
                (c.Status is CrabStatus.Alive or CrabStatus.Molting or CrabStatus.Quarantined)
                && InArea(c))
            .ToList();
        var harvestable = harvestableCrabs.Count;
        var softshellWaiting = harvestableCrabs.Count(c =>
            c.Condition is CrabCondition.Softshell or CrabCondition.Molting
            || c.Status == CrabStatus.Molting
            || c.MoltingStage.Contains("soft", StringComparison.OrdinalIgnoreCase)
            || c.MoltingStage.Contains("lột", StringComparison.OrdinalIgnoreCase));

        var today = DateTime.UtcNow.Date;
        var tomorrow = today.AddDays(1);
        var areaVouchers = (await _uow.HarvestVouchers.GetAllAsync(ct))
            .Where(v => allowedAreas is null
                || (v.FarmingAreaId is Guid areaId && allowedAreas.Contains(areaId)))
            .ToList();
        var todayCompleted = areaVouchers
            .Where(v =>
                v.Status == HarvestStatus.Completed
                && v.HarvestDate >= today
                && v.HarvestDate < tomorrow)
            .ToList();
        var harvestedToday = todayCompleted.Sum(v => v.TotalQuantity);
        var todayWeightKg = decimal.Round(
            todayCompleted.Sum(v => v.TotalWeightKg),
            3);

        var completedIds = areaVouchers
            .Where(v => v.Status == HarvestStatus.Completed)
            .Select(v => v.Id)
            .ToHashSet();
        var harvestedCrabIds = completedIds.Count == 0
            ? new HashSet<Guid>()
            : (await _uow.HarvestLines.FindAsync(
                    l => l.CrabId != null && completedIds.Contains(l.HarvestVoucherId),
                    ct))
                .Select(l => l.CrabId!.Value)
                .ToHashSet();
        var waitingCrabs = crabs
            .Where(c => c.Status == CrabStatus.Harvested
                && (boxIdsInArea is null || harvestedCrabIds.Contains(c.Id)))
            .ToList();

        return ApiResponse<HarvestOverviewDto>.Ok(new HarvestOverviewDto(
            harvestable,
            harvestedToday,
            waitingCrabs.Count,
            todayWeightKg,
            softshellWaiting));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Create
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<HarvestVoucherDetailDto>> CreateAsync(
        CreateHarvestVoucherRequest request,
        CancellationToken ct = default)
    {
        var requestLines = request.Lines?.ToList() ?? [];
        var harvestAt = NormalizeUtc(request.HarvestDate);

        if (harvestAt > DateTime.UtcNow.AddMinutes(5))
            throw AppException.BadRequest("Không thể sử dụng ngày thu hoạch trong tương lai.");

        if (request.HarvestDate == default)
        {
            throw AppException.BadRequest(
                "HarvestDate is required.");
        }


        var suppliedCrabIds = requestLines
            .Where(line => line.CrabId.HasValue)
            .Select(line => line.CrabId!.Value)
            .ToList();

        if (request.FarmingAreaId is null
            && suppliedCrabIds.Count == 0)
        {
            throw AppException.BadRequest(
                "FarmingAreaId là bắt buộc.");
        }

        if (requestLines.Count > 0)
        {
            _harvestRecorder.ValidateHarvestLines(requestLines, requirePositiveWeight: true);
        }
        if (requestLines.Count == 0 || requestLines.Any(line => !line.CrabId.HasValue))
            throw AppException.BadRequest("Cần có ít nhất một cua trong phiếu thu hoạch.");
        var areaId = request.FarmingAreaId;
        if (areaId is null && suppliedCrabIds.Count > 0)
            areaId = await InferAreaFromCrabAsync(suppliedCrabIds[0], ct);
        if (areaId is not Guid assignedAreaId || assignedAreaId == Guid.Empty)
            throw AppException.BadRequest("Không xác định được khu của phiếu thu hoạch.");
        await _areas.EnsureAsync(assignedAreaId, manage: false, ct);
        var actor = await _areas.CurrentUserAsync(ct) ?? throw AppException.Unauthorized();
        if (!actor.IsActive || actor.Role is not (UserRole.FarmStaff or UserRole.FarmManager))
            throw AppException.Forbidden("Không có quyền thu hoạch tại khu này.");
        if (actor.Role == UserRole.FarmStaff && suppliedCrabIds.Count != 1)
            throw AppException.BadRequest("Nhân viên chỉ ghi nhận một cua mỗi lần thu hoạch trực tiếp.");
        if (suppliedCrabIds.Distinct().Count() != suppliedCrabIds.Count)
            throw AppException.BadRequest("Cua bị trùng trong phiếu thu hoạch.");
        if (request.RequestId == Guid.Empty)
            throw AppException.BadRequest("Mã yêu cầu không hợp lệ.");
        if (request.RequestId is Guid key && await _uow.HarvestVouchers.GetByIdAsync(key, ct) is { } saved)
        {
            if (saved.CreatedBy != actor.Id || saved.FarmingAreaId != assignedAreaId ||
                saved.HarvestDate.Ticks / 10 != harvestAt.Ticks / 10 ||
                saved.Notes != NormalizeNullable(request.Notes) || saved.Status != HarvestStatus.Completed)
                throw AppException.Conflict("Mã yêu cầu đã sử dụng.");
            var rows = (await _uow.HarvestLines.FindAsync(x => x.HarvestVoucherId == key, ct)).ToList();
            if (rows.Count != requestLines.Count || requestLines.Any(r => !rows.Any(l =>
                l.CrabId == r.CrabId && (!r.ExpectedBoxId.HasValue || r.ExpectedBoxId == l.BoxId) &&
                l.WeightGram == r.WeightGram &&
                l.CarapaceLengthMm == r.CarapaceLengthMm && l.CarapaceWidthMm == r.CarapaceWidthMm &&
                l.IsSoftshell == r.IsSoftshell && l.Notes == NormalizeNullable(r.Notes))))
                throw AppException.Conflict("Nội dung phiếu thu hoạch không khớp.");
            return await GetByIdAsync(key, ct);
        }
        var sizeConfig = _sizeConfiguration is null
            ? new HarvestSizeConfig(0, null, HarvestSizeThresholds.Default)
            : await _sizeConfiguration.CurrentAsync(assignedAreaId, ct);
        HarvestSizeConfiguration.VerifyVersion(sizeConfig, request.SizeConfigVersion);
        await _harvestRecorder.ValidateCrabsAsync(
            suppliedCrabIds, assignedAreaId, checkAlreadyHarvested: true,
            currentVoucherId: null, ct: ct);
        foreach (var input in requestLines)
        {
            var crab = await _uow.Crabs.GetByIdAsync(input.CrabId!.Value, ct)
                ?? throw AppException.NotFound("Crab");

            if (harvestAt < crab.StockedAt)
                throw AppException.BadRequest(
                    $"Thời điểm thu hoạch cua {crab.Code} phải sau ngày thả.");
            if (actor.Role == UserRole.FarmStaff)
                await _weightReviews.RequireApprovedAsync(assignedAreaId, crab, null, actor.Id, input.WeightGram, ct);
        }
        var openLot = await HarvestPolicy.OpenLotAsync(_uow, assignedAreaId, ct);
        var performer = await ResolveUserNameAsync(ct);

        var completedAt = DateTime.UtcNow;

        var voucher = new HarvestVoucher
        {
            Id = request.RequestId ?? Guid.NewGuid(),
            VoucherCode = await _harvestRecorder.GenerateVoucherCodeAsync(ct),
            HarvestDate = harvestAt,
            Status = HarvestStatus.Completed,
            Notes = NormalizeNullable(request.Notes),
            CreatedBy = _currentUser.UserId,
            PerformedByUserId = _currentUser.UserId,
            PerformedByName = performer,
            FarmingAreaId = areaId,
            PhotoUrlsJson = JsonStringList.Serialize(request.PhotoUrls),
            ExecutionCompletedAt = completedAt
        };
        //// Dùng trực tiếp HarvestLine đã được tạo và chuẩn hóa trong HarvestRecorder, tránh tạo trùng dữ liệu.
        foreach (var requestLine in requestLines)
        {
            var line = await _harvestRecorder.BuildLineAsync(
                voucher.Id,
                requestLine,
                ct);
            if (requestLine.ExpectedBoxId is Guid expected && line.BoxId != expected)
                throw AppException.Conflict("Cua đã chuyển hộp. Vui lòng kiểm tra lại.");
            line.Grade = HarvestSize.FromWeightGram(requestLine.WeightGram, sizeConfig.Thresholds);
            line.SizeConfigVersionId = sizeConfig.VersionId;
            voucher.Lines.Add(line);
            line.HarvestedAt = harvestAt;
            if (!HarvestRecorder.IsValidCarapaceMeasurement(requestLine.CarapaceLengthMm)
                || !HarvestRecorder.IsValidCarapaceMeasurement(requestLine.CarapaceWidthMm))
            {
                throw AppException.BadRequest(
                    "Chiều dài và chiều rộng mai phải lớn hơn 0 và không quá 1.000 mm.");
            }

            if (requestLine.MoltConfirmed)
            {
                var crabId = requestLine.CrabId
                    ?? throw AppException.BadRequest(
                        "Xác nhận lột xác yêu cầu dòng thu hoạch có CrabId.");

                var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
                    ?? throw AppException.NotFound("Crab");

                var confirmedAt = completedAt; // Thời gian server ghi nhận Staff xác nhận

                if (crab.Status is not (CrabStatus.Alive or CrabStatus.Molting))
                    throw AppException.Conflict(
                        $"Cua {crab.Code} không ở trạng thái hợp lệ để xác nhận lột.");

                if (confirmedAt < crab.StockedAt
                    || (crab.MoltedAt.HasValue && confirmedAt < crab.MoltedAt.Value))
                {
                    throw AppException.Conflict(
                        $"Thời điểm xác nhận lột của cua {crab.Code} không hợp lệ.");
                }

                var shellExitAt = await AiMoltingCycle.ShellExitOrObservationAsync(_uow, crab, confirmedAt, ct);
                await _uow.MoltingRecords.AddAsync(new MoltingRecord
                {
                    CrabId = crab.Id,
                    BoxId = crab.BoxId ?? line.BoxId,
                    MoltTime = shellExitAt,
                    WeightAfterGram = line.WeightGram,
                    ShellLengthAfterMm = line.CarapaceLengthMm,
                    ShellWidthAfterMm = line.CarapaceWidthMm,
                    Result = "success",
                    Source = "harvest-direct",
                    Notes = line.Notes ?? voucher.VoucherCode,
                    PhotoUrlsJson = line.PhotoUrlsJson
                }, ct);

                await BoxActivityLog.AddAsync(_uow, crab.BoxId ?? line.BoxId, actor.Id,
                    "box_molting", confirmedAt, ct);
                crab.MoltedAt = shellExitAt;
                _uow.Crabs.Update(crab);
            }
        }


        voucher.TotalQuantity = voucher.Lines.Count;
        voucher.TotalWeightKg = CalculateTotalWeightKg(voucher.Lines);
        var allowedGrades = new HashSet<string>(
    ["XS", "S", "M", "L", "XL", "XXL", "A", "B", "C"],
    StringComparer.OrdinalIgnoreCase);

        foreach (var line in voucher.Lines)
        {
            if (line.CrabId is not Guid crabId || crabId == Guid.Empty)
                throw AppException.BadRequest("Mỗi Harvest Line phải liên kết với một cua.");

            var grade = line.Grade?.Trim();
            if (string.IsNullOrWhiteSpace(grade) || !allowedGrades.Contains(grade))
                throw AppException.BadRequest($"Grade của cua thu hoạch không hợp lệ: {line.CrabCode}.");

            line.HarvestedAt ??= voucher.HarvestDate;
            line.Result = "passed";

            var crab = await _uow.Crabs.GetByIdAsync(crabId, ct)
                ?? throw AppException.NotFound("Crab");

            await _uow.FrozenCrabItems.AddAsync(new FrozenCrabItem
            {
                FrozenLotId = openLot.Id,
                HarvestLineId = line.Id,
                CrabId = crab.Id,
                BarcodeValue = $"FC-{Guid.NewGuid():N}".ToUpperInvariant(),
                LotCode = openLot.LotCode,
                CrabCode = crab.Code,
                HarvestVoucherCode = voucher.VoucherCode,
                HarvestDate = line.HarvestedAt.Value,
                FrozenDate = line.HarvestedAt.Value > completedAt ? line.HarvestedAt.Value : completedAt,
                ExpiryDate = openLot.ExpiryDate,
                WeightGram = line.WeightGram,
                Grade = grade.ToUpperInvariant(),
                StockState = "PendingInbound"
            }, ct);
        }

        await _uow.HarvestVouchers.AddAsync(voucher, ct);
        await _harvestRecorder.ApplyHarvestAsync(voucher, voucher.Lines.ToList(), ct);

        openLot.ConcurrencyVersion++;
        _uow.FrozenLots.Update(openLot);

        await SaveWorkflowAsync(
            "Dữ liệu thu hoạch hoặc Frozen Lot vừa được cập nhật; vui lòng tải lại.",
            ct);

        if (_notifications is not null &&
            actor.Role == UserRole.FarmStaff)
        {
            await _notifications.NotifyAfterSaveAsync(
                NotificationTypeCodes.DirectHarvestRecorded,
                $"{performer} đã thu hoạch {voucher.TotalQuantity} cua. Phiếu {voucher.VoucherCode}.",
                areaId: assignedAreaId,
                ct: ct);
        }

        return ApiResponse<HarvestVoucherDetailDto>.Ok(
            MapVoucherDetail(voucher, voucher.Lines, await AreaNameAsync(voucher.FarmingAreaId, ct)),
            $"Harvest voucher '{voucher.VoucherCode}' created.");
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Approval and execution workflow
    // ─────────────────────────────────────────────────────────────────────────

    public Task<ApiResponse<HarvestVoucherDetailDto>> ApproveAsync(
        Guid id, ApproveHarvestRequest request, CancellationToken ct = default)
        => DecideAsync(id, approved: true, request.Notes, ct);

    public Task<ApiResponse<HarvestVoucherDetailDto>> RejectAsync(
        Guid id, RejectHarvestRequest request, CancellationToken ct = default)
        => DecideAsync(id, approved: false, request.Reason, ct);

    private async Task<ApiResponse<HarvestVoucherDetailDto>> DecideAsync(
        Guid id, bool approved, string? note, CancellationToken ct)
    {
        var voucher = await GetVoucherOrThrowAsync(id, ct);
        await EnsureVoucherAreaAsync(voucher, ct);
        var lines = (await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == id, ct)).ToList();
        await EnsureVoucherLinesAreaAsync(voucher, lines, ct);
        if (voucher.Status is not HarvestStatus.PendingApproval and not HarvestStatus.Planned)
            throw AppException.Conflict(
                $"Chỉ phiếu đang chờ duyệt mới có thể duyệt hoặc từ chối. Trạng thái hiện tại: '{voucher.Status}'.");
        if (voucher.CreatedBy == _currentUser.UserId
            || voucher.AdjustmentRequestedByUserId == _currentUser.UserId)
            throw AppException.Forbidden("Người tạo yêu cầu không được tự duyệt hoặc từ chối phiếu thu hoạch.");
        var normalized = NormalizeNullable(note);
        if (!approved && normalized is null)
            throw AppException.BadRequest("Cần ghi lý do từ chối thu hoạch.");

        if (approved && lines.Count == 0)
            throw AppException.BadRequest("Danh sách thu hoạch phải có ít nhất một dòng trước khi duyệt.");
        if (approved && voucher.FarmingAreaId is Guid areaId)
        {
            var crabIds = lines.Where(line => line.CrabId.HasValue)
                .Select(line => line.CrabId!.Value)
                .ToList();
            await _harvestRecorder.ValidateCrabsAsync(
                crabIds, areaId, checkAlreadyHarvested: true,
                currentVoucherId: voucher.Id, ct: ct);
        }

        var decidedAt = DateTime.UtcNow;
        if (approved)
        {
            voucher.ApprovalVersion++;
            voucher.ApprovedQuantity = lines.Count;
            foreach (var line in lines)
            {
                await _uow.HarvestApprovedLines.AddAsync(new HarvestApprovedLine
                {
                    HarvestVoucherId = voucher.Id,
                    ApprovalVersion = voucher.ApprovalVersion,
                    SourceHarvestLineId = line.Id,
                    CrabId = line.CrabId,
                    BoxId = line.BoxId,
                    FarmingAreaId = voucher.FarmingAreaId!.Value,
                    ApprovedByUserId = _currentUser.UserId,
                    ApprovedAt = decidedAt,
                    CrabCode = line.CrabCode,
                    BoxCode = line.BoxCode,
                    LotCode = line.LotCode
                }, ct);
            }
            voucher.ExecutionShortfallCount = 0;
            voucher.ExecutionShortfallReason = null;
        }

        voucher.Status = approved ? HarvestStatus.Approved : HarvestStatus.Rejected;
        voucher.ApprovedByUserId = _currentUser.UserId;
        voucher.ApprovedAt = decidedAt;
        voucher.RejectionReason = approved ? null : normalized;
        if (approved && normalized is not null)
            voucher.Notes = AppendNote(voucher.Notes, normalized);
        voucher.ConcurrencyVersion++;
        _uow.HarvestVouchers.Update(voucher);
        await _uow.SaveChangesAsync(ct);
        return await DetailResponseAsync(
            voucher,
            approved ? "Harvest request approved." : "Harvest request rejected.",
            ct);
    }

    public async Task<ApiResponse<HarvestVoucherDetailDto>> ExecuteAsync(
        Guid id, ExecuteHarvestRequest request, CancellationToken ct = default)
    {
        var voucher = await GetVoucherOrThrowAsync(id, ct);
        await EnsureVoucherAreaAsync(voucher, ct);
        await EnsureVoucherLinesAreaAsync(
            voucher,
            await _uow.HarvestLines.FindAsync(line => line.HarvestVoucherId == id, ct),
            ct);
        if (voucher.Status != HarvestStatus.Approved || voucher.ExecutionCompletedAt is not null)
            throw AppException.Conflict(
                $"Chỉ phiếu đã duyệt mới được thực hiện. Trạng thái hiện tại: '{voucher.Status}'.");

        var requestLines = request.Lines?.ToList() ?? [];
        if (requestLines.Count == 0)
            throw AppException.BadRequest("Cần nhập ít nhất một kết quả thu hoạch.");
        _harvestRecorder.ValidateHarvestLines(requestLines, requirePositiveWeight: true);
        var crabIds = requestLines
            .Where(line => line.CrabId.HasValue)
            .Select(line => line.CrabId!.Value)
            .ToList();
        if (voucher.FarmingAreaId is not Guid areaId)
            throw AppException.Conflict("Phiếu thu hoạch chưa gắn khu.");
        await _harvestRecorder.ValidateCrabsAsync(
            crabIds, areaId, checkAlreadyHarvested: true,
            currentVoucherId: voucher.Id, ct: ct);

        var approvedLines = (await _uow.HarvestApprovedLines.FindAsync(
            line => line.HarvestVoucherId == voucher.Id
                && line.ApprovalVersion == voucher.ApprovalVersion,
            ct)).ToList();
        if (approvedLines.Count == 0 || approvedLines.Count != voucher.ApprovedQuantity)
            throw AppException.Conflict("Không tìm thấy snapshot danh sách thu hoạch đã được duyệt.");

        EnsureExecutionMatchesApproval(approvedLines, requestLines);
        var shortfall = approvedLines.Count - requestLines.Count;
        var shortfallReason = NormalizeNullable(request.ShortfallReason);
        if (shortfall > 0 && shortfallReason is null)
            throw AppException.BadRequest("Kết quả thiếu cua so với danh sách duyệt; cần ghi lý do.");

        var oldLines = (await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == voucher.Id, ct)).ToList();
        foreach (var line in oldLines)
            _uow.HarvestLines.Remove(line);
        voucher.Lines.Clear();
        //// Dùng trực tiếp HarvestLine đã được tạo và chuẩn hóa trong HarvestRecorder, tránh tạo trùng dữ liệu.
        foreach (var requestLine in requestLines)
        {
            var line = await _harvestRecorder.BuildLineAsync(
                voucher.Id,
                requestLine,
                ct);
            voucher.Lines.Add(line);
            await _uow.HarvestLines.AddAsync(line, ct);
        }
        // foreach (var requestLine in requestLines)
        // {
        //     var snap = await _harvestRecorder.BuildLineAsync(voucher.Id, requestLine, ct);
        //     var line = new HarvestLine
        //     {
        //         HarvestVoucherId = voucher.Id,
        //         CrabId = requestLine.CrabId,
        //         BoxId = snap.BoxId,
        //         WeightGram = requestLine.WeightGram,
        //         Grade = NormalizeGrade(requestLine.Grade),
        //         IsSoftshell = requestLine.IsSoftshell,
        //         Notes = NormalizeNullable(requestLine.Notes),
        //         ConditionLabel = NormalizeNullable(requestLine.ConditionLabel),
        //         PhotoUrlsJson = JsonStringList.Serialize(requestLine.PhotoUrls),
        //         CrabCode = snap.CrabCode,
        //         AreaName = snap.AreaName,
        //         RowName = snap.RowName,
        //         BoxCode = snap.BoxCode,
        //         LotCode = snap.LotCode,
        //         Result = NormalizeResult(requestLine.Result)
        //     };
        //     voucher.Lines.Add(line);
        //     await _uow.HarvestLines.AddAsync(line, ct);
        // }

        voucher.TotalQuantity = voucher.Lines.Count;
        voucher.TotalWeightKg = CalculateTotalWeightKg(voucher.Lines);
        voucher.Status = HarvestStatus.InProgress;
        voucher.PerformedByUserId = _currentUser.UserId;
        voucher.PerformedByName = await ResolveUserNameAsync(ct);
        voucher.ExecutionCompletedAt = DateTime.UtcNow;
        voucher.ExecutionShortfallCount = shortfall;
        voucher.ExecutionShortfallReason = shortfallReason;
        voucher.Notes = AppendNote(voucher.Notes, NormalizeNullable(request.Notes));
        if (request.PhotoUrls is not null)
            voucher.PhotoUrlsJson = JsonStringList.Serialize(request.PhotoUrls);
        voucher.ConcurrencyVersion++;
        _uow.HarvestVouchers.Update(voucher);
        await SaveWorkflowAsync(
            "Phiếu đã được một request khác cập nhật; vui lòng tải lại trước khi thực hiện.",
            ct);
        return await DetailResponseAsync(voucher, "Harvest execution recorded; waiting for manager confirmation.", ct);
    }

    public async Task<ApiResponse<HarvestVoucherDetailDto>> RequestAdjustmentAsync(
        Guid id,
        RequestHarvestAdjustmentRequest request,
        CancellationToken ct = default)
    {
        var voucher = await GetVoucherOrThrowAsync(id, ct);
        await EnsureVoucherAreaAsync(voucher, ct);
        if (voucher.Status != HarvestStatus.Approved || voucher.ExecutionCompletedAt is not null)
            throw AppException.Conflict("Chỉ phiếu đã duyệt nhưng chưa thực hiện mới được yêu cầu điều chỉnh.");
        var reason = NormalizeNullable(request.Reason)
            ?? throw AppException.BadRequest("Cần ghi lý do yêu cầu điều chỉnh.");
        var requestLines = request.Lines?.ToList() ?? [];
        if (requestLines.Count == 0)
            throw AppException.BadRequest("Danh sách điều chỉnh phải có ít nhất một dòng.");
        _harvestRecorder.ValidateHarvestLines(requestLines, requirePositiveWeight: false);
        if (voucher.FarmingAreaId is not Guid areaId)
            throw AppException.Conflict("Phiếu thu hoạch chưa gắn khu.");
        var crabIds = requestLines.Where(line => line.CrabId.HasValue)
            .Select(line => line.CrabId!.Value)
            .ToList();
        await _harvestRecorder.ValidateCrabsAsync(
            crabIds, areaId, checkAlreadyHarvested: true,
            currentVoucherId: voucher.Id, ct: ct);

        var oldLines = (await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == voucher.Id, ct)).ToList();
        foreach (var line in oldLines)
            _uow.HarvestLines.Remove(line);
        voucher.Lines.Clear();
        foreach (var requestLine in requestLines)
        {
            var line = await _harvestRecorder.BuildLineAsync(voucher.Id, requestLine, ct);
            voucher.Lines.Add(line);
            await _uow.HarvestLines.AddAsync(line, ct);
        }

        voucher.TotalQuantity = voucher.Lines.Count;
        voucher.TotalWeightKg = CalculateTotalWeightKg(voucher.Lines);
        voucher.Status = HarvestStatus.PendingApproval;
        voucher.AdjustmentRequestedByUserId = _currentUser.UserId;
        voucher.AdjustmentRequestedAt = DateTime.UtcNow;
        voucher.AdjustmentReason = reason;
        voucher.ApprovedByUserId = null;
        voucher.ApprovedAt = null;
        voucher.ConcurrencyVersion++;
        _uow.HarvestVouchers.Update(voucher);
        await SaveWorkflowAsync(
            "Phiếu đã được một request khác cập nhật; vui lòng tải lại trước khi điều chỉnh.",
            ct);
        return await DetailResponseAsync(voucher, "Adjustment requested; manager approval is required again.", ct);
    }

    public async Task<ApiResponse<HarvestVoucherDetailDto>> ConfirmAsync(
        Guid id, ConfirmHarvestRequest request, CancellationToken ct = default)
    {
        var voucher = await GetVoucherOrThrowAsync(id, ct);
        await EnsureVoucherAreaAsync(voucher, ct);
        var actualLines = (await _uow.HarvestLines.FindAsync(line => line.HarvestVoucherId == id, ct)).ToList();
        await EnsureVoucherLinesAreaAsync(voucher, actualLines, ct);
        if (voucher.Status != HarvestStatus.InProgress || voucher.ExecutionCompletedAt is null)
            throw AppException.Conflict("Chỉ kết quả do Farm Staff đã thực hiện mới được xác nhận.");
        if (actualLines.Count == 0 || voucher.FarmingAreaId is not Guid areaId)
            throw AppException.Conflict("Không có kết quả thu hoạch hợp lệ để xác nhận.");
        await _harvestRecorder.ValidateCrabsAsync(actualLines.Where(x => x.CrabId.HasValue).Select(x => x.CrabId!.Value).ToList(),
            areaId, checkAlreadyHarvested: true, currentVoucherId: voucher.Id, ct: ct);
        await _harvestRecorder.ApplyHarvestAsync(voucher, actualLines, ct);
        voucher.Status = HarvestStatus.Completed;
        voucher.ConfirmedByUserId = _currentUser.UserId;
        voucher.ConfirmedAt = DateTime.UtcNow;
        voucher.Notes = AppendNote(voucher.Notes, NormalizeNullable(request.Notes));
        voucher.ConcurrencyVersion++;
        _uow.HarvestVouchers.Update(voucher);
        await SaveWorkflowAsync(
            "Phiếu đã được một request khác cập nhật; vui lòng tải lại trước khi xác nhận.",
            ct);
        return await DetailResponseAsync(voucher, "Harvest result confirmed.", ct);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Delete
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<ApiResponse> DeleteAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var voucher = await GetVoucherOrThrowAsync(id, ct);
        await EnsureVoucherAreaAsync(voucher, ct);
        await EnsureVoucherLinesAreaAsync(
            voucher,
            await _uow.HarvestLines.FindAsync(line => line.HarvestVoucherId == id, ct),
            ct);

        if (voucher.Status is not HarvestStatus.PendingApproval
            and not HarvestStatus.Planned
            and not HarvestStatus.Rejected
            and not HarvestStatus.Cancelled)
        {
            throw AppException.Conflict(
                "Only pending, rejected, planned or cancelled harvest vouchers can be deleted.");
        }

        var hasFrozenLots = await _uow.FrozenLots.AnyAsync(
            lot => lot.HarvestVoucherId == id,
            ct);

        if (hasFrozenLots)
        {
            throw AppException.Conflict(
                $"Cannot delete harvest voucher '{voucher.VoucherCode}' " +
                "because frozen lots reference it.");
        }

        var lines = await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == id,
            ct);

        foreach (var line in lines)
        {
            _uow.HarvestLines.Remove(line);
        }

        _uow.HarvestVouchers.Remove(voucher);
        await _uow.SaveChangesAsync(ct);

        return ApiResponse.Ok(
            $"Harvest voucher '{voucher.VoucherCode}' deleted.");
    }
}
