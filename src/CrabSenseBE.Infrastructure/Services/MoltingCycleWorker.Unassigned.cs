using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Infrastructure.Services;

public sealed partial class MoltingCycleWorker
{
    private static async Task<bool> RemindUnassignedAsync(AppDbContext db, DateTime now, CancellationToken ct)
    {
        // Xác nhận AI không đặt lại đồng hồ. Bỏ qua cảnh báo sai và đã hết hạn.
        var since = now - AiMoltingCycle.Window;
        var alerts = await db.Alerts.AsNoTracking().Where(x =>
            x.IncidentType == "crab_molting" && x.SourceType == "Box" &&
            x.CreatedAt > since && x.CreatedAt <= now &&
            (x.Status == AlertStatus.Active || x.Status == AlertStatus.Acknowledged ||
             x.Status == AlertStatus.InProgress || x.ResolutionReason == "Molt confirmed"))
            .ToListAsync(ct);
        var byBox = alerts.Where(x => Guid.TryParse(x.SourceId, out _))
            .ToLookup(x => Guid.Parse(x.SourceId!));
        var boxIds = byBox.Select(g => g.Key).ToArray();
        if (boxIds.Length == 0) return false;

        // Đối chiếu vị trí hiện tại, loại cua đã giao hoặc đã xử lý trong chu kỳ.
        var candidates = await (from crab in db.Crabs.AsNoTracking()
            join box in db.Boxes on crab.BoxId equals box.Id
            join row in db.FarmingRows on box.FarmingRowId equals row.Id
            where boxIds.Contains(box.Id) && row.IsActive &&
                (crab.Status == CrabStatus.Alive || crab.Status == CrabStatus.Molting) &&
                !db.HarvestAssignmentLines.Any(l => l.CrabId == crab.Id &&
                    (l.Status == HarvestAssignmentLineStatus.Assigned ||
                     l.Status == HarvestAssignmentLineStatus.Eligible ||
                     l.Status == HarvestAssignmentLineStatus.InProgress ||
                     l.MoltDeadlineUtc > now && l.Outcome != null))
            select new { Crab = crab, BoxId = box.Id, BoxCode = box.Code, row.FarmingAreaId })
            .ToListAsync(ct);
        if (candidates.Count == 0) return false;

        var areas = candidates.Select(x => x.FarmingAreaId).Distinct().ToArray();
        var managers = (await (from link in db.FarmManagerAssignments
            join user in db.AppUsers on link.ManagerUserId equals user.Id
            where areas.Contains(link.FarmingAreaId) && user.IsActive && user.Role == UserRole.FarmManager
            select new { link.FarmingAreaId, user.Id }).Distinct().ToListAsync(ct))
            .ToLookup(x => x.FarmingAreaId, x => x.Id);

        // Dùng thông báo đã lưu để chống lặp sau khi khởi động lại, kể cả khi đã đọc.
        var sent = (await db.Notifications.AsNoTracking()
            .Where(n => n.TargetType == "harvest_candidate" && n.CreatedAt >= since)
            .Select(n => new { n.UserId, n.TargetId, n.AlertId, n.TypeCode }).ToListAsync(ct))
            .ToHashSet();
        var added = false;
        foreach (var item in candidates)
        {
            var cycle = byBox[item.BoxId].Where(x =>
                (x.FarmingAreaId == null || x.FarmingAreaId == item.FarmingAreaId) &&
                (x.ReviewCrabId == null || x.ReviewCrabId == item.Crab.Id)).ToList();
            if (HarvestSchedule.Deadline(cycle, item.Crab, now) is not DateTime end) continue;
            var left = end - now;
            if (left <= TimeSpan.Zero || left > TimeSpan.FromHours(1)) continue;
            var alert = cycle.First(x => x.CreatedAt + AiMoltingCycle.Window == end);
            // Chỉ gửi mức khẩn nhất, không gửi bù các mốc đã qua.
            var level = left.TotalMinutes < HarvestSchedule.MinimumMinutes ? 15 :
                left.TotalMinutes <= HarvestSchedule.UrgentMinutes ? 30 : 60;
            var type = $"harvest_unassigned_{level}";
            var action = level == 15 ? "Đã qua mốc phân công. Hãy kiểm tra và trực tiếp thu hoạch nếu còn kịp."
                : "Hãy phân công hoặc trực tiếp thu hoạch.";
            foreach (var manager in managers[item.FarmingAreaId])
            {
                if (!sent.Add(new { UserId = manager, TargetId = (Guid?)item.Crab.Id,
                    AlertId = (Guid?)alert.Id, TypeCode = (string?)type })) continue;
                // Lưu vào hộp thư Desktop cùng giao dịch với lần kiểm tra phân công.
                db.Notifications.Add(new Notification
                {
                    UserId = manager, TypeCode = type, AlertId = alert.Id,
                    TargetType = "harvest_candidate", TargetId = item.Crab.Id,
                    TargetAreaId = item.FarmingAreaId, Channel = "in_app", CreatedAt = now,
                    Title = level == 60 ? "Cua lột chưa được phân công" : "Khẩn cấp · Cua lột chưa được phân công",
                    Body = $"Box {item.BoxCode} · Cua {item.Crab.Code} còn {Math.Ceiling(left.TotalMinutes)} phút. {action}"
                });
                added = true;
            }
        }
        return added;
    }
}
