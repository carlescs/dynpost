namespace Dynpost.Domain.Runs;

/// <summary>When a scheduled run plan runs.</summary>
public closed record ScheduleRule;

/// <summary>Every <paramref name="Every"/>, counted from when the schedule was set.</summary>
public sealed record IntervalRule(TimeSpan Every) : ScheduleRule;

/// <summary>
/// Every <paramref name="Every"/> from <paramref name="From"/> until <paramref name="To"/> (both
/// included when they fall on the beat), on some days of the week: lined up on the clock, so every
/// 15 minutes from 09:00 runs at 09:00, 09:15, 09:30…
/// </summary>
public sealed record WindowRule(TimeSpan Every, TimeOnly From, TimeOnly To, IReadOnlyList<DayOfWeek> Days) : ScheduleRule
{
    public bool Equals(WindowRule? other) =>
        other is not null && Every == other.Every && From == other.From && To == other.To && Schedules.SameDays(Days, other.Days);

    public override int GetHashCode() => HashCode.Combine(Every, From, To, Schedules.DayBits(Days));
}

/// <summary>At some times of day on some days of the week.</summary>
public sealed record TimesRule(IReadOnlyList<TimeOnly> Times, IReadOnlyList<DayOfWeek> Days) : ScheduleRule
{
    public bool Equals(TimesRule? other) =>
        other is not null && Times.Order().SequenceEqual(other.Times.Order()) && Schedules.SameDays(Days, other.Days);

    public override int GetHashCode() => HashCode.Combine(Times.Count, Schedules.DayBits(Days));
}

/// <summary>At <paramref name="Minute"/> past some hours of the day, on some days of the week.</summary>
public sealed record HoursRule(int Minute, IReadOnlyList<int> Hours, IReadOnlyList<DayOfWeek> Days) : ScheduleRule
{
    public bool Equals(HoursRule? other) =>
        other is not null && Minute == other.Minute && Hours.Order().SequenceEqual(other.Hours.Order()) && Schedules.SameDays(Days, other.Days);

    public override int GetHashCode() => HashCode.Combine(Minute, Hours.Aggregate(0, (bits, hour) => bits | (1 << hour)), Schedules.DayBits(Days));
}

/// <summary>When a cron expression says.</summary>
public sealed record CronRule(CronExpression Expression) : ScheduleRule;

/// <summary>
/// A run plan's schedule: the app starts the plan in the background each time the rule says, while
/// it runs. Times of day are in the computer's time zone. Times the app missed (it wasn't running)
/// are skipped, not caught up.
/// </summary>
/// <param name="Enabled">Whether the plan runs; a disabled schedule is kept for later.</param>
/// <param name="Since">When the schedule was set: it never runs before, and intervals count from it.</param>
public sealed record RunSchedule(ScheduleRule Rule, bool Enabled, DateTimeOffset Since)
{
    /// <summary>The shortest interval accepted.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);

    /// <summary>The longest interval accepted.</summary>
    public static readonly TimeSpan MaxInterval = TimeSpan.FromDays(31);

    /// <summary>How far ahead the next run is looked for: a cron expression may match one day in four years.</summary>
    private const int SearchDays = (366 * 4) + 7;

    /// <summary>Problems that keep the schedule from being used; empty when it is valid.</summary>
    public IReadOnlyList<string> Validate() => Rule switch
    {
        IntervalRule interval when interval.Every < MinInterval => ["Run at most once a minute."],
        IntervalRule interval when interval.Every > MaxInterval => ["Run at least once every 31 days."],
        IntervalRule => [],
        WindowRule window when window.Every < MinInterval => ["Run at most once a minute."],
        WindowRule window when window.Every > TimeSpan.FromHours(24) => ["Within hours of the day, run at least once a day."],
        WindowRule window when window.To < window.From => ["The hours must end after they start."],
        WindowRule window when window.Days.Count == 0 => ["Pick at least one day."],
        WindowRule => [],
        TimesRule times when times.Times.Count == 0 => ["Pick at least one time of day."],
        TimesRule times when times.Days.Count == 0 => ["Pick at least one day."],
        TimesRule => [],
        HoursRule hours when hours.Minute is < 0 or > 59 => ["The minute must be between 0 and 59."],
        HoursRule hours when hours.Hours.Count == 0 || hours.Hours.Any(h => h is < 0 or > 23) => ["Pick at least one hour of the day."],
        HoursRule hours when hours.Days.Count == 0 => ["Pick at least one day."],
        HoursRule => [],
        CronRule cron when cron.Expression.TimesOfDay.Count == 0
            || Calendar(DateTimeOffset.UnixEpoch, TimeZoneInfo.Utc, cron.Expression.MatchesDate, cron.Expression.TimesOfDay) is null
            => ["The cron expression never matches a date."],
        CronRule => [],
    };

