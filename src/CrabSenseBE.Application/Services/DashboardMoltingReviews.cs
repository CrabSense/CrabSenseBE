using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

/// <summary>Read-only view of the Manager's review window for a Farm Administrator.</summary>
internal sealed class DashboardMoltingReviews(IUnitOfWork uow, HashSet<Guid> areas, DateTime now)
{
    private readonly Guid[] _areaIds = areas.ToArray();
    private const string Incident = "crab_molting";
    private const string ExpiredReason = "Molting confirmation window expired";
    private DateTime Today => now.AddHours(7).Date.AddHours(-7);
    private IQueryable<Alert> Scoped => uow.Alerts.Query().AsNoTracking().Where(a =>
        a.IncidentType == Incident && a.FarmingAreaId.HasValue && _areaIds.Contains(a.FarmingAreaId.Value));

    internal bool IsUrgent(MoltingReviewItemDto item) => item.ReviewStatus == "Pending"
        && item.ReviewExpiresAt <= now.AddMinutes(HarvestSchedule.UrgentMinutes);

    public async Task<MoltingReviewPageDto> ReadAsync(int page, int pageSize, CancellationToken ct,
        IReadOnlyList<Alert>? overviewAlerts = null, string status = "pending", Guid? rowId = null)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100 ||
            status is not ("pending" or "urgent" or "expiredToday" or "reviewedToday" or "unverified"))
            throw AppException.BadRequest("Bộ lọc hoặc phân trang không hợp lệ.");

        string? rowCode = null;
        if (rowId.HasValue)
        {
            var rows = await uow.FarmingRows.Query()
                .Where(r => r.Id == rowId && _areaIds.Contains(r.FarmingAreaId))
                .Select(r => r.Code).ReadListAsync(ct);
            if (rows.Count != 1) throw AppException.BadRequest("Dãy không thuộc khu nuôi đã chọn.");
            rowCode = rows[0];
        }

        // Expiration belongs to the day of the deadline. Decisions belong to the day of review.
        var firstToday = Today - AiMoltingCycle.Window;
        var cutoff = now - AiMoltingCycle.Window;
        var start = Today;
        var closed = await Scoped.Where(a => a.Status == AlertStatus.Resolved &&
            ((a.ResolutionReason == ExpiredReason && a.CreatedAt >= firstToday && a.CreatedAt <= cutoff)
             || ((a.ResolutionReason == "Molt confirmed" || a.ResolutionReason == "AI false positive")
                 && a.ResolvedAt >= start && a.ResolvedAt <= now))).ReadListAsync(ct);
        var open = overviewAlerts ?? await AlertService.Open(Scoped).ReadListAsync(ct);
        // If a Manager closed a review between queries, never show the same alert twice.
        var cases = await DescribeAsync(closed.Concat(FirstOpen(open)).DistinctBy(a => a.Id), ct);
        var scoped = cases.Where(i => !rowId.HasValue || i.RowId == rowId).ToList();
        var pending = scoped.Where(i => i.ReviewStatus == "Pending").ToList();
        var expired = scoped.Where(i => i.ReviewStatus == "Expired" && i.ReviewExpiresAt >= start
            && i.ReviewExpiresAt <= now).ToList();
        var reviewed = scoped.Where(i => i.ReviewStatus is "Confirmed" or "Rejected").ToList();
        var unverified = scoped.Where(i => i.ReviewStatus == "Unverified").ToList();
        var urgent = pending.Where(IsUrgent).ToList();
        var selected = status switch
        {
            "urgent" => urgent, "reviewedToday" => reviewed, "expiredToday" => expired,
            "unverified" => unverified, _ => pending
        };
        var ordered = status switch
        {
            "reviewedToday" => selected.OrderByDescending(i => i.ResolvedAt),
            "expiredToday" => selected.OrderByDescending(i => i.ReviewExpiresAt),
            _ => selected.OrderBy(i => i.ReviewExpiresAt)
        };
        var items = ordered.ThenBy(i => i.AlertId).Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        var boxes = from b in uow.Boxes.Query()
                    join r in uow.FarmingRows.Query() on b.FarmingRowId equals r.Id
                    where _areaIds.Contains(r.FarmingAreaId) && (!rowId.HasValue || r.Id == rowId)
                    select b.Id;
        var detection = await uow.AiDetections.Query().Where(d => d.Status == "completed"
                && (d.DetectionType == "molt" || d.DetectionType == "normal" || d.DetectionType == "uncertain")
                && (!d.FarmingAreaId.HasValue || _areaIds.Contains(d.FarmingAreaId.Value))
                && (rowId == null && d.FarmingAreaId.HasValue || d.BoxId.HasValue && boxes.Contains(d.BoxId.Value)))
            .Select(d => d.Id).Take(1).ReadListAsync(ct);
        return new(pending.Count, urgent.Count, expired.Count, unverified.Count, (int)AiMoltingCycle.Window.TotalMinutes,
            HarvestSchedule.UrgentMinutes, detection.Count != 0, now, page, pageSize, page * pageSize < selected.Count, items)
        {
            Filter = status, ReviewedTodayCount = reviewed.Count, TotalCount = selected.Count,
            RowId = rowId, RowCode = rowCode
        };
    }

    // The area table must use the same occupant and deadline checks as the queue.
    internal async Task<List<MoltingReviewItemDto>> PendingAsync(IReadOnlyList<Alert> open, CancellationToken ct)
    {
        var cases = await DescribeAsync(FirstOpen(open), ct);
        return cases.Where(i => i.ReviewStatus == "Pending").ToList();
    }

    public async Task<MoltingReviewDetailDto> DetailAsync(Guid alertId, Guid? areaId, string version, CancellationToken ct)
    {
        var alert = (await Scoped.Where(a => a.Id == alertId).ReadListAsync(ct)).SingleOrDefault()
            ?? throw AppException.NotFound("Molting review");
        if (alert.Status is AlertStatus.Active or AlertStatus.Acknowledged or AlertStatus.InProgress)
        {
            var candidates = await AlertService.Open(Scoped).Where(a => a.FarmingAreaId == alert.FarmingAreaId
                && a.ReviewCrabId == alert.ReviewCrabId).ReadListAsync(ct);
            if (!FirstOpen(candidates).Any(a => a.Id == alertId))
                throw AppException.NotFound("Molting review");
        }
        var item = (await DescribeAsync([alert], ct)).Single();
        var managers = await (from link in uow.FarmManagerAssignments.Query()
                              join user in uow.Users.Query() on link.ManagerUserId equals user.Id
                              where link.FarmingAreaId == item.AreaId && user.IsActive && user.Role == UserRole.FarmManager
                              orderby user.FullName, user.Id
                              select user.FullName).ReadListAsync(ct);
        string? actor = null;
        if (alert.ResolvedBy.HasValue && item.ReviewStatus is "Confirmed" or "Rejected")
            actor = (await uow.Users.Query().Where(u => u.Id == alert.ResolvedBy && u.Role == UserRole.FarmManager)
                .Select(u => u.FullName).ReadListAsync(ct)).SingleOrDefault();
        return new(item, managers, actor, now, HarvestSchedule.UrgentMinutes, areaId, version);
    }

    private static Guid? BoxOf(Alert a) => a.SourceType == "Box" && Guid.TryParse(a.SourceId, out var id)
        && id != Guid.Empty ? id : null;

    private IEnumerable<Alert> FirstOpen(IEnumerable<Alert> alerts) =>
        alerts.Where(a => a.IncidentType == Incident && a.FarmingAreaId is Guid area && areas.Contains(area))
            .GroupBy(a => (a.FarmingAreaId, Box: BoxOf(a), a.ReviewCrabId,
                // Unlinked legacy alerts cannot be merged based on a box alone.
                Unique: BoxOf(a) == null || !a.ReviewCrabId.HasValue || a.ReviewCrabId == Guid.Empty
                    || a.CreatedAt > now ? a.Id : Guid.Empty))
            .Select(g => g.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).First());

    private string State(Alert a)
    {
        if (a.Status is AlertStatus.Resolved or AlertStatus.Recovered)
            return a.ResolutionReason switch
            {
                "Molt confirmed" => "Confirmed",
                "AI false positive" => "Rejected",
                ExpiredReason => "Expired",
                "Box emptied after harvest or crab removal" => "BoxEmptied",
                "Superseded by a different confirmed box occupant." => "Superseded",
                _ => "Closed"
            };
        if (a.CreatedAt > now || BoxOf(a) == null || !a.ReviewCrabId.HasValue || a.ReviewCrabId == Guid.Empty)
            return "Unverified";
        return a.CreatedAt + AiMoltingCycle.Window <= now ? "Expired" : "Pending";
    }

    private async Task<List<MoltingReviewItemDto>> DescribeAsync(IEnumerable<Alert> source, CancellationToken ct)
    {
        var alerts = source.ToArray();
        if (alerts.Length == 0) return [];
        var codes = (await uow.FarmingAreas.Query().Where(f => _areaIds.Contains(f.Id))
            .Select(f => new { f.Id, f.Code }).ReadListAsync(ct)).ToDictionary(f => f.Id, f => f.Code);
        var boxIds = alerts.Select(BoxOf).OfType<Guid>().Distinct().ToArray();
        var crabIds = alerts.Select(a => a.ReviewCrabId).OfType<Guid>().Distinct().ToArray();
        var boxes = await (from b in uow.Boxes.Query()
                           join r in uow.FarmingRows.Query() on b.FarmingRowId equals r.Id
                           where boxIds.Contains(b.Id) && _areaIds.Contains(r.FarmingAreaId)
                           select new { b.Id, b.Code, r.FarmingAreaId, RowId = r.Id, RowCode = r.Code,
                               b.TierNumber, b.ColumnNumber }).ReadListAsync(ct);
        var positions = boxes.ToDictionary(b => (b.FarmingAreaId, b.Id));
        var allocations = await (from allocation in uow.CrabBoxAllocations.Query()
                                 join c in uow.Crabs.Query() on allocation.CrabId equals c.Id
                                 where crabIds.Contains(c.Id) && boxIds.Contains(allocation.BoxId)
                                 select new { allocation.BoxId, allocation.StartTime, allocation.EndTime,
                                     CrabId = c.Id, c.Code, CurrentBox = c.BoxId, c.StockedAt, c.MoltedAt,
                                     c.Status, c.Condition }).ReadListAsync(ct);
        var occupants = allocations.ToLookup(x => (x.BoxId, x.CrabId));
        var result = new List<MoltingReviewItemDto>();
        foreach (var a in alerts)
        {
            var area = a.FarmingAreaId!.Value;
            var state = State(a);
            var box = positions.GetValueOrDefault((area, BoxOf(a) ?? Guid.Empty));
            // Never substitute the current occupant for a missing or ambiguous historical link.
            var matches = occupants[(box?.Id ?? Guid.Empty, a.ReviewCrabId ?? Guid.Empty)]
                .Where(x => x.StockedAt <= a.CreatedAt && x.StartTime <= a.CreatedAt &&
                    (!x.EndTime.HasValue || x.EndTime > a.CreatedAt)).Take(2).ToList();
            var crab = matches.Count == 1 && a.CreatedAt <= now ? matches[0] : null;
            var current = crab != null && crab.CurrentBox == box?.Id && (!crab.EndTime.HasValue || crab.EndTime > now)
                && crab.Status is CrabStatus.Alive or CrabStatus.Molting or CrabStatus.Quarantined;
            if (state == "Pending" && (!current || crab!.Status == CrabStatus.Quarantined ||
                crab.Condition == CrabCondition.Softshell || crab.MoltedAt >= a.CreatedAt))
                state = "Unverified";
            if (state == "Unverified") crab = null;
            result.Add(new(a.Id, crab?.CrabId, crab?.Code, box?.Id, box?.Code, box?.RowId, box?.RowCode,
                area, codes.GetValueOrDefault(area) ?? "", a.CreatedAt, a.LastOccurredAt ?? a.CreatedAt,
                Math.Max(1, a.OccurrenceCount), a.CreatedAt + AiMoltingCycle.Window, state,
                box?.TierNumber, box?.ColumnNumber, crab?.StartTime)
            {
                ResolvedAt = a.ResolvedAt, CanViewCrab = current && crab != null,
                RequiresVerification = crab == null,
                ConfirmedCondition = state != "Confirmed" ? null : a.ResolutionAction switch
                {
                    "Confirmed molting" => "molting", "Confirmed softshell" => "softshell", _ => null
                }
            });
        }
        return result;
    }
}
