using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Application.Services;

internal static class HarvestRearingLimit
{
    internal const int MaximumDays = 45;
    internal const string NotificationTarget = "harvest_rearing_limit";

    // Tính từ lúc thả, kể cả cua đã lột rồi cứng vỏ.
    internal static bool IsDue(DateTime stockedAt, DateTime now) =>
        stockedAt <= now.AddDays(-MaximumDays);

    internal static async Task<IReadOnlyList<HarvestDueCrabDto>> ListAsync(
        IUnitOfWork uow, Guid areaId, DateTime now, CancellationToken ct) =>
        (await CandidatesAsync(uow, areaId, now, includeAssigned: false, ct)).Unassigned;

    internal static async Task<(IReadOnlyList<HarvestDueCrabDto> Unassigned, int Assigned)>
        CandidatesAsync(IUnitOfWork uow, Guid areaId, DateTime now, bool includeAssigned, CancellationToken ct)
    {
        var rowIds = (await uow.FarmingRows.FindAsync(
            r => r.FarmingAreaId == areaId && r.IsActive, ct)).Select(r => r.Id).ToArray();
        if (rowIds.Length == 0) return ([], 0);
        var boxes = (await uow.Boxes.FindAsync(b => rowIds.Contains(b.FarmingRowId), ct))
            .ToDictionary(b => b.Id);
        if (boxes.Count == 0) return ([], 0);
        var boxIds = boxes.Keys.ToArray();
        var cutoff = now.AddDays(-MaximumDays);
        var crabs = (await uow.Crabs.FindAsync(c => c.StockedAt <= cutoff &&
            c.BoxId.HasValue && boxIds.Contains(c.BoxId.Value) &&
            (c.Status == CrabStatus.Alive || c.Status == CrabStatus.Molting), ct)).ToList();
        if (crabs.Count == 0) return ([], 0);

        // Dùng cùng các trạng thái dòng đang mở như lúc giao nhiệm vụ.
        var crabIds = crabs.Select(c => c.Id).ToArray();
        var openLines = (await uow.HarvestAssignmentLines.FindAsync(l => crabIds.Contains(l.CrabId) &&
            (l.Status == HarvestAssignmentLineStatus.Assigned ||
             l.Status == HarvestAssignmentLineStatus.Eligible ||
             l.Status == HarvestAssignmentLineStatus.InProgress), ct)).ToList();
        var busy = openLines.Select(l => l.CrabId).ToHashSet();
        var unassigned = crabs.Where(c => !busy.Contains(c.Id))
            .OrderBy(c => c.StockedAt).ThenBy(c => c.Id)
            .Select(c => new HarvestDueCrabDto(c.Id, c.Code, boxes[c.BoxId!.Value].Code,
                c.StockedAt, c.StockedAt.AddDays(MaximumDays))).ToList();
        if (!includeAssigned || openLines.Count == 0) return (unassigned, 0);

        var assignmentIds = openLines.Select(line => line.HarvestAssignmentId).Distinct().ToArray();
        var active = (await uow.HarvestAssignments.FindAsync(assignment =>
            assignmentIds.Contains(assignment.Id) && assignment.FarmingAreaId == areaId &&
            (assignment.Status == HarvestAssignmentStatus.Assigned ||
             assignment.Status == HarvestAssignmentStatus.InProgress ||
             assignment.Status == HarvestAssignmentStatus.PendingReview), ct))
            .Select(assignment => assignment.Id).ToHashSet();
        var assigned = openLines.Where(line => active.Contains(line.HarvestAssignmentId))
            .Select(line => line.CrabId).Distinct().Count();
        return (unassigned, assigned);
    }
}

public sealed partial class HarvestAssignmentService
{
    public async Task<ApiResponse<IReadOnlyList<HarvestDueCrabDto>>> ListDueCrabsAsync(
        Guid areaId, CancellationToken ct)
    {
        if (areaId == Guid.Empty) throw AppException.BadRequest("Cần chọn khu nuôi.");
        await _areas.EnsureAsync(areaId, manage: false, ct);
        var rows = await HarvestRearingLimit.ListAsync(_uow, areaId,
            _timeProvider.GetUtcNow().UtcDateTime, ct);
        return ApiResponse<IReadOnlyList<HarvestDueCrabDto>>.Ok(rows);
    }
}

internal sealed class HarvestRearingLimitWorker(
    IServiceScopeFactory scopes, ILogger<HarvestRearingLimitWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                await ScanAsync(uow, DateTime.UtcNow, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Không thể quét cua đến hạn thu hoạch.");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    // Tách một lượt quét để kiểm thử mốc giờ mà không phải chờ bộ hẹn giờ.
    internal static async Task ScanAsync(IUnitOfWork uow, DateTime now, CancellationToken ct)
    {
        var links = await uow.FarmManagerAssignments.GetAllAsync(ct);
        foreach (var group in links.GroupBy(link => link.FarmingAreaId))
        {
            await uow.ExecuteSerializableAsync(async token =>
            {
                var dayStart = now.AddHours(7).Date.AddHours(-7);
                var (unassigned, assigned) = await HarvestRearingLimit.CandidatesAsync(
                    uow, group.Key, now, includeAssigned: true, token);
                var total = unassigned.Count + assigned;
                if (total == 0) return false;
                var area = await uow.FarmingAreas.GetByIdAsync(group.Key, token);
                if (area is null) return false;

                // Mỗi Manager nhận một thông báo mỗi khu trong ngày Việt Nam.
                // Bản ghi thông báo đã đọc vẫn tham gia kiểm tra chống trùng.
                var sent = (await uow.Notifications.FindAsync(n =>
                    n.TargetType == HarvestRearingLimit.NotificationTarget &&
                    n.TargetAreaId == group.Key && n.CreatedAt >= dayStart, token))
                    .Select(n => n.UserId).ToHashSet();
                foreach (var managerId in group.Select(link => link.ManagerUserId).Distinct())
                {
                    if (sent.Contains(managerId)) continue;
                    var manager = await uow.Users.GetByIdAsync(managerId, token);
                    if (manager is not { IsActive: true, Role: UserRole.FarmManager }) continue;
                    await uow.Notifications.AddAsync(new Notification
                    {
                        UserId = managerId,
                        TypeCode = HarvestRearingLimit.NotificationTarget,
                        TargetType = HarvestRearingLimit.NotificationTarget,
                        TargetId = area.Id,
                        TargetAreaId = area.Id,
                        Channel = "in_app",
                        Title = $"{area.Name} có {total} cua đủ 45 ngày cần thu hoạch",
                        Body = $"{unassigned.Count} cua chưa giao, {assigned} cua đã giao nhưng chưa thu hoạch xong. "
                            + (assigned > 0
                                ? "Mở Theo dõi nhiệm vụ trong Phân công thu hoạch để kiểm tra tiến độ."
                                : "Mở Phân công thu hoạch để xem danh sách cần giao."),
                        CreatedAt = now
                    }, token);
                }
                await uow.SaveChangesAsync(token);
                return true;
            }, ct);
        }
    }
}
