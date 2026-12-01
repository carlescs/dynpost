namespace Dynpost.Domain.Runs;

/// <summary>When a scheduled run plan runs.</summary>
public closed record ScheduleRule;

/// <summary>Every <paramref name="Every"/>, counted from when the schedule was set.</summary>
public sealed record IntervalRule(TimeSpan Every) : ScheduleRule;

/// <summary>At a time of day (in the computer's time zone) on some days of the week.</summary>
public sealed record WeeklyRule(TimeOnly At, IReadOnlyList<DayOfWeek> Days) : ScheduleRule
{
    public bool Equals(WeeklyRule? other) =>
        other is not null && At == other.At && Days.Order().SequenceEqual(other.Days.Order());

    public override int GetHashCode() => HashCode.Combine(At, Days.Aggregate(0, (bits, day) => bits | (1 << (int)day)));
}

/// <summary>
/// A run plan's schedule: the app starts the plan in the background each time the rule says, while
/// it runs with the plan's workspace open. Times the app missed (closed, or another workspace open)
/// are skipped, not caught up.
/// </summary>
/// <param name="Enabled">Whether the plan runs; a disabled schedule is kept for later.</param>
/// <param name="Since">When the schedule was set; intervals are counted from it.</param>
public sealed record RunSchedule(ScheduleRule Rule, bool Enabled, DateTimeOffset Since)
{
    /// <summary>The shortest interval accepted.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);

    /// <summary>The longest interval accepted.</summary>
    public static readonly TimeSpan MaxInterval = TimeSpan.FromDays(31);

    /// <summary>Problems that keep the schedule from being used; empty when it is valid.</summary>
    public IReadOnlyList<string> Validate() => Rule switch
    {
        IntervalRule interval when interval.Every < MinInterval => ["Run at most once a minute."],
        IntervalRule interval when interval.Every > MaxInterval => ["Run at least once every 31 days."],
        IntervalRule => [],
        WeeklyRule weekly when weekly.Days.Count == 0 => ["Pick at least one day."],
        WeeklyRule => [],
    };

    /// <summary>
    /// The first time after <paramref name="after"/> the rule says the plan runs, whether or not
    /// the schedule is enabled; <c>null</c> when the rule never runs.
    /// </summary>
    /// <param name="zone">The time zone of a <see cref="WeeklyRule"/>'s time of day.</param>
    public DateTimeOffset? NextAfter(DateTimeOffset after, TimeZoneInfo zone) => Rule switch
    {
        IntervalRule interval => NextInterval(interval.Every, after),
        WeeklyRule weekly => NextWeekly(weekly, after, zone),
    };

    /// <summary>Whether the plan was due to start in (<paramref name="from"/>, <paramref name="to"/>].</summary>
    public bool IsDue(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone) =>
        Enabled
        && Validate().Count == 0
        && NextAfter(from > Since ? from : Since, zone) is { } next
        && next <= to;

    private DateTimeOffset? NextInterval(TimeSpan every, DateTimeOffset after)
    {
        if (every <= TimeSpan.Zero)
        {
            return null;
        }

        if (after < Since)
        {
            return Since + every;
        }

        var passed = (after - Since).Ticks / every.Ticks;
        return Since + TimeSpan.FromTicks(every.Ticks * (passed + 1));
    }

    private static DateTimeOffset? NextWeekly(WeeklyRule rule, DateTimeOffset after, TimeZoneInfo zone)
    {
        if (rule.Days.Count == 0)
        {
            return null;
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        // Today's time may have passed, so a week and a day covers every case.
        for (var offset = 0; offset <= 7; offset++)
        {
            var day = today.AddDays(offset);
            if (!rule.Days.Contains(day.DayOfWeek))
            {
                continue;
            }

            var local = day.ToDateTime(rule.At, DateTimeKind.Unspecified);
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

        return null;
    }
}
