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
    [InlineData(CrabStatus.PendingDeath)]
    [InlineData(CrabStatus.Dead)]
    [InlineData(CrabStatus.Quarantined)]
    [InlineData(CrabStatus.Harvested)]
    [InlineData(CrabStatus.Sold)]
    public void Ai_positive_preserves_existing_operational_status(CrabStatus status)
    {
        var crab = new Crab { Status = status, Condition = CrabCondition.Problem };

        Assert.False(AiMoltingCycle.ApplyDetection(crab, "molt", StartedAt, StartedAt).Changed);
        Assert.Equal(status, crab.Status);
        Assert.Equal(CrabCondition.Problem, crab.Condition);
        Assert.Null(crab.MoltingStartedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(179)]
    [InlineData(180)]
    [InlineData(181)]
    public void Positive_repeat_keeps_original_start_even_before_worker_runs(int elapsedMinutes)
    {
        var crab = new Crab();
        Assert.True(AiMoltingCycle.ApplyDetection(crab, "molt", StartedAt, StartedAt).Started);
        var repeated = StartedAt.AddMinutes(elapsedMinutes);

        Assert.False(AiMoltingCycle.ApplyDetection(crab, "molt", repeated, repeated).Changed);
        Assert.Equal(StartedAt, crab.MoltingStartedAt);
    }

    [Fact]
    public async Task Expiration_preserves_history_and_requires_new_normal_evidence_to_rearm()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var crab = new Crab { Code = "CRAB-1" };
        AiMoltingCycle.ApplyDetection(crab, "molt", StartedAt, StartedAt);
        db.Crabs.Add(crab);
        await db.SaveChangesAsync();
        var deadline = StartedAt + AiMoltingCycle.Window;

        await MoltingCycleWorker.ExpireAsync(db, deadline);
        await MoltingCycleWorker.ExpireAsync(db, deadline.AddMinutes(1));

        Assert.Equal(CrabStatus.Alive, crab.Status);
        Assert.Equal(StartedAt, crab.MoltingStartedAt);
        Assert.Single(db.CrabStatusHistories);
        var now = deadline.AddMinutes(2);
        Assert.False(AiMoltingCycle.ApplyDetection(crab, "molt", now, now).Started);
        Assert.False(AiMoltingCycle.ApplyDetection(crab, "normal", deadline.AddMinutes(-1), now).Changed);
        Assert.True(AiMoltingCycle.ApplyDetection(crab, "normal", now, now).Changed);
        Assert.True(AiMoltingCycle.ApplyDetection(crab, "molt", now.AddMinutes(1), now.AddMinutes(1)).Started);
    }

    [Fact]
    public async Task Box_alert_expires_without_crab_but_keeps_alert_for_a_fresh_cycle()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var newerBox = Guid.NewGuid();
        var boxWithoutAiCycle = Guid.NewGuid();
        var due = StartedAt + AiMoltingCycle.Window;
        var boxOnly = new Alert
        {
            IncidentType = "crab_molting", SourceType = "Box", SourceId = boxWithoutAiCycle.ToString("D"),
            CreatedAt = StartedAt, LastOccurredAt = due.AddMinutes(-1)
        };
        var ongoing = new Alert
        {
            IncidentType = "crab_molting", SourceType = "Box", SourceId = newerBox.ToString("D"),
            CreatedAt = StartedAt
        };
        var manual = new Crab { Code = "CRAB-MANUAL", BoxId = boxWithoutAiCycle, Status = CrabStatus.Molting };
        var newerCrab = new Crab { Code = "CRAB-NEW", BoxId = newerBox };
        AiMoltingCycle.ApplyDetection(newerCrab, "molt", due.AddMinutes(-30), due.AddMinutes(-30));
        db.Crabs.AddRange(manual, newerCrab);
        db.Alerts.AddRange(boxOnly, ongoing);
        await db.SaveChangesAsync();

        await MoltingCycleWorker.ExpireAsync(db, due);

        Assert.Equal(AlertStatus.Resolved, boxOnly.Status);
        Assert.Equal(AlertStatus.Active, ongoing.Status);
        Assert.Equal(CrabStatus.Molting, manual.Status);
        Assert.Null(manual.MoltingStartedAt);
    }
}
