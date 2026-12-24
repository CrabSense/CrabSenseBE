using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>Quy tắc chốt tháng cho lô mới. Lô cũ giữ mốc hạn đã lưu.</summary>
public static class FrozenMonthPolicy
{
    public const string CodePrefix = "FZM-";
    public const string ReminderCode = "frozen_month_close";

    public static DateTime StartOfMonth(DateTime date) =>
        new(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    public static string NewCode(DateTime month) =>
        $"{CodePrefix}{month:yyyyMM}-{Guid.NewGuid():N}"[..39].ToUpperInvariant();

    public static bool IsMonthly(FrozenLot lot) =>
        lot.LotCode.StartsWith(CodePrefix, StringComparison.Ordinal);

    public static void EnsureNewInbound(FrozenLot lot, DateTimeOffset now)
    {
        if (IsMonthly(lot) && (!lot.IsOpenForInbound ||
            lot.FrozenDate.Date != StartOfMonth(FrozenLotExpiry.BusinessDate(now))))
            throw AppException.Conflict("Lô đã qua kỳ hoặc đã đóng nhận. Hãy chốt lô tháng trước khi nhập mới.");
    }

    public static async Task EnsureCanOpenAsync(IUnitOfWork uow, Guid areaId, DateTime month,
        CancellationToken ct, Guid? closingLotId = null)
    {
        // Lô ngày trước vẫn phải được Manager chốt. Không để tạo lô mới đi vòng qua bước này.
        if (await uow.FrozenLots.AnyAsync(l => l.FarmingAreaId == areaId &&
            l.Id != closingLotId && l.IsOpenForInbound, ct))
            throw AppException.Conflict("Khu còn lô đang mở. Hãy xử lý phiếu nhập và chốt lô cũ trước.");

        if (await uow.FrozenLots.AnyAsync(l => l.FarmingAreaId == areaId &&
            l.LotCode.StartsWith(CodePrefix) && l.FrozenDate >= month &&
            l.FrozenDate < month.AddMonths(1), ct))
            throw AppException.Conflict("Khu đã có lô cấp đông của tháng này.");
    }

    public static Task<bool> HasOpenInboundAsync(IUnitOfWork uow, Guid lotId, CancellationToken ct) =>
        uow.FrozenStorageTransactions.AnyAsync(t => t.FrozenLotId == lotId &&
            t.Type == FrozenStorageTransactionType.Inbound &&
            (t.Status == FrozenStorageTransactionStatus.PendingApproval ||
             t.Status == FrozenStorageTransactionStatus.Approved), ct);
}
