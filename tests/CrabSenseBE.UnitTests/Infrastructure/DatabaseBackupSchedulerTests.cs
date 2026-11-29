using CrabSenseBE.Infrastructure.Services;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class DatabaseBackupSchedulerTests
{
    [Fact]
    public void Daily_and_weekly_slots_use_local_time_and_do_not_run_before_due()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("TestVN", TimeSpan.FromHours(7), "VN", "VN");
        var monday = new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(monday.AddHours(-5), DatabaseBackupScheduler.DueSlotUtc(monday, "Daily", "02:00", zone));
        Assert.Null(DatabaseBackupScheduler.DueSlotUtc(monday, "Daily", "08:00", zone));
        Assert.Equal(monday.AddHours(-5), DatabaseBackupScheduler.DueSlotUtc(monday.AddDays(2), "Weekly", "02:00", zone));
        Assert.Null(DatabaseBackupScheduler.DueSlotUtc(monday, "Monthly", "02:00", zone));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(5, 59, 0)]
    [InlineData(6, 0, 6)]
    [InlineData(12, 0, 12)]
    [InlineData(18, 0, 18)]
    [InlineData(23, 59, 18)]
    public void Six_hour_slots_use_local_clock(int hour, int minute, int expectedHour)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("TestVN", TimeSpan.FromHours(7), "VN", "VN");
        var midnight = new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
        Assert.Equal(midnight.AddHours(expectedHour), DatabaseBackupScheduler.DueSlotUtc(midnight.AddHours(hour).AddMinutes(minute), "Every6Hours", "00:00", zone));
    }

    [Fact]
    public void Six_hour_slots_respect_anchor_and_previous_day()
    {
        var midnight = new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(midnight.AddHours(-4), DatabaseBackupScheduler.DueSlotUtc(midnight, "Every6Hours", "02:00", TimeZoneInfo.Utc));
        Assert.Equal(midnight.AddHours(2), DatabaseBackupScheduler.DueSlotUtc(midnight.AddHours(7), "Every6Hours", "02:00", TimeZoneInfo.Utc));
        Assert.Null(DatabaseBackupScheduler.DueSlotUtc(midnight, "Every6Hours", "bad", TimeZoneInfo.Utc));
    }
}
