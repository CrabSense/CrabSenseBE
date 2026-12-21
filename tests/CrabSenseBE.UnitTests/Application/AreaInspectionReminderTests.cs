using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using System.Text.Json;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class AreaInspectionReminderTests
{
    private static CrabLotAreaInspection TaskAt(DateTime now) => new()
    {
        ManagerUserId = Guid.NewGuid(),
        StaffUserId = Guid.NewGuid(),
        AssignedAt = now.AddMinutes(-10),
        Status = "Assigned"
    };

    [Fact]
    public void DueAtTenMinutesOnlyForUnsubmittedStaffAssignment()
    {
        var now = DateTime.UtcNow;
        var task = TaskAt(now);
        Assert.False(AreaInspectionReminderService.IsDue(task, now.AddSeconds(-1)));
        Assert.True(AreaInspectionReminderService.IsDue(task, now));
        task.Status = "Submitted";
        Assert.False(AreaInspectionReminderService.IsDue(task, now));
        task.Status = "Assigned";
        task.StaffUserId = task.ManagerUserId;
        Assert.False(AreaInspectionReminderService.IsDue(task, now));
    }

    [Fact]
    public void ReminderIsSentOnceUntilReassigned()
    {
        var now = DateTime.UtcNow;
        var task = TaskAt(now);
        var history = new List<AreaInspectionEvent>
        {
            new("ReminderSent", task.ManagerUserId, now, task.StaffUserId, null, null, null, null)
        };
        task.HistoryJson = JsonSerializer.Serialize(history);
        Assert.False(AreaInspectionReminderService.IsDue(task, now));
        history.Add(new("Reassigned", task.ManagerUserId, now, task.StaffUserId, null, null, null, null));
        task.HistoryJson = JsonSerializer.Serialize(history);
        task.AssignedAt = now;
        Assert.False(AreaInspectionReminderService.IsDue(task, now));
        Assert.True(AreaInspectionReminderService.IsDue(task, now.AddMinutes(10)));
    }
}