    /// <summary>
    /// The first time after <paramref name="after"/> the rule says the plan runs, whether or not
    /// the schedule is enabled; <c>null</c> when the rule never runs.
    /// </summary>
    /// <param name="zone">The time zone of the rule's times of day.</param>
    public DateTimeOffset? NextAfter(DateTimeOffset after, TimeZoneInfo zone)
    {
        if (after < Since)
        {
            after = Since;
        }

        return Rule switch
        {
            IntervalRule interval => NextInterval(interval.Every, after),
            WindowRule window => Calendar(after, zone, OnDays(window.Days), WindowTimes(window)),
            TimesRule times => Calendar(after, zone, OnDays(times.Days), times.Times.Distinct().Order().ToList()),
            HoursRule hours => Calendar(
                after, zone, OnDays(hours.Days), hours.Hours.Distinct().Order().Select(h => new TimeOnly(h, hours.Minute)).ToList()),
            CronRule cron => Calendar(after, zone, cron.Expression.MatchesDate, cron.Expression.TimesOfDay),
        };
    }

    /// <summary>The next <paramref name="count"/> times the plan runs after <paramref name="after"/>.</summary>
    public IReadOnlyList<DateTimeOffset> NextRuns(DateTimeOffset after, TimeZoneInfo zone, int count)
    {
        var runs = new List<DateTimeOffset>();
        while (runs.Count < count && NextAfter(after, zone) is { } next)
        {
            runs.Add(next);
            after = next;
        }

        return runs;
    }

    /// <summary>Whether the plan was due to start in (<paramref name="from"/>, <paramref name="to"/>].</summary>
    public bool IsDue(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone) =>
        Enabled
        && Validate().Count == 0
        && NextAfter(from, zone) is { } next
        && next <= to;

    private DateTimeOffset? NextInterval(TimeSpan every, DateTimeOffset after)
    {
        if (every <= TimeSpan.Zero)
        {
            return null;
        }

        var passed = (after - Since).Ticks / every.Ticks;
        return Since + TimeSpan.FromTicks(every.Ticks * (passed + 1));
    }

    private static Func<DateOnly, bool> OnDays(IReadOnlyList<DayOfWeek> days) => date => days.Contains(date.DayOfWeek);

    private static List<TimeOnly> WindowTimes(WindowRule window)
    {
        var times = new List<TimeOnly>();
        if (window.Every <= TimeSpan.Zero)
        {
            return times;
        }

        for (var at = window.From.ToTimeSpan(); at <= window.To.ToTimeSpan(); at += window.Every)
        {
            times.Add(TimeOnly.FromTimeSpan(at));
        }

        return times;
    }

    /// <summary>The first of <paramref name="times"/> (in order) on a day <paramref name="matches"/> after <paramref name="after"/>.</summary>
    private static DateTimeOffset? Calendar(
        DateTimeOffset after,
        TimeZoneInfo zone,
        Func<DateOnly, bool> matches,
        IReadOnlyList<TimeOnly> times)
    {
        if (times.Count == 0)
        {
            return null;
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        for (var offset = 0; offset <= SearchDays; offset++)
        {
            var day = today.AddDays(offset);
            if (!matches(day))
            {
                continue;
            }

            foreach (var time in times)
            {
                var local = day.ToDateTime(time, DateTimeKind.Unspecified);
                // A time skipped by a clock change runs once the clocks have moved on.
                while (zone.IsInvalidTime(local))
                {
                    local = local.AddMinutes(1);
                }

                var at = new DateTimeOffset(local, zone.GetUtcOffset(local));
                if (at > after)
                {
                    return at;
                }
            }
        }

        return null;
    }
}

internal static class Schedules
{
    public static int DayBits(IEnumerable<DayOfWeek> days) => days.Aggregate(0, (bits, day) => bits | (1 << (int)day));

    public static bool SameDays(IEnumerable<DayOfWeek> a, IEnumerable<DayOfWeek> b) => DayBits(a) == DayBits(b);
}
