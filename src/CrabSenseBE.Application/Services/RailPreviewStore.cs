using System.Collections.Concurrent;
using System.Security.Cryptography;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;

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

    // The Kiosk's preview response has no RunId. Only accept one frame after a new
    // idle poll at the confirmed stop. Keep this separate from the live-view cache.
    private sealed class Visit(Guid runId, RailPreviewTarget target, DateTime expires)
    {
        public Guid RunId { get; } = runId;
        public RailPreviewTarget Target { get; } = target;
        public DateTime Expires { get; set; } = expires;
        public bool Armed { get; set; }
        public bool Polled { get; set; }
        public RailFrame? Frame { get; set; }
    }

    private readonly Dictionary<Guid, Visit> _visits = new();

    // Keep only fingerprints of the two most recent frames actually delivered
    // to this operator. Never retain the JPEG to run a later comparison.
    private sealed record Stamp(Guid Run, RailPreviewTarget Target, byte[] Digest,
        Guid? CrabId, DateTime TakenAt, bool Molt = false);
    private readonly ConcurrentDictionary<(Guid Rail, Guid User, Guid Box), (Stamp? Before, Stamp Latest)> _recent = new();

    internal void MarkDelivered(Guid railId, Guid userId, Guid runId, RailPreviewTarget target, byte[] jpeg,
        Guid? crabId = null, DateTime? takenAt = null)
    {
        var stamp = new Stamp(runId, target, SHA256.HashData(jpeg), crabId, takenAt ?? _now());
        // A retry of the ready poll is still the same exposure, not a new scan.
        _recent.AddOrUpdate((railId, userId, target.BoxId), (null, stamp),
            (_, pair) => pair.Latest.Run == runId || pair.Latest.TakenAt > stamp.TakenAt
                ? pair
                : (pair.Latest.Target == target && pair.Latest.CrabId == crabId ? pair.Latest : null, stamp));
    }

    // Only the operator who saw these frames can see the temporary flag. A later
    // delivery supersedes a slow comparison, even if both use the same slot.
    internal void RecordComparison(Guid railId, Guid userId, RailPreviewPair pair, PreviewMoltResult result)
    {
        var key = (railId, userId, pair.BoxId);
        if (!_recent.TryGetValue(key, out var frames) || frames.Before?.Run != pair.PreviousRunId
            || frames.Latest.Run != pair.CurrentRunId || frames.Latest.CrabId == null) return;
        var molt = result.Decision is "newMolt" or "stillMolt";
        _recent.TryUpdate(key, (frames.Before, frames.Latest with { Molt = molt }), frames);
    }

    internal sealed record MoltPreview(Guid CrabId, DateTime Since, DateTime TakenAt, int Tier, int Column);

    internal Dictionary<Guid, MoltPreview> MoltPreviews(Guid userId)
    {
        var cutoff = _now() - AiMoltingCycle.Window;
        var result = new Dictionary<Guid, MoltPreview>();
        foreach (var (key, frames) in _recent)
        {
            var latest = frames.Latest;
            if (key.User != userId || !latest.Molt || latest.TakenAt <= cutoff
                || (result.TryGetValue(key.Box, out var other) && other.TakenAt >= latest.TakenAt)
                || latest.CrabId is not Guid crabId || frames.Before == null) continue;
            result[key.Box] = new(crabId, frames.Before.TakenAt, latest.TakenAt,
                latest.Target.Tier, latest.Target.Column);
        }
        return result;
    }

    internal RailPreviewTarget? MatchedTarget(Guid railId, Guid userId, RailPreviewPair pair)
        => _recent.TryGetValue((railId, userId, pair.BoxId), out var frames)
           && frames.Before?.Run == pair.PreviousRunId && frames.Latest.Run == pair.CurrentRunId
           && frames.Latest.Target.LastHomedAt == pair.LastHomedAt
           && frames.Before.Digest.AsSpan().SequenceEqual(SHA256.HashData(pair.Previous))
           && frames.Latest.Digest.AsSpan().SequenceEqual(SHA256.HashData(pair.Current))
            ? frames.Latest.Target : null;

    internal bool TryBeginVisit(Guid railId, Guid runId, RailPreviewTarget target)
    {
        lock (_visits)
        {
            if (_visits.TryGetValue(railId, out var current) && current.Expires > _now()) return false;
            _visits[railId] = new(runId, target, _now().AddSeconds(30));
            return true;
        }
    }

    internal RailPreviewTarget? Target(Guid railId, Guid runId)
    {
        lock (_visits)
        {
            if (!_visits.TryGetValue(railId, out var visit) || visit.RunId != runId || visit.Expires <= _now())
                return null;
            visit.Expires = _now().AddSeconds(30);
            return visit.Target;
        }
    }

    internal RailFrame? RequestVisitFrame(Guid railId, Guid runId)
    {
        lock (_visits)
        {
            if (!_visits.TryGetValue(railId, out var visit) || visit.RunId != runId) return null;
            visit.Armed = true;
            if (visit.Frame != null) _visits.Remove(railId);
            return visit.Frame;
        }
    }

    public bool OnJobPoll(Guid railId, bool idle)
    {
        lock (_visits)
        {
            if (idle && _visits.TryGetValue(railId, out var visit)
                && visit.Armed && visit.Frame == null && visit.Expires > _now())
            {
                visit.Polled = true;
                return true;
            }
        }
        return Wanted(railId);
    }

    internal void EndVisit(Guid railId, Guid runId)
    {
        lock (_visits)
        {
            if (_visits.TryGetValue(railId, out var visit) && visit.RunId == runId)
                _visits.Remove(railId);
        }
    }

    public RailPreviewStore() : this(() => DateTime.UtcNow)
    {
    }

    public RailPreviewStore(Func<DateTime> now) => _now = now;

    /// <summary>Có người đang xem khung này.</summary>
    public void Ask(Guid railId) => _wanted[railId] = _now() + WantedFor;

    public bool AnyWanted
    {
        get
        {
            lock (_visits)
            {
                var now = _now();
                foreach (var pair in _visits)
                    if (pair.Value.Expires <= now) _visits.Remove(pair.Key);
                return _visits.Values.Any(v => v.Armed && v.Frame == null) || _wanted.Keys.Any(Wanted);
            }
        }
    }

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
        var frame = new RailFrame(jpeg, _now());
        var live = Wanted(railId);
        if (live) _frames[railId] = frame;
        lock (_visits)
        {
            if (!_visits.TryGetValue(railId, out var visit) || !visit.Polled
                || visit.Frame != null || visit.Expires <= _now()) return live;
            visit.Frame = frame;
            return true;
        }
    }

    /// <summary>null khi chưa có hình hoặc hình đã cũ.</summary>
    public RailFrame? Latest(Guid railId)
        => _frames.TryGetValue(railId, out var frame) && _now() - frame.TakenAt <= FreshFor ? frame : null;

    public static bool IsJpeg(ReadOnlySpan<byte> bytes)
        => bytes.Length > 4 && bytes[0] == 0xFF && bytes[1] == 0xD8
           && bytes[^2] == 0xFF && bytes[^1] == 0xD9;
}
