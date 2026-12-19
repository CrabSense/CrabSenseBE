using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Xunit;

public class HarvestScheduleTests
{
    [Fact]
    public void ConfirmedAlertKeepsDetectionTime()
    {
        var now = DateTime.UtcNow;
        var crab = new Crab { StockedAt = now.AddDays(-1) };
        var alert = new Alert { CreatedAt = now.AddHours(-2), Status = AlertStatus.Resolved,
            ResolutionReason = "Molt confirmed", ReviewCrabId = crab.Id };
        Assert.Equal(now.AddHours(1), HarvestSchedule.Deadline([alert], crab, now));
    }

    [Fact]
    public void CapacityIncludesBufferAndSortsEarlierDeadlinesFirst()
    {
        var now = DateTime.UtcNow;
        Assert.True(HarvestSchedule.Fits([now.AddMinutes(30), now.AddMinutes(10)], now));
        Assert.True(HarvestSchedule.Fits(Enumerable.Repeat(now.AddMinutes(30), 5), now));
        Assert.False(HarvestSchedule.Fits(Enumerable.Repeat(now.AddMinutes(30), 6), now));
    }

    [Fact]
    public void ExpirationPreservesSubmittedResultsAndOnlyRunsOnce()
    {
        var now = DateTime.UtcNow;
        var line = new HarvestAssignmentLine { MoltDeadlineUtc = now };
        Assert.False(HarvestSchedule.Expire(line, now.AddSeconds(-1)));
        line.Outcome = HarvestAssignmentOutcome.Harvested;
        Assert.False(HarvestSchedule.Expire(line, now));
        line.Outcome = null;
        Assert.True(HarvestSchedule.Expire(line, now));
        Assert.Equal(HarvestAssignmentLineStatus.Expired, line.Status);
        Assert.False(HarvestSchedule.Expire(line, now));
    }
}
