using Dynpost.Domain.Runs;

namespace Dynpost.Domain.Tests.Runs;

public class RunScheduleTests
{
    private static readonly DateTimeOffset Since = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    // A fixed zone (UTC+1) keeps the tests independent of the machine's.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(1), "Test", "Test");

    private static RunSchedule Every(int minutes, bool enabled = true) =>
        new(new IntervalRule(TimeSpan.FromMinutes(minutes)), enabled, Since);

    private static RunSchedule Weekly(string at, params DayOfWeek[] days) =>
        new(new WeeklyRule(TimeOnly.Parse(at), days), true, Since);

    [Fact]
    public void AnInterval_CountsFromWhenItWasSet()
    {
        var schedule = Every(30);

        Assert.Equal(Since.AddMinutes(30), schedule.NextAfter(Since, Zone));
        Assert.Equal(Since.AddMinutes(30), schedule.NextAfter(Since.AddMinutes(-5), Zone));
        Assert.Equal(Since.AddMinutes(60), schedule.NextAfter(Since.AddMinutes(30), Zone));
        Assert.Equal(Since.AddMinutes(120), schedule.NextAfter(Since.AddMinutes(95), Zone));
    }

    [Fact]
    public void AWeeklyRule_RunsAtItsLocalTimeOnItsDays()
    {
        // 1 Dec 2026 is a Tuesday; 09:00 UTC is 10:00 in the test zone.
        var schedule = Weekly("08:30", DayOfWeek.Tuesday, DayOfWeek.Thursday);

        var next = schedule.NextAfter(Since, Zone);

        Assert.Equal(new DateTimeOffset(2026, 12, 3, 8, 30, 0, TimeSpan.FromHours(1)), next);
    }

    [Fact]
    public void AWeeklyRule_RunsLaterTheSameDay_AndAWeekLaterWhenThatIsTheOnlyDay()
    {
        Assert.Equal(
            new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.FromHours(1)),
            Weekly("18:00", DayOfWeek.Tuesday).NextAfter(Since, Zone));
        Assert.Equal(
            new DateTimeOffset(2026, 12, 8, 7, 0, 0, TimeSpan.FromHours(1)),
            Weekly("07:00", DayOfWeek.Tuesday).NextAfter(Since, Zone));
    }

    [Fact]
    public void IsDue_WhenATimePassesInTheWindow_AndOnlyIfEnabled()
    {
        Assert.True(Every(30).IsDue(Since.AddMinutes(29), Since.AddMinutes(31), Zone));
        Assert.False(Every(30).IsDue(Since.AddMinutes(31), Since.AddMinutes(40), Zone));
        Assert.False(Every(30, enabled: false).IsDue(Since.AddMinutes(29), Since.AddMinutes(31), Zone));
    }

    [Fact]
    public void IsDue_NeverBeforeTheScheduleWasSet()
    {
        Assert.False(Every(30).IsDue(Since.AddDays(-1), Since.AddMinutes(10), Zone));
    }

    [Fact]
    public void Validate_RefusesTooShortIntervalsAndWeeksWithoutDays()
    {
        Assert.Empty(Every(1).Validate());
        Assert.NotEmpty(new RunSchedule(new IntervalRule(TimeSpan.FromSeconds(30)), true, Since).Validate());
        Assert.NotEmpty(Weekly("09:00").Validate());
    }

    [Fact]
    public void WeeklyRules_AreEqualWhateverTheOrderOfTheirDays()
    {
        Assert.Equal(
            new WeeklyRule(new TimeOnly(9, 0), [DayOfWeek.Monday, DayOfWeek.Friday]),
            new WeeklyRule(new TimeOnly(9, 0), [DayOfWeek.Friday, DayOfWeek.Monday]));
    }
}
