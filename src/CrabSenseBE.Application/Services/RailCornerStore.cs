using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace CrabSenseBE.Application.Services;

// 2026-12-01 22:00 (+07): bốn góc vùng chạy do controller giữ trong RAM (mất khi nó khởi động lại hoặc mất Wi-Fi).
// Máy chủ chỉ chuyển hộ, giữ trong bộ nhớ: kiosk báo góc đang có mỗi lần hỏi việc, góc ghi trên web trả về ở lần đó.
public sealed class RailCornerStore
{
    /// <summary>Tiêu đề trả cho kiosk khi có góc mới cần chuyển xuống controller.</summary>
    public const string Header = "X-Rail-Corners";
    /// <summary>Kiosk không lấy trong thời gian này thì bỏ, để góc cũ không quay lại sau khi controller khởi động lại.</summary>
    public static readonly TimeSpan PendingFor = TimeSpan.FromSeconds(10);

    // "x,z;x,z;x,z;x,z", góc chưa ghi để trống.
    private const string Point = @"(-?\d{1,5}(\.\d{1,2})?,-?\d{1,5}(\.\d{1,2})?)?";
    private static readonly Regex Shape = new(
        "^" + Point + ";" + Point + ";" + Point + ";" + Point + @"\z", RegexOptions.CultureInvariant);

    private readonly ConcurrentDictionary<Guid, string> _held = new();
    private readonly ConcurrentDictionary<Guid, (string Data, DateTime Until)> _pending = new();
    private readonly Func<DateTime> _now;

    public RailCornerStore() : this(() => DateTime.UtcNow)
    {
    }

    public RailCornerStore(Func<DateTime> now) => _now = now;

    public static bool IsValid(string? corners) => corners is not null && Shape.IsMatch(corners);

    /// <summary>Kiosk báo góc controller đang giữ. Trả góc mới cần ghi xuống, hoặc null.</summary>
    public string? Exchange(Guid railId, string held)
    {
        if (!IsValid(held))
            return null;
        _held[railId] = held;
        if (!_pending.TryRemove(railId, out var next) || next.Until <= _now())
            return null;
        _held[railId] = next.Data;
        return next.Data;
    }

    /// <summary>Trả false khi kiosk chưa từng báo góc (controller hoặc kiosk bản cũ).</summary>
    public bool Write(Guid railId, string corners)
    {
        if (!_held.ContainsKey(railId))
            return false;
        _pending[railId] = (corners, _now() + PendingFor);
        return true;
    }

    /// <summary>Góc đang chờ ghi, không có thì góc controller báo lần cuối.</summary>
    public string? Current(Guid railId)
        => _pending.TryGetValue(railId, out var next) && next.Until > _now()
            ? next.Data
            : _held.GetValueOrDefault(railId);
}
