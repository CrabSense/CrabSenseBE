using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Ops;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Configuration;

namespace CrabSenseBE.Application.Services;

public sealed class ScheduledTaskService : IScheduledTaskService
{
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    private readonly FarmAreaScope _areas;
    private readonly TimeZoneInfo _farmTimeZone;
    private readonly ICurrentUserService? _currentUser;

    public ScheduledTaskService(
        IUnitOfWork uow,
        IConfiguration? configuration = null,
        TimeProvider? clock = null,
        ICurrentUserService? currentUser = null)
    {
        _uow = uow;
        _currentUser = currentUser;
        _areas = new FarmAreaScope(uow, currentUser);
        _clock = clock ?? TimeProvider.System;
        _farmTimeZone = ResolveFarmTimeZone(
            configuration?["Farm:TimeZone"]);
    }

    public async Task<ApiResponse<IEnumerable<ScheduledTaskDto>>> ListAsync(
        Guid ownerId, Guid? farmingAreaId, CancellationToken ct = default)
    {

        await RequireCurrentOwnerAsync(ownerId, ct);

        var allowed = await _areas.SelectionAsync(farmingAreaId, ct);
        var tasks = await _uow.ScheduledFarmTasks.FindAsync(
            task => task.OwnerId == ownerId &&
                    (!farmingAreaId.HasValue ||
                     task.FarmingAreaId == farmingAreaId ||
                     task.FarmingAreaId == null),
            ct);
        return ApiResponse<IEnumerable<ScheduledTaskDto>>.Ok(tasks.Where(t => !t.FarmingAreaId.HasValue || allowed == null || allowed.Contains(t.FarmingAreaId.Value))
            .OrderBy(task => task.ReminderMinuteOfDay)
            .Select(Map));
    }

    public async Task<ApiResponse<IEnumerable<ScheduledTaskDto>>> TodayAsync(
        Guid ownerId, Guid? farmingAreaId, CancellationToken ct = default)
    {

        await RequireCurrentOwnerAsync(ownerId, ct);
        var allowed = await _areas.SelectionAsync(farmingAreaId, ct);
        var tasks = await _uow.ScheduledFarmTasks.FindAsync(
            task => task.OwnerId == ownerId &&
                    task.IsEnabled &&
                    (!farmingAreaId.HasValue ||
                     task.FarmingAreaId == farmingAreaId ||
                     task.FarmingAreaId == null),
            ct);
        var today = LocalNow().Date;
        return ApiResponse<IEnumerable<ScheduledTaskDto>>.Ok(
            tasks
                .Where(task => (!task.FarmingAreaId.HasValue || allowed == null || allowed.Contains(task.FarmingAreaId.Value)) && IsDueOnDate(task, today))
                .Select(task => Map(task) with
                {
                    NextRunAt = ToUtc(today.AddMinutes(task.ReminderMinuteOfDay))
                }));
    }

    public async Task<ApiResponse<ScheduledTaskDto>> CreateAsync(
        Guid ownerId, CreateScheduledTaskRequest request, CancellationToken ct = default)
    {

        await RequireCurrentOwnerAsync(ownerId, ct);
        if (request.FarmingAreaId is Guid areaId) await _areas.EnsureAsync(areaId, false, ct);
        Validate(request.Title, request.RecurrenceType, request.DaysOfWeek,
            request.ReminderMinuteOfDay, request.StartDate, request.EndDate);
        var days = NormalizeDays(request.DaysOfWeek);
        var task = new ScheduledFarmTask
        {
            OwnerId = ownerId,
            FarmingAreaId = request.FarmingAreaId,
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            RecurrenceType = request.RecurrenceType.Trim().ToLowerInvariant(),
            DaysOfWeekJson = JsonSerializer.Serialize(days),
            StartDate = (request.StartDate ?? LocalNow().Date).Date,
            EndDate = request.EndDate?.Date,
            ReminderMinuteOfDay = request.ReminderMinuteOfDay,
            IsEnabled = request.IsEnabled,
        };
        task.NextRunAt = task.IsEnabled ? NextRun(task, _clock.GetUtcNow().UtcDateTime) : null;
        await _uow.ScheduledFarmTasks.AddAsync(task, ct);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<ScheduledTaskDto>.Ok(Map(task), "Scheduled task created.");
    }


