namespace CrabSenseBE.Application.Services;

public enum RailRole
{
    SystemAdmin,
    FarmAdmin,
    FarmManager,
    Staff
}

public readonly record struct RailPoint(decimal X, decimal Z);

public sealed record RailDecision(bool Ok, string Code);

public sealed class RailSlot
{
    public Guid BoxId { get; init; }
    public int Tier { get; init; }
    public int Column { get; init; }
    public bool Enabled { get; set; } = true;
    public bool Paused { get; set; }
    public string? PauseReason { get; set; }
    public decimal? StopX { get; set; }
    public decimal? StopZ { get; set; }
    public string StopStatus { get; set; } = "missing";
}

public sealed class CaptureAsk
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid BoxId { get; init; }
    public DateTime RequestedAt { get; init; }
    public DateTime ExpiresAt { get; init; }
    public string Status { get; set; } = "waiting";
}

public sealed class RailWork
{
    public string Kind { get; init; } = "";
    public Guid? BoxId { get; init; }
    public string Phase { get; set; } = "moving";
    public int Attempts { get; set; }
    public bool GapRecorded { get; set; }
}

/// <summary>
/// Luật khung ray chạy trên máy chủ, không gửi lệnh thẳng tới ESP.
/// RailDesk nạp và ghi lại trạng thái. Restore chỉ dành cho lần nạp đó.
/// </summary>
// 2026-11-30 23:39 (+07): điều khiển và thiết lập khung chuyển từ quản trị hệ thống sang quản trị viên trại.
public sealed class RailRig
{
    public const decimal SoftMarginMm = 10m;
    public const int MaxRetries = 2;
    public int CaptureRetries { get; set; } = MaxRetries;
    public static readonly TimeSpan ImmediateTtl = TimeSpan.FromMinutes(5);

    public bool IsHomed { get; private set; }
    public bool InError { get; private set; }
    public bool SchedulePaused { get; private set; }
    public bool GapOpen { get; private set; }
    // 2026-11-30 22:47 (+07): đang chỉnh tay (động cơ nhả lực) theo tin báo từ mạch.
    public bool MotorsReleased { get; set; }
    public const string ReleasedMessage = "Khung đang chỉnh tay. Khóa động cơ trước khi điều khiển.";
    public decimal MaxX { get; private set; }
    public decimal MaxZ { get; private set; }
    public RailWork? Current { get; private set; }
    public List<RailSlot> Slots { get; } = new();
    public List<CaptureAsk> Waiting { get; } = new();
    public string RoundKey { get; private set; } = "";
    // 2026-11-29 19:25 (+07): nhớ độ dài cửa sổ đang theo để biết lúc nào nó hết giờ thật.
    public const int DefaultWindowMinutes = 15;
    public int RoundMinutes { get; private set; } = DefaultWindowMinutes;
    public Guid? RoundLast { get; private set; }
    // 2026-11-30 00:55 (+07): nhớ trạng thái lúc nạp, chỉ ghi lại yêu cầu chụp có đổi trạng thái.
    public Dictionary<Guid, string> LoadedAskStatus { get; } = new();

    internal void Restore(
        bool homed,
        bool error,
        bool paused,
        bool gap,
        decimal maxX,
        decimal maxZ,
        RailWork? current,
        IEnumerable<RailSlot> slots,
        IEnumerable<CaptureAsk> waiting)
    {
        IsHomed = homed;
        InError = error;
        SchedulePaused = paused;
        GapOpen = gap;
        MaxX = maxX;
        MaxZ = maxZ;
        Current = current;
        Slots.Clear();
        Slots.AddRange(slots);
        var asks = waiting.ToList();
        Waiting.Clear();
        Waiting.AddRange(asks);
        LoadedAskStatus.Clear();
        foreach (var ask in asks)
            LoadedAskStatus[ask.Id] = ask.Status;
    }

