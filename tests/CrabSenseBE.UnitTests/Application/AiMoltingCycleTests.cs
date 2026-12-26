using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using CrabSenseBE.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Application;

public sealed class AiMoltingCycleTests
{
    private static readonly DateTime StartedAt = new(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("Molt confirmed", 30, true)]
    [InlineData("AI false positive", 30, false)]
    [InlineData("Molt confirmed", 181, false)]
    public async Task HarvestObservation_KeepsOnlyConfirmedAiTimeFromSameCycle(
        string reason, int elapsedMinutes, bool keepsDetection)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var crab = new Crab { MoltedAt = StartedAt };
        db.Alerts.Add(new Alert
        {
            ReviewCrabId = crab.Id,
            IncidentType = "crab_molting",
            Status = AlertStatus.Resolved,
            ResolutionReason = reason,
            CreatedAt = StartedAt
        });
        await db.SaveChangesAsync();

        var observedAt = StartedAt.AddMinutes(elapsedMinutes);
        var shellExit = await AiMoltingCycle.ShellExitOrObservationAsync(
            new UnitOfWork(db), crab, observedAt, default);

        Assert.Equal(keepsDetection ? StartedAt : observedAt, shellExit);
    }

    [Fact]
    public async Task WorkerExpiresEachBoxOnceAndDeduplicatesReminders()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var task = new HarvestAssignment { DisplayName = "Test task", Status = HarvestAssignmentStatus.InProgress };
        var due = new HarvestAssignmentLine { MoltDeadlineUtc = StartedAt };
        var later = new HarvestAssignmentLine { MoltDeadlineUtc = StartedAt.AddMinutes(25) };
        task.Lines.Add(due);
        task.Lines.Add(later);
        db.HarvestAssignments.Add(task);
        await db.SaveChangesAsync();
        var notices = new List<(HarvestAssignment, string)>();
        await MoltingCycleWorker.ExpireAsync(db, StartedAt, notices: notices);
        Assert.Equal(HarvestAssignmentLineStatus.Expired, due.Status);
        Assert.Equal(HarvestAssignmentStatus.InProgress, task.Status);
        Assert.Equal(30, later.LastReminderMinutes);
        Assert.Equal(2, notices.Count);
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(1), notices: notices);
        Assert.Equal(2, notices.Count);
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(25), notices: notices);
        Assert.Equal(HarvestAssignmentStatus.Expired, task.Status);
        Assert.Equal(3, notices.Count);
    }

    [Fact]
    public async Task UnassignedRemindersRespectAreaThresholdAndAssignment()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var row = new FarmingRow { FarmingAreaId = Guid.NewGuid() };
        var box = new Box { FarmingRowId = row.Id, Code = "A01" };
        var crab = new Crab { BoxId = box.Id, Code = "C01", StockedAt = StartedAt.AddDays(-1), Status = CrabStatus.Alive };
        var manager = new AppUser { Role = UserRole.FarmManager };
        var other = new AppUser { Role = UserRole.FarmManager };
        db.AddRange(row, box, crab, manager, other,
            new FarmManagerAssignment { ManagerUserId = manager.Id, FarmingAreaId = row.FarmingAreaId },
            new FarmManagerAssignment { ManagerUserId = other.Id, FarmingAreaId = Guid.NewGuid() },
            new Alert { SourceId = box.Id.ToString(), SourceType = "Box", IncidentType = "crab_molting",
                CreatedAt = StartedAt, ReviewCrabId = crab.Id, FarmingAreaId = row.FarmingAreaId });
        await db.SaveChangesAsync();
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(119));
        Assert.Empty(db.Notifications);
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(120));
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(121));
        var first = Assert.Single(db.Notifications);
        Assert.Equal(manager.Id, first.UserId);
        Assert.Equal(crab.Id, first.TargetId);
        Assert.Equal("harvest_unassigned_60", first.TypeCode);
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(150));
        Assert.Equal(2, db.Notifications.Count());
        var line = new HarvestAssignmentLine { CrabId = crab.Id };
        db.HarvestAssignmentLines.Add(line);
        await db.SaveChangesAsync();
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(166));
        Assert.Equal(2, db.Notifications.Count());
        line.Status = HarvestAssignmentLineStatus.Cancelled;
        await db.SaveChangesAsync();
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(167));
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(180));
        Assert.Equal(3, db.Notifications.Count());
        Assert.Contains(db.Notifications, n => n.TypeCode == "harvest_unassigned_15");
    }

    [Fact]
    public async Task ExpiredTaskGroupsBoxesAndTargetsBothUsers()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var task = new HarvestAssignment { AssignedToUserId = Guid.NewGuid(), AssignedByUserId = Guid.NewGuid(),
            AssignmentCode = "TH01", DisplayName = "Test task" };
        foreach (var box in new[] { "A01", "A02" })
            task.Lines.Add(new HarvestAssignmentLine { BoxCode = box, MoltDeadlineUtc = StartedAt });
        db.HarvestAssignments.Add(task);
        await db.SaveChangesAsync();
        var notices = new List<(HarvestAssignment, string)>();
        await MoltingCycleWorker.ExpireAsync(db, StartedAt, notices: notices);
        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(1), notices: notices);
        var (expired, message) = Assert.Single(notices);
        Assert.Contains("TH01 đã hết hạn", message);
        Assert.Contains("A01", message);
        Assert.Contains("A02", message);
        Assert.Equal(new[] { task.AssignedToUserId, task.AssignedByUserId }, MoltingCycleWorker.ReminderRecipients(expired));
        task.AssignedToUserId = task.AssignedByUserId;
        Assert.Single(MoltingCycleWorker.ReminderRecipients(task));
    }

    [Theory]
    [InlineData(CrabStatus.Alive, CrabCondition.Problem, true)]
    [InlineData(CrabStatus.Alive, CrabCondition.Softshell, false)]
    [InlineData(CrabStatus.Molting, CrabCondition.Molting, false)]
    [InlineData(CrabStatus.Quarantined, CrabCondition.Problem, false)]
    [InlineData(CrabStatus.Dead, CrabCondition.Dead, false)]
    public void Only_eligible_crabs_can_trigger_a_new_review(
        CrabStatus status, CrabCondition condition, bool eligible)
    {
        var boxId = Guid.NewGuid();
        var crab = new Crab { BoxId = boxId, Status = status, Condition = condition };
        var canReview = AiMoltingCycle.ReviewableOccupant(boxId, crab.Id, StartedAt).Compile();

        Assert.Equal(eligible, canReview(crab));
        Assert.Equal(status, crab.Status);
        Assert.Equal(condition, crab.Condition);
    }

    [Fact]
    public void CandidateDeadlineUsesAlertCreationEvenAfterRepeatOrAcknowledgement()
    {
        var alert = new Alert
        {
            Status = AlertStatus.Acknowledged, CreatedAt = StartedAt,
            LastOccurredAt = StartedAt.AddHours(2)
        };
        var deadline = StartedAt.AddHours(3);
        Assert.Equal(deadline, AiMoltingCycle.ActiveDeadline([alert], deadline.AddSeconds(-1)));
        Assert.Null(AiMoltingCycle.ActiveDeadline([alert], deadline));
        var repeat = new Alert { Status = AlertStatus.Active, CreatedAt = StartedAt.AddHours(2) };
        Assert.Null(AiMoltingCycle.ActiveDeadline([alert, repeat], deadline));
        Assert.Equal(repeat.CreatedAt.AddHours(3), AiMoltingCycle.ActiveDeadline([alert, repeat], deadline, StartedAt.AddHours(1)));
        alert.Status = AlertStatus.Resolved;
        Assert.Null(AiMoltingCycle.ActiveDeadline([alert], StartedAt.AddHours(2)));
        Assert.Null(AiMoltingCycle.ActiveDeadline([], StartedAt));
    }

    [Fact]
    public async Task Expiration_closes_only_due_alerts_without_changing_crabs()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var awaitingReview = new Crab { Code = "PENDING", Status = CrabStatus.Alive, Condition = CrabCondition.Problem };
        var alreadyMolting = new Crab
        {
            Code = "MOLTING",
            Status = CrabStatus.Molting,
            Condition = CrabCondition.Molting,
            MoltingStartedAt = StartedAt
        };
        // Derive the expected boundary independently of the configured duration.
        var deadline = StartedAt.AddHours(3);
        var due = new Alert
        {
            IncidentType = "crab_molting", SourceType = "Box", CreatedAt = StartedAt,
            LastOccurredAt = deadline.AddMinutes(-1)
        };
        var fresh = new Alert
        {
            IncidentType = "crab_molting", SourceType = "Box", CreatedAt = StartedAt.AddMinutes(10)
        };
        var acknowledged = new Alert
        {
            IncidentType = "crab_molting", SourceType = "Box", CreatedAt = StartedAt,
            Status = AlertStatus.Acknowledged, LastOccurredAt = deadline.AddSeconds(-5)
        };
        db.Alerts.Add(acknowledged);
        db.Crabs.AddRange(awaitingReview, alreadyMolting);
        db.Alerts.AddRange(due, fresh);
        await db.SaveChangesAsync();

        await MoltingCycleWorker.ExpireAsync(db, deadline.AddSeconds(-1));
        Assert.Equal(AlertStatus.Active, due.Status);
        Assert.Equal(AlertStatus.Acknowledged, acknowledged.Status);
        await MoltingCycleWorker.ExpireAsync(db, deadline);
        await MoltingCycleWorker.ExpireAsync(db, deadline.AddMinutes(1));

        Assert.Equal(AlertStatus.Resolved, due.Status);
        Assert.Equal(deadline, due.ResolvedAt);
        Assert.Equal(deadline, acknowledged.ResolvedAt);
        Assert.Equal(AlertStatus.Active, fresh.Status);
        Assert.Equal(CrabStatus.Alive, awaitingReview.Status);
        Assert.Equal(CrabCondition.Problem, awaitingReview.Condition);
        Assert.Equal(CrabStatus.Molting, alreadyMolting.Status);
        Assert.Equal(CrabCondition.Molting, alreadyMolting.Condition);
        Assert.Empty(db.CrabStatusHistories);
    }

    [Fact]
    public async Task Empty_box_closes_its_molting_alert_before_review_window_expires()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var empty = new Box { Code = "BOX-0420", IsOccupied = false };
        var occupied = new Box { Code = "BOX-0421", IsOccupied = true };
        var oldAlert = new Alert { IncidentType = "crab_molting", SourceType = "Box",
            SourceId = empty.Id.ToString("D"), CreatedAt = StartedAt };
        var currentAlert = new Alert { IncidentType = "crab_molting", SourceType = "Box",
            SourceId = occupied.Id.ToString("D"), CreatedAt = StartedAt };
        db.Boxes.AddRange(empty, occupied);
        db.Alerts.AddRange(oldAlert, currentAlert);
        await db.SaveChangesAsync();

        await MoltingCycleWorker.ExpireAsync(db, StartedAt.AddMinutes(10));

        Assert.Equal(AlertStatus.Resolved, oldAlert.Status);
        Assert.Equal(AlertStatus.Active, currentAlert.Status);
    }
}
