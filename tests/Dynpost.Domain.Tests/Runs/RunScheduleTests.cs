using Dynpost.Domain.Runs;

namespace Dynpost.Domain.Tests.Runs;

public class RunScheduleTests
{
    // Tuesday 1 Dec 2026, 09:00 UTC, which is 10:00 in the test zone.
    private static readonly DateTimeOffset Since = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Plus1 = TimeSpan.FromHours(1);

    // A fixed zone (UTC+1) keeps the tests independent of the machine's.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Test", Plus1, "Test", "Test");

    private static readonly DayOfWeek[] Weekdays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    private static RunSchedule Schedule(ScheduleRule rule, bool enabled = true) => new(rule, enabled, Since);

    private static RunSchedule Every(int minutes, bool enabled = true) =>
        Schedule(new IntervalRule(TimeSpan.FromMinutes(minutes)), enabled);

    private static RunSchedule Cron(string expression)
    {
        Assert.True(CronExpression.TryParse(expression, out var parsed, out var error), error);
        return Schedule(new CronRule(parsed!));
    }

    private static DateTimeOffset Local(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, Plus1);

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
    public void AWindow_RunsOnTheClockBetweenItsHoursOnItsDays()
    {
        var schedule = Schedule(new WindowRule(TimeSpan.FromMinutes(20), new TimeOnly(9, 0), new TimeOnly(10, 40), Weekdays));

        Assert.Equal(
            [Local(1, 10, 20), Local(1, 10, 40), Local(2, 9, 0)],
            schedule.NextRuns(Since, Zone, 3));
        // Friday's last run is followed by Monday's first.
        Assert.Equal(Local(7, 9, 0), schedule.NextAfter(Local(4, 10, 40), Zone));
    }

    [Fact]
    public void SeveralTimesADay_RunAtEachOnTheirDays()
    {
        var schedule = Schedule(new TimesRule([new TimeOnly(17, 45), new TimeOnly(8, 30), new TimeOnly(12, 0)], [DayOfWeek.Tuesday, DayOfWeek.Thursday]));

        Assert.Equal(
            [Local(1, 12, 0), Local(1, 17, 45), Local(3, 8, 30)],
            schedule.NextRuns(Since, Zone, 3));
    }

    [Fact]
    public void HoursAtAMinute_RunAtThatMinutePastEachHour()
    {
        var schedule = Schedule(new HoursRule(5, [17, 9, 13], [DayOfWeek.Tuesday]));

        Assert.Equal(
            [Local(1, 13, 5), Local(1, 17, 5), Local(8, 9, 5)],
            schedule.NextRuns(Since, Zone, 3));
    }

    [Fact]
    public void ACronExpression_RunsWhenItMatches()
    {
        Assert.Equal(
            [Local(1, 10, 10), Local(1, 10, 20), Local(1, 10, 30)],
            Cron("*/10 9-17 * * 1-5").NextRuns(Since, Zone, 3));
        Assert.Equal(Local(4, 18, 0), Cron("0 18 * * fri").NextAfter(Since, Zone));
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, Plus1), Cron("@yearly").NextAfter(Since, Zone));
        Assert.Equal(new DateTimeOffset(2028, 2, 29, 6, 0, 0, Plus1), Cron("0 6 29 feb *").NextAfter(Since, Zone));
    }

    [Fact]
    public void ACronExpression_WithBothDayFields_RunsOnEither()
    {
        // The 15th (Tuesday) or any Sunday.
        Assert.Equal(
            [Local(6, 0), Local(13, 0), Local(15, 0)],
            Cron("0 0 15 * sun").NextRuns(Since, Zone, 3));
    }

    [Theory]
    [InlineData("* * * *")]
    [InlineData("60 * * * *")]
    [InlineData("* 24 * * *")]
    [InlineData("*/0 * * * *")]
    [InlineData("5-1 * * * *")]
    [InlineData("* * * smarch *")]
    public void InvalidCronExpressions_AreRefused(string expression)
    {
        Assert.False(CronExpression.TryParse(expression, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ACronExpressionThatNeverMatches_IsInvalid()
    {
        Assert.NotEmpty(Cron("0 0 31 feb *").Validate());
        Assert.Empty(Cron("0 0 29 feb *").Validate());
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
        Assert.False(Schedule(new TimesRule([new TimeOnly(9, 30)], Weekdays)).IsDue(Since.AddDays(-1), Since, Zone));
    }

    [Fact]
    public void Validate_RefusesSchedulesThatCantRun()
    {
        Assert.Empty(Every(1).Validate());
        Assert.NotEmpty(Schedule(new IntervalRule(TimeSpan.FromSeconds(30))).Validate());
        Assert.NotEmpty(Schedule(new TimesRule([new TimeOnly(9, 0)], [])).Validate());
        Assert.NotEmpty(Schedule(new TimesRule([], Weekdays)).Validate());
        Assert.NotEmpty(Schedule(new HoursRule(5, [], Weekdays)).Validate());
        Assert.NotEmpty(Schedule(new HoursRule(60, [9], Weekdays)).Validate());
        Assert.NotEmpty(Schedule(new WindowRule(TimeSpan.FromMinutes(10), new TimeOnly(18, 0), new TimeOnly(9, 0), Weekdays)).Validate());
    }

    [Fact]
    public void Rules_AreEqualWhateverTheOrderOfTheirLists()
    {
        Assert.Equal(
            new TimesRule([new TimeOnly(9, 0), new TimeOnly(12, 0)], [DayOfWeek.Monday, DayOfWeek.Friday]),
            new TimesRule([new TimeOnly(12, 0), new TimeOnly(9, 0)], [DayOfWeek.Friday, DayOfWeek.Monday]));
        Assert.Equal(new HoursRule(5, [9, 13], [DayOfWeek.Monday]), new HoursRule(5, [13, 9], [DayOfWeek.Monday]));
        Assert.True(CronExpression.TryParse("0  9 * * 1", out var a, out _));
        Assert.True(CronExpression.TryParse("0 9 * * 1", out var b, out _));
        Assert.Equal(new CronRule(a!), new CronRule(b!));
    }
}
