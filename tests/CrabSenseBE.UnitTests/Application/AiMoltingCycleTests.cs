using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Application;

public sealed class AiMoltingCycleTests
{
    private static readonly DateTime StartedAt = new(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc);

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
}
