using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public static class HarvestSchedule
{
    // Thời gian còn lại tối thiểu trước deadline để được phép phân công hoặc phân công lại nhiệm vụ thu hoạch.
    public const int MinimumMinutes = 15;

    // Ngưỡng thời gian còn lại trước deadline để xác định nhiệm vụ thu hoạch khẩn cấp.
    public const int UrgentMinutes = 30;

    // Thời gian dự phòng cho mỗi đợt thực hiện nhiệm vụ, chỉ tính một lần khi đánh giá khả năng xử lý của nhân viên.
    public const int BufferMinutes = 5;

    // Thời gian trung bình dự kiến để nhân viên kiểm tra, thu hoạch và cập nhật kết quả cho một con cua.
    public const int MinutesPerCrab = 5;

    // Xác nhận AI đóng cảnh báo nhưng không bắt đầu lại đồng hồ thu hoạch.
    public static DateTime? Deadline(IEnumerable<Alert> alerts, Crab crab, DateTime now)
    {
        var cycle = alerts.Where(x => x.CreatedAt >= crab.StockedAt && x.CreatedAt <= now &&
            (x.ReviewCrabId == null || x.ReviewCrabId == crab.Id)).ToList();
        var first = AiMoltingCycle.FirstOpenAlert(cycle, now);
        var confirmed = cycle.Where(x => x.ResolutionReason == "Molt confirmed")
            .Select(x => (DateTime?)x.CreatedAt).Max();
        if (confirmed.HasValue && (first == null || confirmed + AiMoltingCycle.Window > now && confirmed < first))
            first = confirmed;
        return first + AiMoltingCycle.Window;
    }

    // EDF: chỉ tính dự phòng một lần, giữ cả các việc cũ chưa có kết quả.
    public static bool Fits(IEnumerable<DateTime> deadlines, DateTime now)
    {
        var finish = now.AddMinutes(BufferMinutes);
        foreach (var deadline in deadlines.Order())
        {
            finish = finish.AddMinutes(MinutesPerCrab);
            if (finish > deadline) return false;
        }
        return true;
    }

    public static bool Expire(HarvestAssignmentLine line, DateTime now)
    {
        // Kết quả đã gửi đúng hạn vẫn được dùng khi Staff chốt phiếu sau đó.
        if (line.Outcome != null || line.MoltDeadlineUtc is not DateTime end || end > now ||
            line.Status is not (HarvestAssignmentLineStatus.Assigned or HarvestAssignmentLineStatus.Eligible or HarvestAssignmentLineStatus.InProgress))
            return false;
        line.Status = HarvestAssignmentLineStatus.Expired;
        line.ExpiredAtUtc = end;
        return true;
    }
}

public sealed partial class HarvestAssignmentService
{
    // Cho phép cố định giờ kiểm tra trong test để không lệch vài mili giây ở mốc 15 và 30 phút.
    private readonly TimeProvider _timeProvider;

    private async Task CheckScheduleAsync(Guid userId, IReadOnlyCollection<HarvestAssignmentLine> lines,
        bool confirmed, CancellationToken ct)
    {
        var incoming = lines.Where(x => x.MoltDeadlineUtc.HasValue).OrderBy(x => x.MoltDeadlineUtc).ToList();
        if (incoming.Count == 0) return;
        var tasks = await _uow.HarvestAssignments.FindAsync(x => x.AssignedToUserId == userId &&
            (x.Status == HarvestAssignmentStatus.Assigned || x.Status == HarvestAssignmentStatus.InProgress), ct);
        var ids = tasks.Select(x => x.Id).ToList();
        var pending = await _uow.HarvestAssignmentLines.FindAsync(x => ids.Contains(x.HarvestAssignmentId)
            && x.Outcome == null, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var deadlines = pending.Where(IsActiveLine).Where(x => x.MoltDeadlineUtc > now)
            .Select(x => x.MoltDeadlineUtc!.Value).ToList();
        var rejected = new List<string>();
        foreach (var line in incoming)
        {
            var end = line.MoltDeadlineUtc!.Value;
            if (end < now.AddMinutes(HarvestSchedule.MinimumMinutes) ||
                !HarvestSchedule.Fits(deadlines.Append(end), now))
                rejected.Add(line.BoxCode ?? line.CrabCode ?? line.CrabId.ToString());
            else deadlines.Add(end);
        }
        // Không tự ý giao một phần khi Manager chưa chọn lại.
        if (rejected.Count > 0)
            throw AppException.Conflict($"Không đủ thời gian. Bỏ chọn hoặc đổi người cho box {string.Join(", ", rejected)}.");
        if (!confirmed && incoming[0].MoltDeadlineUtc <= now.AddMinutes(HarvestSchedule.UrgentMinutes))
            throw AppException.Conflict("Cần xác nhận giao khẩn cấp vì còn tối đa 30 phút.");
    }
}