    // 2026-11-29 20:15 (+07): nội suy theo đúng số tầng, số cột của giá. Trước đây cố định 3 tầng 2 cột.
    public static RailPoint Interpolate(
        RailPoint topLeft, RailPoint topRight, RailPoint bottomLeft, int column, int tier,
        int tiers = 3, int columns = 2)
    {
        var c = columns > 1 ? (decimal)column / (columns - 1) : 0m;
        var r = tiers > 1 ? (decimal)tier / (tiers - 1) : 0m;
        return new RailPoint(
            Math.Round(topLeft.X + c * (topRight.X - topLeft.X) + r * (bottomLeft.X - topLeft.X), 2),
            Math.Round(topLeft.Z + c * (topRight.Z - topLeft.Z) + r * (bottomLeft.Z - topLeft.Z), 2));
    }

    /// <summary>Mạch báo đã về gốc xong.</summary>
    public void Home()
    {
        MarkAsk(Current?.BoxId, "cancelled");
        IsHomed = true;
        InError = false;
        MotorsReleased = false;
        GapOpen = false;
        Current = null;
        RoundLast = null;
    }

    // 2026-11-29 20:15 (+07): lệnh về gốc nay là một việc gửi xuống mạch. Khung chỉ được coi là
    // đã về gốc khi mạch báo xong. Việc đang chạy bị hủy, vì hiệu chuẩn được ưu tiên (BR-79).
    public RailDecision RequestHome(RailRole role)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        if (MotorsReleased)
            return new RailDecision(false, ReleasedMessage);
        if (Current?.Kind == "home")
            return new RailDecision(true, "BR-74");
        MarkAsk(Current?.BoxId, "cancelled");
        IsHomed = false;
        RoundLast = null;
        Current = new RailWork { Kind = "home" };
        return new RailDecision(true, "BR-74");
    }

    // 2026-11-30 17:07 (+07): đặt gốc tại vị trí hiện tại, dùng sau khi mất mạng, mất điện hoặc lỗi.
    public RailDecision RequestSetZero(RailRole role)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        if (Current != null)
            return new RailDecision(false, "BR-78");
        IsHomed = false;
        RoundLast = null;
        Current = new RailWork { Kind = "setzero" };
        return new RailDecision(true, "BR-74");
    }

    // 2026-11-30 22:47 (+07): chỉnh tay. Nhả động cơ chỉ khi khung đang rảnh. Gốc chỉ mất khi mạch báo đã nhả.
    public RailDecision RequestRelease(RailRole role) => RequestMotorMode(role, "release");

    public RailDecision RequestHold(RailRole role) => RequestMotorMode(role, "hold");

    public RailDecision RequestLimitSwitches(RailRole role, string action)
    {
        if (action is not ("on" or "off"))
            return new RailDecision(false, "bad_request");
        return RequestMotorMode(role, "limits_" + action);
    }

    public RailDecision FinishLimitSwitches()
    {
        if (Current?.Kind is not ("limits_on" or "limits_off"))
            return new RailDecision(false, "BR-78");
        Current = null;
        return new RailDecision(true, "limits_applied");
    }

    private RailDecision RequestMotorMode(RailRole role, string kind)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        if (Current != null)
            return new RailDecision(false, "BR-78");
        Current = new RailWork { Kind = kind };
        return new RailDecision(true, "BR-74");
    }

    /// <summary>Mạch đang nhả động cơ: vị trí không còn đúng, lượt chụp dở bị bỏ.</summary>
    public RailDecision NoteReleased()
    {
        MotorsReleased = true;
        var asked = Current?.Kind == "release";
        if (asked)
            Current = null;
        LoseOrigin();
        return new RailDecision(true, asked ? "released" : "unhomed");
    }

    /// <summary>Mạch đã giữ lực trở lại. Vẫn chưa có gốc cho tới khi đặt gốc.</summary>
    public RailDecision NoteLocked()
    {
        MotorsReleased = false;
        if (Current?.Kind != "hold")
            return new RailDecision(true, "synced");
        Current = null;
        return new RailDecision(true, "locked");
    }

    // 2026-11-30 23:39 (+07): quản trị hệ thống tạm khóa khung của trại: bỏ việc đang chạy, yêu cầu đang chờ và cửa sổ lịch.
    public void Suspend()
    {
        MarkAsk(Current?.BoxId, "cancelled");
        foreach (var ask in Waiting.Where(w => w.Status is "waiting" or "makeup-waiting"))
            ask.Status = ask.Status == "makeup-waiting" ? "makeup-cancelled" : "cancelled";
        Current = null;
        RoundKey = "";
        RoundMinutes = DefaultWindowMinutes;
        RoundLast = null;
    }

    /// <summary>Bỏ việc đang chạy mà không đụng tới gốc.</summary>
    public void AbandonCurrent() => Current = null;

    // 2026-11-30 17:07 (+07): mạch báo đã mất gốc. Lượt chụp chưa tới hộp bị bỏ vì không còn tọa độ đúng.
    // Lượt đã dừng đúng hộp vẫn chờ ảnh. Việc chạy tay và đặt gốc giữ nguyên.
    public RailDecision LoseOrigin()
    {
        IsHomed = false;
        RoundLast = null;
        if (Current is { BoxId: not null } && Current.Phase != "stopped")
        {
            MarkAsk(Current.BoxId, "failed");
            Current = null;
        }
        // 2026-12-01 10:33 (+07): mất gốc thì điểm đến đang chờ không còn đúng, bỏ luôn.
        if (Current?.Kind == "goto")
            Current = null;
        return new RailDecision(true, "unhomed");
    }

    public RailDecision FinishHome()
    {
        if (Current?.Kind is not ("home" or "setzero"))
            return new RailDecision(false, "BR-78");
        Home();
        return new RailDecision(true, "homed");
    }

    public RailDecision FinishManual()
    {
        if (Current?.Kind is not ("manual" or "goto"))
            return new RailDecision(false, "BR-78");
        Current = null;
        return new RailDecision(true, "moved");
    }

    public void RememberWindow(string key, int minutes = DefaultWindowMinutes)
    {
        RoundKey = key;
        RoundMinutes = minutes;
    }

    public void LoadRound(string? stored)
    {
        RoundKey = "";
        RoundMinutes = DefaultWindowMinutes;
        RoundLast = null;
        if (string.IsNullOrEmpty(stored))
            return;
        var bar = stored.IndexOf('|');
        RoundKey = bar < 0 ? stored : stored[..bar];
        // Chuỗi của bản cũ có mã hộp sau dấu gạch đứng. Không đọc được số thì coi là 15 phút.
        if (bar >= 0 && int.TryParse(stored[(bar + 1)..], out var minutes) && minutes > 0)
            RoundMinutes = minutes;
    }

    // Lưu "khóa", hoặc "khóa|số phút" khi cửa sổ gộp không dài đúng 15 phút.
    public string ExportRound()
        => RoundMinutes == DefaultWindowMinutes ? RoundKey : RoundKey + "|" + RoundMinutes;

    public RailDecision SetLimits(RailRole role, decimal maxX, decimal maxZ)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        if (maxX <= SoftMarginMm * 2 || maxZ <= SoftMarginMm * 2)
            return new RailDecision(false, "BR-75");

        MaxX = maxX;
        MaxZ = maxZ;
        // 2026-12-01 20:01 (+07): chỉ hộp có điểm dừng nằm ngoài vùng mới phải kiểm lại, và khi đó mới dừng lịch.
        // Trước đây áp dụng vùng (kể cả không đổi số) là mọi hộp thành cần kiểm tra, không chạy lịch được.
        foreach (var slot in Slots)
        {
            if (slot.StopX is decimal x && slot.StopZ is decimal z && !InsideSoftLimit(new RailPoint(x, z)))
            {
                slot.StopStatus = "needs_check";
                SchedulePaused = true;
            }
        }
        return new RailDecision(true, "BR-76");
    }

    public RailDecision NoteLayout(RailRole role)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-87");
        foreach (var slot in Slots)
            slot.StopStatus = "needs_check";
        return new RailDecision(true, "BR-76");
    }

    public RailDecision SetEnabled(RailRole role, Guid boxId, bool enabled)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-87");
        var slot = Slots.FirstOrDefault(s => s.BoxId == boxId);
        if (slot == null)
            return new RailDecision(false, "BR-87");
        slot.Enabled = enabled;
        return new RailDecision(true, "BR-87");
    }

    public RailDecision FillFromCorners(RailRole role, int tiers = 3, int columns = 2)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        var topLeft = Corner(0, 0);
        var topRight = Corner(0, columns - 1);
        var bottomLeft = Corner(tiers - 1, 0);
        // 2026-11-29 20:15 (+07): ba ô góc phải đang hợp lệ, không dùng điểm cũ chờ kiểm tra (BR-76).
        if (!Usable(topLeft) || !Usable(topRight) || !Usable(bottomLeft))
            return new RailDecision(false, "BR-88");
        var points = new List<(RailSlot Slot, RailPoint Point)>();
        foreach (var slot in Slots)
        {
            var point = Interpolate(
                new RailPoint(topLeft!.StopX!.Value, topLeft.StopZ!.Value),
                new RailPoint(topRight!.StopX!.Value, topRight.StopZ!.Value),
                new RailPoint(bottomLeft!.StopX!.Value, bottomLeft.StopZ!.Value),
                slot.Column,
                slot.Tier,
                tiers,
                columns);
            if (!InsideSoftLimit(point))
                return new RailDecision(false, "BR-75");
            points.Add((slot, point));
        }
        foreach (var (slot, point) in points)
        {
            slot.StopX = point.X;
            slot.StopZ = point.Z;
            slot.StopStatus = "valid";
        }
        return new RailDecision(true, "BR-75");
    }

    public RailDecision Cancel(RailRole role)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        if (Current == null)
            return new RailDecision(true, "BR-79");
        MarkAsk(Current.BoxId, "cancelled");
        Current = null;
        return new RailDecision(true, "BR-79");
    }

    public RailDecision CancelAsk(RailRole role, Guid askId)
    {
        if (role != RailRole.FarmManager)
            return new RailDecision(false, "BR-83");
        var ask = Waiting.FirstOrDefault(w => w.Id == askId && w.Status == "waiting");
        if (ask == null)
            return new RailDecision(false, "BR-82");
        // 2026-11-30 00:55 (+07): giữ lại yêu cầu và ghi "đã hủy" để màn hình còn xem được. Trước đây xóa hẳn.
        ask.Status = "cancelled";
        return new RailDecision(true, "BR-81");
    }

    public RailDecision AssignSlot(RailRole role, RailSlot slot)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-87");
        if (Slots.Any(s => s.BoxId == slot.BoxId || (s.Tier == slot.Tier && s.Column == slot.Column)))
            return new RailDecision(false, "BR-87");
        Slots.Add(slot);
        return new RailDecision(true, "BR-87");
    }

    public RailDecision MoveSlot(RailRole role, Guid boxId, int tier, int column)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-87");
        var slot = Slots.FirstOrDefault(s => s.BoxId == boxId);
        if (slot == null)
            return new RailDecision(false, "BR-88");
        if (Slots.Any(s => s != slot && s.Tier == tier && s.Column == column))
            return new RailDecision(false, "BR-87");
        var updated = new RailSlot
        {
            BoxId = slot.BoxId,
            Tier = tier,
            Column = column,
            Enabled = slot.Enabled,
            Paused = slot.Paused,
            PauseReason = slot.PauseReason,
            StopX = slot.StopX,
            StopZ = slot.StopZ,
            StopStatus = "needs_check"
        };
        Slots.Remove(slot);
        Slots.Add(updated);
        return new RailDecision(true, "BR-88");
    }

    // 2026-11-29 20:15 (+07): gỡ hộp khỏi ô. Đang chạy tới hộp đó thì không gỡ.
    public RailDecision RemoveSlot(RailRole role, Guid boxId)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-87");
        var slot = Slots.FirstOrDefault(s => s.BoxId == boxId);
        if (slot == null)
            return new RailDecision(false, "BR-87");
        if (Current?.BoxId == boxId)
            return new RailDecision(false, "BR-78");
        foreach (var ask in Waiting.Where(w => w.BoxId == boxId && w.Status is "waiting" or "makeup-waiting"))
            ask.Status = ask.Status == "makeup-waiting" ? "makeup-cancelled" : "cancelled";
        Slots.Remove(slot);
        return new RailDecision(true, "BR-87");
    }

    public RailDecision ConfirmStop(RailRole role, Guid boxId, decimal x, decimal z)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        var slot = Slots.FirstOrDefault(s => s.BoxId == boxId);
        if (slot == null)
            return new RailDecision(false, "BR-88");
        if (!InsideSoftLimit(new RailPoint(x, z)))
            return new RailDecision(false, "BR-75");
        slot.StopX = x;
        slot.StopZ = z;
        slot.StopStatus = "valid";
        return new RailDecision(true, "BR-75");
    }

    public RailDecision ClearStop(RailRole role, Guid boxId)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        var slot = Slots.FirstOrDefault(s => s.BoxId == boxId);
        if (slot == null)
            return new RailDecision(false, "BR-88");
        if (Current?.BoxId == boxId)
            return new RailDecision(false, "BR-78");
        slot.StopX = null;
        slot.StopZ = null;
        slot.StopStatus = "missing";
        return new RailDecision(true, "BR-75");
    }

    public RailDecision ResumeSchedule(RailRole role)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        SchedulePaused = false;
        return new RailDecision(true, "BR-76");
    }

    // 2026-12-01 19:10 (+07): "Chạy lịch ngay" và "Dừng lịch". Lượt mở tay có khóa "now:giờ mở"; lượt bị dừng
    // được đánh dấu "stopped:" để cho lịch chạy lại cũng không mở lại lượt đó.
    public const string ManualRound = "now:";
    public const string StoppedRound = "stopped:";
    public const string PausedMessage = "Lịch đang dừng. Bấm \"Cho lịch chạy lại\" trước.";
    public const string NoScheduledBoxMessage = "Chưa có hộp nào được chụp theo lịch (hộp phải đang bật và có điểm dừng hợp lệ).";

    public RailDecision RunScheduleNow(RailRole role, string openedAt)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        if (MotorsReleased)
            return new RailDecision(false, ReleasedMessage);
        if (SchedulePaused)
            return new RailDecision(false, PausedMessage);
        if (Current != null)
            return new RailDecision(false, "BR-78");
        if (!IsHomed || InError)
            return new RailDecision(false, "BR-74");
        if (ScheduledBoxes().Count == 0)
            return new RailDecision(false, NoScheduledBoxMessage);
        RememberWindow(ManualRound + openedAt);
        RoundLast = null;
        return new RailDecision(true, "BR-79");
    }

    /// <summary>Tạm dừng lịch, bỏ lượt đang mở và hộp đang chụp theo lịch. Việc khác giữ nguyên.</summary>
    public RailDecision StopSchedule(RailRole role)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        SchedulePaused = true;
        if (RoundKey.Length > 0 && !RoundKey.StartsWith("gap:") && !RoundKey.StartsWith(StoppedRound))
            RoundKey = StoppedRound + RoundKey;
        if (Current?.Kind is "scheduled" or "makeup")
            Current = null;
        foreach (var ask in Waiting.Where(w => w.Status == "makeup-waiting"))
            ask.Status = "makeup-cancelled";
        return new RailDecision(true, "BR-79");
    }

    public RailDecision PauseBox(RailRole role, Guid boxId, bool paused, string? reason)
    {
        if (role != RailRole.FarmManager)
            return new RailDecision(false, "BR-89");
        if (paused && string.IsNullOrWhiteSpace(reason))
            return new RailDecision(false, "BR-89");
        var slot = Slots.FirstOrDefault(s => s.BoxId == boxId);
        if (slot == null)
            return new RailDecision(false, "BR-89");
        slot.Paused = paused;
        slot.PauseReason = paused ? reason!.Trim() : null;
        return new RailDecision(true, "BR-89");
    }

    public RailDecision ManualMove(RailRole role)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        if (MotorsReleased)
            return new RailDecision(false, ReleasedMessage);
        if (Current != null)
            return new RailDecision(false, "BR-78");
        Current = new RailWork { Kind = "manual" };
        return new RailDecision(true, "BR-79");
    }

    // 2026-12-01 10:33 (+07): đưa camera thẳng tới một điểm. Cần đã đặt gốc và điểm nằm trong giới hạn mềm.
    public RailDecision PointMove(RailRole role, RailPoint target)
    {
        if (role != RailRole.FarmAdmin)
            return new RailDecision(false, "BR-73");
        if (MotorsReleased)
            return new RailDecision(false, ReleasedMessage);
        if (Current != null)
            return new RailDecision(false, "BR-78");
        if (!IsHomed || InError)
            return new RailDecision(false, "BR-74");
        if (!InsideSoftLimit(target))
            return new RailDecision(false, "BR-75");
        Current = new RailWork { Kind = "goto" };
        return new RailDecision(true, "BR-79");
    }

    public RailDecision RequestImmediate(RailRole role, Guid boxId, DateTime now)
    {
        if (role != RailRole.FarmManager)
            return new RailDecision(false, "BR-83");
        var slot = Slots.FirstOrDefault(s => s.BoxId == boxId);
        if (slot == null || !slot.Enabled)
            return new RailDecision(false, "BR-90");
        if (slot.StopStatus != "valid")
            return new RailDecision(false, "BR-88");

        ExpireWaiting(now);
        var existing = Waiting.FirstOrDefault(w => w.BoxId == boxId && w.Status == "waiting");
        if (existing != null)
            return new RailDecision(true, "BR-81");

        Waiting.Add(new CaptureAsk
        {
            BoxId = boxId,
            RequestedAt = now,
            ExpiresAt = now + ImmediateTtl
        });
        return new RailDecision(true, "BR-82");
    }

    public IReadOnlyList<RailSlot> ScheduledBoxes()
    {
        if (SchedulePaused)
            return Array.Empty<RailSlot>();
        return Slots.Where(s => s.Enabled && !s.Paused && s.StopStatus == "valid")
            .OrderBy(s => s.Tier).ThenBy(s => s.Column).ToList();
    }

    public RailDecision StartNext(DateTime now, bool scheduleOpen = true, IReadOnlyCollection<Guid>? visited = null)
        => StartNext(now, scheduleOpen, visited, null);

    internal RailDecision StartNext(DateTime now, bool scheduleOpen, IReadOnlyCollection<Guid>? visited,
        IReadOnlySet<Guid>? occupied)
    {
        // 2026-11-30 00:55 (+07): quá 5 phút thì hết hạn kể cả khi khung đang bận hoặc chưa về gốc (BR-82).
        ExpireWaiting(now);
        if (Current != null)
            return new RailDecision(false, "BR-78");
        if (!IsHomed || InError)
            return new RailDecision(false, "BR-74");

        var scheduled = ScheduledBoxes().Where(s => occupied?.Contains(s.BoxId) != false).ToList();
        var validMakeupBoxes = scheduled.Select(s => s.BoxId).ToHashSet();
        foreach (var stale in Waiting.Where(w => w.Status == "makeup-waiting"
            && !SchedulePaused && !validMakeupBoxes.Contains(w.BoxId)))
            stale.Status = "makeup-cancelled";
        var ask = Waiting.Where(w => w.Status == "waiting"
                || (!SchedulePaused && w.Status == "makeup-waiting"))
            .OrderBy(w => w.RequestedAt).FirstOrDefault();
        if (ask != null)
        {
            var makeup = ask.Status == "makeup-waiting";
            ask.Status = makeup ? "makeup-moving" : "moving";
            Current = new RailWork { Kind = makeup ? "makeup" : "immediate", BoxId = ask.BoxId };
            return new RailDecision(true, "BR-79");
        }

        if (!scheduleOpen)
            return new RailDecision(false, "BR-90");
        var seen = visited as IReadOnlySet<Guid> ?? (visited == null ? null : new HashSet<Guid>(visited));
        var box = scheduled.FirstOrDefault(s => seen?.Contains(s.BoxId) != true);
        if (box == null)
            return new RailDecision(false, "BR-90");
        RoundLast = box.BoxId;
        Current = new RailWork { Kind = "scheduled", BoxId = box.BoxId, Phase = "moving" };
        return new RailDecision(true, "BR-79");
    }

    // 2026-12-03 17:50 (+07): xong vòng chụp theo lịch thì đưa camera về điểm (0, 0). Dùng việc "goto", không dùng "home":
    // về gốc đặt lại mốc LastHomedAt nên vòng lịch bị đếm lại từ đầu và chụp lại cả vòng.
    internal const string ReturnHomeCode = "return-home";

    public RailDecision StartReturnToOrigin()
    {
        if (Current != null || !IsHomed || InError || MotorsReleased || SchedulePaused)
            return new RailDecision(false, "BR-78");
        Current = new RailWork { Kind = "home" };
        return new RailDecision(true, ReturnHomeCode);
    }

    public void DropUnfinishedJob()
    {
        MarkAsk(Current?.BoxId, "unknown");
        Current = null;
        IsHomed = false;
    }

    public void DropStoppedWithoutImage()
    {
        MarkAsk(Current?.BoxId, "failed");
        GapOpen = true;
        Current = null;
    }

    public RailDecision MarkStoppedAtBox()
    {
        if (Current?.BoxId == null)
            return new RailDecision(false, "BR-77");
        Current.Phase = "stopped";
        // 2026-11-30 00:55 (+07): đã tới hộp thì yêu cầu chụp ngay chuyển sang "đang chụp".
        if (Current.Kind is "immediate" or "makeup")
            MarkAsk(Current.BoxId, "capturing");
        return new RailDecision(true, "BR-77");
    }

    public RailDecision AcceptImage(Guid boxId)
    {
        if (Current == null || Current.BoxId != boxId || Current.Phase != "stopped")
            return new RailDecision(false, "BR-77");
        MarkAsk(boxId, "done");
        Current = null;
        return new RailDecision(true, "BR-77");
    }

    public RailDecision FailCapture()
    {
        if (Current == null)
            return new RailDecision(false, "BR-84");
        // 2026-11-29 20:15 (+07): về gốc hoặc di chuyển tay bị lỗi thì kết thúc luôn, không thử lại
        // và không ghi hụt ảnh.
        if (Current.BoxId == null)
        {
            Current = null;
            return new RailDecision(true, "failed");
        }
        Current.Attempts++;
        if (Current.Attempts <= CaptureRetries)
            return new RailDecision(true, "BR-84");
        GapOpen = true;
        MarkAsk(Current.BoxId, "failed");
        Current = null;
        return new RailDecision(false, "BR-84");
    }

    public RailDecision MotionFault(bool preserveOrigin = false)
    {
        InError = true;
        if (!preserveOrigin) IsHomed = false;
        MarkAsk(Current?.BoxId, "failed");
        Current = null;
        return new RailDecision(false, "BR-85");
    }

    public RailDecision KioskLostServer()
    {
        MarkAsk(Current?.BoxId, "failed");
        Current = null;
        IsHomed = false;
        SchedulePaused = true;
        return new RailDecision(true, "BR-86");
    }

    public bool InsideSoftLimit(RailPoint point)
    {
        return point.X >= 0 && point.Z >= 0 && point.X <= MaxX && point.Z <= MaxZ;
    }

    private RailSlot? Corner(int tier, int column)
        => Slots.FirstOrDefault(s => s.Tier == tier && s.Column == column);

    private static bool Usable(RailSlot? slot)
        => slot is { StopStatus: "valid", StopX: not null, StopZ: not null };

    private void MarkAsk(Guid? boxId, string status)
    {
        if (boxId is not Guid id)
            return;
        var ask = Waiting.FirstOrDefault(w => w.BoxId == id
            && w.Status is "moving" or "capturing" or "makeup-moving" or "makeup-capturing");
        if (ask != null)
            ask.Status = ask.Status.StartsWith("makeup-", StringComparison.Ordinal)
                ? "makeup-" + status : status;
    }

    // 2026-11-30 00:55 (+07): yêu cầu quá hạn ghi "hết hạn" (trước đây ghi "chưa rõ"). Trả về true nếu có đổi.
    public bool ExpireWaiting(DateTime now)
    {
        var late = Waiting.Where(w => w.Status == "waiting" && now > w.ExpiresAt).ToList();
        foreach (var ask in late)
            ask.Status = "expired";
        return late.Count > 0;
    }
}
