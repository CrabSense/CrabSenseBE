using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Common;

public static class FrozenLotExpiry
{
    private static readonly TimeZoneInfo FarmTimeZone =
        TimeZoneInfo.TryFindSystemTimeZoneById("Asia/Ho_Chi_Minh", out var zone)
            ? zone
            : TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");

    public static DateTime BusinessDate(DateTimeOffset now)
    {
        // Mã hóa ngày Việt Nam thành mốc UTC để so sánh với ngày ghi trên lô.
        var localDate = TimeZoneInfo.ConvertTime(now, FarmTimeZone).Date;
        return DateTime.SpecifyKind(localDate, DateTimeKind.Utc);
    }

    public static FrozenLotStatus EffectiveStatus(FrozenLot lot, DateTime businessDate)
    {
        if (lot.Status == FrozenLotStatus.Shipped)
            return FrozenLotStatus.Shipped;

        var expired = FrozenMonthPolicy.IsMonthly(lot)
            ? lot.ExpiryDate.Date <= businessDate
            : lot.ExpiryDate < businessDate;
        return expired ? FrozenLotStatus.Expired : lot.Status;
    }

    public static bool CountsAsCurrentStock(FrozenLot lot, DateTime businessDate) =>
        EffectiveStatus(lot, businessDate)
            is FrozenLotStatus.Available or FrozenLotStatus.Reserved;
}
