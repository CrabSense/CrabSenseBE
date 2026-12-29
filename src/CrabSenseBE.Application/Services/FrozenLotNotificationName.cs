using System.Globalization;
using System.Text.RegularExpressions;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Services;

internal static partial class FrozenLotNotificationName
{
    [GeneratedRegex(@"\bFrozen Lot (?<code>FZM-\d{4}-?\d{2}-[\w-]+|FZ-\d{8}-[\w-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex OldLotReference();

    [GeneratedRegex(@"^FZ-(?<date>\d{8})(?:-|$)")]
    private static partial Regex LegacyDate();

    [GeneratedRegex(@"^FZM-(?<year>\d{4})-?(?<month>0[1-9]|1[0-2])(?:-|$)")]
    private static partial Regex MonthlyDate();

    public static string Display(FrozenLot lot) =>
        FromCode(lot.LotCode) ?? lot.FrozenDate.ToString("'Lô cấp đông tháng 'MM/yyyy", CultureInfo.InvariantCulture);

    public static string RewriteOldReference(string body) =>
        OldLotReference().Replace(body, match => FromCode(match.Groups["code"].Value) ?? match.Value);

    private static string? FromCode(string code)
    {
        var monthly = MonthlyDate().Match(code);
        if (monthly.Success)
            return $"Lô cấp đông tháng {monthly.Groups["month"].Value}/{monthly.Groups["year"].Value}";

        var legacy = LegacyDate().Match(code);
        return legacy.Success && DateTime.TryParseExact(legacy.Groups["date"].Value,
            "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToString("'Lô cấp đông tháng 'MM/yyyy' · Ngày 'dd/MM", CultureInfo.InvariantCulture)
            : null;
    }
}
