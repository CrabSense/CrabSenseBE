using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;


public partial class HarvestService
{
    // ─────────────────────────────────────────────────────────────────────────
    // Statistics
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<HarvestStatisticsDto>> GetStatisticsAsync(
        DateTime from,
        DateTime to,
        string period,
        CancellationToken ct = default, Guid? farmingAreaId = null)
    {
        var normalizedPeriod = NormalizePeriod(period);
        var fromUtc = NormalizeUtc(from);
        var toUtc = NormalizeUtc(to);

        if (from == default || to == default)
        {
            throw AppException.BadRequest(
                "Both from and to are required.");
        }

        if (toUtc <= fromUtc)
        {
            throw AppException.BadRequest(
                "'to' must be later than 'from'.");
        }

        var allowedAreas = await _areas.SelectionAsync(farmingAreaId, ct);
        var vouchers = (
            await _uow.HarvestVouchers.FindAsync(
                voucher =>
                    voucher.Status == HarvestStatus.Completed
                    && voucher.HarvestDate >= fromUtc
                    && voucher.HarvestDate < toUtc,
                ct))
            .Where(voucher => allowedAreas is null
                || (voucher.FarmingAreaId is Guid areaId && allowedAreas.Contains(areaId)))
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

        var items = vouchers
            .GroupBy(voucher =>
                GetPeriodStart(voucher.HarvestDate, normalizedPeriod))
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                var periodVouchers = group.ToList();

                var periodLines = periodVouchers
                    .SelectMany(voucher =>
                        linesByVoucher.TryGetValue(voucher.Id, out var voucherLines)
                            ? voucherLines
                            : Enumerable.Empty<HarvestLine>())
                    .ToList();

                var softshellQuantity = periodLines.Count(
                    line => line.IsSoftshell);

                var totalQuantity = periodVouchers.Sum(
                    voucher => voucher.TotalQuantity);

                return new HarvestPeriodItemDto(
                    PeriodStart: group.Key,
                    PeriodEnd: GetPeriodEnd(group.Key, normalizedPeriod),
                    VoucherCount: periodVouchers.Count,
                    TotalQuantity: totalQuantity,
                    TotalWeightKg: decimal.Round(
                        periodVouchers.Sum(voucher => voucher.TotalWeightKg),
                        3),
                    SoftshellQuantity: softshellQuantity,
                    SoftshellRate: CalculateRate(
                        softshellQuantity,
                        totalQuantity));
            })
            .ToList();

        var totalSoftshellQuantity = lines.Count(line => line.IsSoftshell);
        var totalQuantity = vouchers.Sum(voucher => voucher.TotalQuantity);

        var result = new HarvestStatisticsDto(
            From: fromUtc,
            To: toUtc,
            Period: normalizedPeriod,
            VoucherCount: vouchers.Count,
            TotalQuantity: totalQuantity,
            TotalWeightKg: decimal.Round(
                vouchers.Sum(voucher => voucher.TotalWeightKg),
                3),
            SoftshellQuantity: totalSoftshellQuantity,
            SoftshellRate: CalculateRate(
                totalSoftshellQuantity,
                totalQuantity),
            Items: items);

        return ApiResponse<HarvestStatisticsDto>.Ok(result);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Box ↔ Harvest link
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<ApiResponse<IEnumerable<HarvestBoxDto>>> GetBoxesByVoucherAsync(
        Guid voucherId,
        CancellationToken ct = default)
    {
        // Đảm bảo phiếu thu hoạch tồn tại
        var voucher = await GetVoucherOrThrowAsync(voucherId, ct);
        await EnsureVoucherAreaAsync(voucher, ct);

        var lines = await _uow.HarvestLines
            .Query()
            .Include(l => l.Box)
            .Where(l => l.HarvestVoucherId == voucherId)
            .ToListAsync(ct);

        // Nhóm theo BoxId → mỗi box một dòng
        var boxes = lines
            .Where(l => l.BoxId.HasValue)
            .GroupBy(l => l.BoxId!.Value)
            .Select(g => new HarvestBoxDto(
                BoxId: g.Key,
                BoxCode: g.First().Box?.Code ?? "N/A",
                CrabCount: g.Count(),
                TotalWeightGram: decimal.Round(g.Sum(l => l.WeightGram), 2)))
            .OrderBy(b => b.BoxCode)
            .ToList();

        return ApiResponse<IEnumerable<HarvestBoxDto>>.Ok(boxes);
    }

    public async Task<ApiResponse<IEnumerable<BoxHarvestVoucherDto>>> GetVouchersByBoxAsync(
        Guid boxId,
        CancellationToken ct = default)
    {
        // Đảm bảo box tồn tại
        _ = await _uow.Boxes.GetByIdAsync(boxId, ct)
            ?? throw AppException.NotFound("Box");
        await _areas.EnsureBoxAsync(boxId, manage: false, ct);

        var lines = await _uow.HarvestLines
            .Query()
            .Include(l => l.HarvestVoucher)
            .Where(l => l.BoxId == boxId)
            .ToListAsync(ct);

        // Nhóm theo VoucherId → mỗi phiếu thu hoạch một dòng
        var vouchers = lines
            .GroupBy(l => l.HarvestVoucherId)
            .Select(g =>
            {
                var voucher = g.First().HarvestVoucher!;
                return new BoxHarvestVoucherDto(
                    VoucherId: voucher.Id,
                    VoucherCode: voucher.VoucherCode,
                    HarvestDate: voucher.HarvestDate,
                    Status: voucher.Status.ToString(),
                    CrabCount: g.Count(),
                    TotalWeightGram: decimal.Round(g.Sum(l => l.WeightGram), 2));
            })
            .OrderByDescending(v => v.HarvestDate)
            .ToList();

        return ApiResponse<IEnumerable<BoxHarvestVoucherDto>>.Ok(vouchers);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Validation chuyển sang HarvestRecorder
    // ─────────────────────────────────────────────────────────────────────────


    // ─────────────────────────────────────────────────────────────────────────
    // Mapping
    // ─────────────────────────────────────────────────────────────────────────

    private static HarvestVoucherDto MapVoucher(
        HarvestVoucher voucher,
        IEnumerable<HarvestLine> lines,
        string? areaName = null)
    {
        var softshellQuantity = lines.Count(
            line => line.IsSoftshell);

        var lineDtos = lines.Select(MapLine).ToList();
        var passed = lineDtos.Count(l => IsPassed(l.Result));
        var failed = lineDtos.Count - passed;
        var avg = voucher.TotalQuantity <= 0
            ? 0
            : decimal.Round(voucher.TotalWeightKg * 1000m / voucher.TotalQuantity, 1);

        return new HarvestVoucherDto(
            Id: voucher.Id,
            VoucherCode: voucher.VoucherCode,
            HarvestDate: voucher.HarvestDate,
            Status: voucher.Status.ToString(),
            TotalQuantity: voucher.TotalQuantity,
            TotalWeightKg: voucher.TotalWeightKg,
            SoftshellQuantity: softshellQuantity,
            SoftshellRate: CalculateRate(
                softshellQuantity,
                voucher.TotalQuantity),
            Notes: voucher.Notes,
            CreatedBy: voucher.CreatedBy,
            CreatedAt: voucher.CreatedAt,
            FarmingAreaId: voucher.FarmingAreaId,
            PerformedByName: voucher.PerformedByName,
            AreaName: areaName,
            PassedCount: passed,
            FailedCount: failed,
            AverageWeightGram: avg,
            PhotoUrls: JsonStringList.Parse(voucher.PhotoUrlsJson),
            Lines: lineDtos,
            ApprovedByUserId: voucher.ApprovedByUserId,
            ApprovedAt: voucher.ApprovedAt,
            RejectionReason: voucher.RejectionReason,
            PerformedByUserId: voucher.PerformedByUserId,
            ExecutionCompletedAt: voucher.ExecutionCompletedAt,
            ConfirmedByUserId: voucher.ConfirmedByUserId,
            ConfirmedAt: voucher.ConfirmedAt,
            ApprovalVersion: voucher.ApprovalVersion,
            ApprovedQuantity: voucher.ApprovedQuantity,
            ExecutionShortfallCount: voucher.ExecutionShortfallCount,
            ExecutionShortfallReason: voucher.ExecutionShortfallReason,
            AdjustmentRequestedByUserId: voucher.AdjustmentRequestedByUserId,
            AdjustmentRequestedAt: voucher.AdjustmentRequestedAt,
            AdjustmentReason: voucher.AdjustmentReason);
    }

    private static HarvestVoucherDetailDto MapVoucherDetail(
        HarvestVoucher voucher,
        IEnumerable<HarvestLine> lines,
        string? areaName = null,
        IEnumerable<HarvestApprovedLine>? approvedLines = null)
    {
        var lineList = lines
            .OrderBy(line => line.CreatedAt)
            .Select(MapLine)
            .ToList();

        var softshellQuantity = lineList.Count(
            line => line.IsSoftshell);
        var passed = lineList.Count(l => IsPassed(l.Result));
        var failed = lineList.Count - passed;
        var avg = voucher.TotalQuantity <= 0
            ? 0
            : decimal.Round(voucher.TotalWeightKg * 1000m / voucher.TotalQuantity, 1);

        return new HarvestVoucherDetailDto(
            Id: voucher.Id,
            VoucherCode: voucher.VoucherCode,
            HarvestDate: voucher.HarvestDate,
            Status: voucher.Status.ToString(),
            TotalQuantity: voucher.TotalQuantity,
            TotalWeightKg: voucher.TotalWeightKg,
            SoftshellQuantity: softshellQuantity,
            SoftshellRate: CalculateRate(
                softshellQuantity,
                voucher.TotalQuantity),
            Notes: voucher.Notes,
            CreatedBy: voucher.CreatedBy,
            CreatedAt: voucher.CreatedAt,
            Lines: lineList,
            FarmingAreaId: voucher.FarmingAreaId,
            PerformedByName: voucher.PerformedByName,
            AreaName: areaName,
            PassedCount: passed,
            FailedCount: failed,
            AverageWeightGram: avg,
            PhotoUrls: JsonStringList.Parse(voucher.PhotoUrlsJson),
            ApprovedByUserId: voucher.ApprovedByUserId,
            ApprovedAt: voucher.ApprovedAt,
            RejectionReason: voucher.RejectionReason,
            PerformedByUserId: voucher.PerformedByUserId,
            ExecutionCompletedAt: voucher.ExecutionCompletedAt,
            ConfirmedByUserId: voucher.ConfirmedByUserId,
            ConfirmedAt: voucher.ConfirmedAt,
            ApprovalVersion: voucher.ApprovalVersion,
            ApprovedQuantity: voucher.ApprovedQuantity,
            ExecutionShortfallCount: voucher.ExecutionShortfallCount,
            ExecutionShortfallReason: voucher.ExecutionShortfallReason,
            AdjustmentRequestedByUserId: voucher.AdjustmentRequestedByUserId,
            AdjustmentRequestedAt: voucher.AdjustmentRequestedAt,
            AdjustmentReason: voucher.AdjustmentReason,
            ApprovedLines: (approvedLines ?? Enumerable.Empty<HarvestApprovedLine>())
                .OrderBy(line => line.CreatedAt)
                .Select(MapApprovedLine)
                .ToList());
    }

    private static HarvestLineDto MapLine(
        HarvestLine line)
    {
        return new HarvestLineDto(
            Id: line.Id,
            CrabId: line.CrabId,
            BoxId: line.BoxId,
            BoxCode: line.BoxCode ?? line.Box?.Code,
            WeightGram: line.WeightGram,
            Grade: line.Grade,
            CarapaceLengthMm: line.CarapaceLengthMm,
            CarapaceWidthMm: line.CarapaceWidthMm,
            HarvestedAt: line.HarvestedAt,
            IsSoftshell: line.IsSoftshell,
            Notes: line.Notes,
            CrabCode: line.CrabCode,
            ConditionLabel: line.ConditionLabel,
            PhotoUrls: JsonStringList.Parse(line.PhotoUrlsJson),
            AreaName: line.AreaName,
            RowName: line.RowName,
            LotCode: line.LotCode,
            Result: line.Result);
    }

    private static HarvestApprovedLineDto MapApprovedLine(HarvestApprovedLine line) =>
        new(
            line.Id,
            line.ApprovalVersion,
            line.CrabId,
            line.BoxId,
            line.FarmingAreaId,
            line.ApprovedByUserId,
            line.ApprovedAt,
            line.CrabCode,
            line.BoxCode,
            line.LotCode);

    // ─────────────────────────────────────────────────────────────────────────
    // Helpers
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<HarvestVoucher> GetVoucherOrThrowAsync(
        Guid id,
        CancellationToken ct)
    {
        return await _uow.HarvestVouchers.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("HarvestVoucher");
    }

    private async Task EnsureVoucherAreaAsync(HarvestVoucher voucher, CancellationToken ct)
    {
        if (voucher.FarmingAreaId is not Guid areaId || areaId == Guid.Empty)
            throw AppException.Forbidden("Phiếu thu hoạch chưa gắn khu được phân công.");
        await _areas.EnsureAsync(areaId, manage: false, ct);
    }

    private async Task EnsureVoucherLinesAreaAsync(
        HarvestVoucher voucher,
        IEnumerable<HarvestLine> lines,
        CancellationToken ct)
    {
        if (voucher.FarmingAreaId is not Guid voucherAreaId)
            throw AppException.Forbidden("Phiếu thu hoạch chưa gắn khu được phân công.");
        foreach (var line in lines.Where(item => item.CrabId.HasValue))
        {
            Guid? lineAreaId = null;
            if (line.BoxId is Guid boxId)
            {
                var box = await _uow.Boxes.GetByIdAsync(boxId, ct);
                if (box is not null)
                {
                    var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct);
                    lineAreaId = row?.FarmingAreaId;
                }
            }
            if (lineAreaId is null && line.CrabId is Guid crabId)
            {
                var crab = await _uow.Crabs.GetByIdAsync(crabId, ct);
                if (crab is not null)
                    lineAreaId = await _harvestRecorder.AreaOfCrabAsync(crab, ct);
            }
            if (lineAreaId != voucherAreaId)
                throw AppException.Forbidden(
                    $"Cua '{line.CrabId}' không thuộc khu của phiếu thu hoạch.");
        }
    }

    private async Task<ApiResponse<HarvestVoucherDetailDto>> DetailResponseAsync(
        HarvestVoucher voucher, string message, CancellationToken ct)
    {
        var lines = await _uow.HarvestLines.FindAsync(
            line => line.HarvestVoucherId == voucher.Id, ct);
        var lineList = lines.ToList();
        if (lineList.Count == 0 && voucher.Lines.Count > 0)
            lineList = voucher.Lines.ToList();
        var approvedLines = await ActiveApprovedLinesAsync(voucher, ct);
        return ApiResponse<HarvestVoucherDetailDto>.Ok(
            MapVoucherDetail(
                voucher,
                lineList,
                await AreaNameAsync(voucher.FarmingAreaId, ct),
                approvedLines),
            message);
    }

    private async Task<IReadOnlyCollection<HarvestApprovedLine>> ActiveApprovedLinesAsync(
        HarvestVoucher voucher,
        CancellationToken ct)
    {
        if (voucher.ApprovalVersion <= 0)
            return Array.Empty<HarvestApprovedLine>();
        return (await _uow.HarvestApprovedLines.FindAsync(
            line => line.HarvestVoucherId == voucher.Id
                && line.ApprovalVersion == voucher.ApprovalVersion,
            ct)).ToList();
    }

    private static string NormalizeResult(string? raw)
    {
        var key = (raw ?? "passed").Trim().ToLowerInvariant();
        if (key is "failed" or "fail" or "khongdat" or "không đạt" or "reject")
            return "failed";
        return "passed";
    }

    private static bool IsPassed(string? result) =>
        !string.Equals(result, "failed", StringComparison.OrdinalIgnoreCase);

    private static void EnsureExecutionMatchesApproval(
        IReadOnlyCollection<HarvestApprovedLine> approvedLines,
        IReadOnlyCollection<HarvestLineRequest> requestLines)
    {
        if (requestLines.Count > approvedLines.Count)
            throw AppException.Conflict("Kết quả thực hiện vượt quá số lượng đã được duyệt.");

        var approvedCrabIds = approvedLines
            .Where(line => line.CrabId.HasValue)
            .Select(line => line.CrabId!.Value)
            .ToHashSet();
        var unassignedApprovedCount = approvedLines.Count(line => line.CrabId is null);
        var unassignedRequestCount = requestLines.Count(line => line.CrabId is null);
        if (unassignedRequestCount > unassignedApprovedCount)
            throw AppException.Conflict("Kết quả có thêm dòng ngoài phạm vi đã được duyệt.");

        var outside = requestLines
            .Where(line => line.CrabId.HasValue && !approvedCrabIds.Contains(line.CrabId.Value))
            .Select(line => line.CrabId!.Value)
            .FirstOrDefault();
        if (outside != Guid.Empty)
            throw AppException.Forbidden(
                $"Cua '{outside}' không nằm trong danh sách đã được Farm Manager duyệt.");
    }


    private async Task SaveWorkflowAsync(string concurrencyMessage, CancellationToken ct)
    {
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(concurrencyMessage);
        }
    }

    private static decimal CalculateTotalWeightKg(
        IEnumerable<HarvestLine> lines)
    {
        return decimal.Round(
            lines.Sum(line => line.WeightGram) / 1000m,
            3,
            MidpointRounding.AwayFromZero);
    }

    private static decimal CalculateRate(
        int softshellQuantity,
        int totalQuantity)
    {
        if (totalQuantity <= 0)
        {
            return 0m;
        }

        return decimal.Round(
            softshellQuantity * 100m / totalQuantity,
            2,
            MidpointRounding.AwayFromZero);
    }

    private static string NormalizePeriod(
        string period)
    {
        if (string.IsNullOrWhiteSpace(period))
        {
            throw AppException.BadRequest(
                "Period is required. Allowed values: day, week, month.");
        }

        var normalized = period.Trim().ToLowerInvariant();

        if (normalized is not "day"
            and not "week"
            and not "month")
        {
            throw AppException.BadRequest(
                "Invalid period. Allowed values: day, week, month.");
        }

        return normalized;
    }

    private static DateTime GetPeriodStart(
        DateTime value,
        string period)
    {
        var date = value.Date;

        return period switch
        {
            "day" => DateTime.SpecifyKind(
                date,
                DateTimeKind.Utc),

            "week" => DateTime.SpecifyKind(
                date.AddDays(
                    -(((int)date.DayOfWeek + 6) % 7)),
                DateTimeKind.Utc),

            "month" => new DateTime(
                date.Year,
                date.Month,
                1,
                0,
                0,
                0,
                DateTimeKind.Utc),

            _ => throw AppException.BadRequest(
                "Invalid statistics period.")
        };
    }

    private static DateTime GetPeriodEnd(
        DateTime periodStart,
        string period)
    {
        return period switch
        {
            "day" => periodStart.AddDays(1),
            "week" => periodStart.AddDays(7),
            "month" => periodStart.AddMonths(1),
            _ => throw AppException.BadRequest(
                "Invalid statistics period.")
        };
    }

    private static DateTime NormalizeUtc(
        DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }

    private static string? NormalizeNullable(
        string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }

    private static string? NormalizeGrade(
        string? grade)
    {
        return string.IsNullOrWhiteSpace(grade)
            ? null
            : grade.Trim().ToUpperInvariant();
    }


    private async Task<Guid?> InferAreaFromCrabAsync(Guid crabId, CancellationToken ct)
    {
        var crab = await _uow.Crabs.GetByIdAsync(crabId, ct);
        if (crab?.BoxId is not Guid boxId) return null;
        var box = await _uow.Boxes.GetByIdAsync(boxId, ct);
        if (box is null) return null;
        var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct);
        return row?.FarmingAreaId;
    }

    private async Task<string?> AreaNameAsync(Guid? areaId, CancellationToken ct)
    {
        if (areaId is not Guid id || id == Guid.Empty) return null;
        var area = await _uow.FarmingAreas.GetByIdAsync(id, ct);
        if (area is null) return null;
        return string.IsNullOrWhiteSpace(area.Name) ? area.Code : area.Name;
    }

    private async Task<Dictionary<Guid, string>> LoadAreaNamesAsync(
        IEnumerable<Guid?> ids,
        CancellationToken ct)
    {
        var set = ids.Where(id => id is Guid g && g != Guid.Empty)
            .Select(id => id!.Value)
            .ToHashSet();
        if (set.Count == 0) return new Dictionary<Guid, string>();
        var areas = await _uow.FarmingAreas.GetAllAsync(ct);
        return areas
            .Where(a => set.Contains(a.Id))
            .ToDictionary(
                a => a.Id,
                a => string.IsNullOrWhiteSpace(a.Name) ? a.Code : a.Name);
    }

    private async Task<HashSet<Guid>?> BoxIdsInAreasAsync(
        HashSet<Guid>? farmingAreaIds, CancellationToken ct)
    {
        if (farmingAreaIds is null) return null;
        var rowIds = (await _uow.FarmingRows.GetAllAsync(ct))
            .Where(row => farmingAreaIds.Contains(row.FarmingAreaId))
            .Select(r => r.Id)
            .ToHashSet();
        return (await _uow.Boxes.GetAllAsync(ct))
            .Where(b => rowIds.Contains(b.FarmingRowId))
            .Select(b => b.Id)
            .ToHashSet();
    }

    private static string? AppendNote(string? current, string? addition)
    {
        if (addition is null) return current;
        return string.IsNullOrWhiteSpace(current)
            ? addition
            : $"{current}{Environment.NewLine}{addition}";
    }

    private async Task<string> ResolveUserNameAsync(CancellationToken ct)
    {
        try
        {
            var user = await _uow.Users.GetByIdAsync(_currentUser.UserId, ct);
            if (user is not null && !string.IsNullOrWhiteSpace(user.FullName))
                return user.FullName.Trim();
        }
        catch
        {
            // JWT without user row
        }

        return "Owner";
    }
}