    public async Task<ApiResponse<ScheduledTaskDto>> UpdateAsync(
        Guid ownerId,
        Guid id,
        UpdateScheduledTaskRequest request,
        CancellationToken ct = default)
    {
        var task = await FindOwnedAsync(ownerId, id, ct);

        // Validate destination area access before modifying
        // any tracked task properties.
        if (request.FarmingAreaId is Guid areaId)
        {
            await _areas.EnsureAsync(areaId, false, ct);
        }

        // Prepare the candidate state without modifying
        // the existing tracked task.
        var title = request.Title is not null
            ? request.Title.Trim()
            : task.Title;

        var description = request.Description is not null
            ? request.Description.Trim()
            : task.Description;

        var farmingAreaId =
            request.FarmingAreaId ?? task.FarmingAreaId;

        var recurrenceType = request.RecurrenceType is not null
            ? request.RecurrenceType.Trim().ToLowerInvariant()
            : task.RecurrenceType;

        var daysOfWeekJson = request.DaysOfWeek is not null
            ? JsonSerializer.Serialize(
                NormalizeDays(request.DaysOfWeek))
            : task.DaysOfWeekJson;

        var startDate = request.StartDate.HasValue
            ? request.StartDate.Value.Date
            : task.StartDate;

        var endDate = request.EndDate.HasValue
            ? request.EndDate.Value.Date
            : task.EndDate;

        var reminderMinuteOfDay =
            request.ReminderMinuteOfDay
            ?? task.ReminderMinuteOfDay;

        var isEnabled =
            request.IsEnabled ?? task.IsEnabled;

        // Validate the complete candidate state before
        // changing any persisted task property.
        Validate(
            title,
            recurrenceType,
            ParseDays(daysOfWeekJson),
            reminderMinuteOfDay,
            startDate,
            endDate);

        // Calculate scheduling information using an independent
        // candidate entity so scheduling failures cannot leave
        // partially modified tracked task properties.
        var candidate = new ScheduledFarmTask
        {
            Id = task.Id,
            OwnerId = task.OwnerId,
            FarmingAreaId = farmingAreaId,
            Title = title,
            Description = description,
            RecurrenceType = recurrenceType,
            DaysOfWeekJson = daysOfWeekJson,
            StartDate = startDate,
            EndDate = endDate,
            ReminderMinuteOfDay = reminderMinuteOfDay,
            IsEnabled = isEnabled
        };

        var changedAt = _clock.GetUtcNow().UtcDateTime;

        candidate.NextRunAt = candidate.IsEnabled
            ? NextRun(candidate, changedAt)
            : null;

        // Apply the validated state to the existing entity.
        // Preserve task identity, ownership, and creation time.
        task.Title = candidate.Title;
        task.Description = candidate.Description;
        task.FarmingAreaId = candidate.FarmingAreaId;
        task.RecurrenceType = candidate.RecurrenceType;
        task.DaysOfWeekJson = candidate.DaysOfWeekJson;
        task.StartDate = candidate.StartDate;
        task.EndDate = candidate.EndDate;
        task.ReminderMinuteOfDay = candidate.ReminderMinuteOfDay;
        task.IsEnabled = candidate.IsEnabled;
        task.NextRunAt = candidate.NextRunAt;
        task.UpdatedAt = changedAt;

        _uow.ScheduledFarmTasks.Update(task);

        await _uow.SaveChangesAsync(ct);

        return ApiResponse<ScheduledTaskDto>.Ok(
            Map(task),
            "Scheduled task updated.");
    }


    public async Task<ApiResponse> DeleteAsync(Guid ownerId, Guid id, CancellationToken ct = default)
    {
        var task = await FindOwnedAsync(ownerId, id, ct);
        _uow.ScheduledFarmTasks.Remove(task);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse.Ok("Scheduled task deleted.");
    }

    public async Task<ApiResponse<ScheduledTaskDto>> ToggleAsync(
        Guid ownerId, Guid id, bool enabled, CancellationToken ct = default)
    {
        var task = await FindOwnedAsync(ownerId, id, ct);
        task.IsEnabled = enabled;
        task.NextRunAt = enabled ? NextRun(task, _clock.GetUtcNow().UtcDateTime) : null;
        task.UpdatedAt = _clock.GetUtcNow().UtcDateTime;
        _uow.ScheduledFarmTasks.Update(task);
        await _uow.SaveChangesAsync(ct);
        return ApiResponse<ScheduledTaskDto>.Ok(Map(task), "Scheduled task toggled.");
    }


    /// <summary>
    /// Requires the requested task owner to match the current
    /// authenticated and active user.
    ///
    /// This protection also applies to personal reminders
    /// that are not associated with a farming area.
    /// </summary>
    private async Task RequireCurrentOwnerAsync(
        Guid ownerId,
        CancellationToken ct)
    {
        var currentUser = _currentUser;

        if (currentUser is null
            || !currentUser.IsAuthenticated
            || currentUser.UserId == Guid.Empty)
        {
            throw AppException.Unauthorized();
        }

        var currentUserId = currentUser.UserId;

        var user = await _uow.Users.GetByIdAsync(
            currentUserId,
            ct);

        if (user is null || !user.IsActive)
        {
            throw AppException.Unauthorized();
        }

        if (ownerId == Guid.Empty
            || ownerId != currentUserId)
        {
            throw AppException.Forbidden(
                "Scheduled tasks can only be accessed by their owner.");
        }
    }



