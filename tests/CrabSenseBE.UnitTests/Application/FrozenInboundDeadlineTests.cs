using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.UnitTests.Application;

public class FrozenInboundDeadlineTests
{
    [Fact]
    public void TakesEarliestOfAiAndHarvestDeadlines()
    {
        var harvest = new DateTime(2026, 12, 29, 9, 30, 0, DateTimeKind.Utc);
        var voucher = new HarvestVoucher { HarvestDate = harvest };
        var aiLine = Guid.NewGuid();
        var rearingLimitLine = Guid.NewGuid();
        var lines = new[]
        {
            new HarvestLine { HarvestAssignmentLineId = aiLine, HarvestedAt = harvest },
            new HarvestLine { HarvestAssignmentLineId = rearingLimitLine, HarvestedAt = harvest },
            new HarvestLine { HarvestedAt = harvest.AddMinutes(5) },
        };
        var aiDeadline = harvest.AddHours(1);
        var assignments = new Dictionary<Guid, DateTime?>
        {
            [aiLine] = aiDeadline,
            [rearingLimitLine] = null,
        };
        Assert.Equal(aiDeadline, FrozenInboundDeadline.Calculate(voucher, lines, assignments));
        Assert.Equal(harvest.AddHours(3), FrozenInboundDeadline.Calculate(voucher, lines.Skip(1), assignments));
        Assert.Equal(harvest.AddHours(3).AddMinutes(5),
            FrozenInboundDeadline.Calculate(voucher, lines.Skip(2), assignments));
        Assert.False(FrozenInboundDeadline.IsLate(aiDeadline, aiDeadline));
        Assert.True(FrozenInboundDeadline.IsLate(aiDeadline.AddSeconds(1), aiDeadline));
    }
}
