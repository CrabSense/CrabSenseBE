using System.Collections.Concurrent;

namespace CrabSenseBE.Application.Services;

public sealed record RailFrame(byte[] Jpeg, DateTime TakenAt);

// 2026-11-30 23:00 (+07): hình camera khung ray đang thấy, để chỉnh điểm dừng. Chỉ giữ trong bộ nhớ máy chủ,
// không ghi xuống đĩa hay cơ sở dữ liệu. Chỉ nhận hình khi đang có người xem.
public sealed class RailPreviewStore
{
    /// <summary>Tiêu đề trả cho kiosk khi cần gửi hình.</summary>
    public const string WantedHeader = "X-Rail-Preview";
    public const int MaxBytes = 4 * 1024 * 1024;
    public static readonly TimeSpan WantedFor = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<Guid, DateTime> _wanted = new();
    private readonly ConcurrentDictionary<Guid, RailFrame> _frames = new();
    private readonly Func<DateTime> _now;

    public RailPreviewStore() : this(() => DateTime.UtcNow)
    {
    }

    public RailPreviewStore(Func<DateTime> now) => _now = now;

    /// <summary>Có người đang xem khung này.</summary>
    public void Ask(Guid railId) => _wanted[railId] = _now() + WantedFor;

    public bool AnyWanted => _wanted.Keys.Any(Wanted);

    public bool Wanted(Guid railId)
    {
        if (!_wanted.TryGetValue(railId, out var until))
            return false;
        if (until > _now())
            return true;
        _wanted.TryRemove(railId, out _);
        _frames.TryRemove(railId, out _);
        return false;
    }

    /// <summary>Trả false khi không còn ai xem: hình bị bỏ.</summary>
    public bool Put(Guid railId, byte[] jpeg)
    {
        if (!Wanted(railId))
            return false;
        _frames[railId] = new RailFrame(jpeg, _now());
        return true;
    }

    /// <summary>null khi chưa có hình hoặc hình đã cũ.</summary>
    public RailFrame? Latest(Guid railId)
        => _frames.TryGetValue(railId, out var frame) && _now() - frame.TakenAt <= FreshFor ? frame : null;

    public static bool IsJpeg(ReadOnlySpan<byte> bytes)
        => bytes.Length > 4 && bytes[0] == 0xFF && bytes[1] == 0xD8
           && bytes[^2] == 0xFF && bytes[^1] == 0xD9;
}