    private async Task<ScheduledFarmTask> FindOwnedAsync(
        Guid ownerId,
        Guid id,
        CancellationToken ct)
    {
        await RequireCurrentOwnerAsync(ownerId, ct);

        var task = await _uow.ScheduledFarmTasks
            .FirstOrDefaultAsync(
                task => task.Id == id
                    && task.OwnerId == ownerId,
                ct)
            ?? throw AppException.NotFound("Scheduled task");

        if (task.FarmingAreaId is Guid areaId)
        {
            await _areas.EnsureAsync(areaId, false, ct);
        }

        return task;
    }

    private static void Validate(
        string title, string recurrence, IReadOnlyList<int>? days,
        int minute, DateTime? start, DateTime? end)
    {
        if (string.IsNullOrWhiteSpace(title)) throw AppException.BadRequest("Title is required.");
        if (recurrence is not ("once" or "daily" or "weekly"))
            throw AppException.BadRequest("RecurrenceType must be once, daily, or weekly.");
        if (minute is < 0 or > 1439)
            throw AppException.BadRequest("ReminderMinuteOfDay must be between 0 and 1439.");
        if (recurrence == "weekly" && NormalizeDays(days).Count == 0)
            throw AppException.BadRequest("Weekly tasks require at least one day.");
        if (start.HasValue && end.HasValue && end.Value.Date < start.Value.Date)
            throw AppException.BadRequest("EndDate must be on or after StartDate.");
    }

    private static List<int> NormalizeDays(IEnumerable<int>? days) =>
        (days ?? Array.Empty<int>()).Where(day => day is >= 1 and <= 7).Distinct().OrderBy(day => day).ToList();

    private static List<int> ParseDays(string json) =>
        JsonSerializer.Deserialize<List<int>>(json) ?? [];

    private DateTime? NextRun(ScheduledFarmTask task, DateTime nowUtc)
    {
        var now = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), _farmTimeZone);
        var start = task.StartDate.Date;
        var baseDate = now.Date < start ? start : now.Date;
        var minute = TimeSpan.FromMinutes(task.ReminderMinuteOfDay);
        if (task.RecurrenceType == "once")
        {
            var once = start + minute;
            return once >= now && (!task.EndDate.HasValue || once.Date <= task.EndDate.Value.Date)
                ? ToUtc(once)
                : null;
        }

        for (var offset = 0; offset <= 370; offset++)
        {
            var candidate = baseDate.AddDays(offset) + minute;
            if (candidate < now || candidate.Date < start) continue;
            if (task.EndDate.HasValue && candidate.Date > task.EndDate.Value.Date) return null;
            if (task.RecurrenceType == "daily" ||
                ParseDays(task.DaysOfWeekJson).Contains(IsoDay(candidate.DayOfWeek)))
                return ToUtc(candidate);
        }
        return null;
    }

    private static int IsoDay(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;

    private static bool IsDueOnDate(ScheduledFarmTask task, DateTime date)
    {
        if (date.Date < task.StartDate.Date ||
            task.EndDate.HasValue && date.Date > task.EndDate.Value.Date)
            return false;
        if (task.RecurrenceType == "once") return date.Date == task.StartDate.Date;
        if (task.RecurrenceType == "daily") return true;
        return ParseDays(task.DaysOfWeekJson).Contains(IsoDay(date.DayOfWeek));
    }

    private static ScheduledTaskDto Map(ScheduledFarmTask task) =>
        new(task.Id, task.OwnerId, task.FarmingAreaId, task.Title, task.Description,
            task.RecurrenceType, ParseDays(task.DaysOfWeekJson), task.StartDate,
            task.EndDate, task.ReminderMinuteOfDay, task.IsEnabled, task.NextRunAt);

    private DateTime LocalNow() => TimeZoneInfo.ConvertTime(
        _clock.GetUtcNow(), _farmTimeZone).DateTime;

    private DateTime ToUtc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(
        DateTime.SpecifyKind(local, DateTimeKind.Unspecified), _farmTimeZone);

    private static TimeZoneInfo ResolveFarmTimeZone(string? configuredId)
    {
        foreach (var id in new[]
                 {
                     configuredId,
                     "Asia/Ho_Chi_Minh",
                     "SE Asia Standard Time"
                 }.Where(id => !string.IsNullOrWhiteSpace(id)))
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id!); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        throw new InvalidOperationException(
            "Farm timezone Asia/Ho_Chi_Minh is not available on this host.");
    }
}
