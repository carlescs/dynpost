using System.Globalization;
using Dynpost.Application.Common;
using Dynpost.Application.Settings;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Runs;
using Dynpost.Domain.Workspaces;

namespace Dynpost.Application.Runs;

/// <summary>
/// Keeps the schedules of a workspace's run plans in its local (git-ignored) folder, keyed by plan
/// path: when to run a plan is a choice of this computer, not of everyone who shares the plan.
/// </summary>
public interface IRunScheduleStore
{
    /// <summary>The schedules of the workspace's plans, by plan path; empty when there are none.</summary>
    Task<Result<IReadOnlyDictionary<string, RunSchedule>>> ReadAsync(string root, CancellationToken cancellationToken = default);

    /// <summary>Replaces all the schedules of the workspace.</summary>
    Task<Result<Unit>> WriteAsync(string root, IReadOnlyDictionary<string, RunSchedule> schedules, CancellationToken cancellationToken = default);
}

/// <summary>
/// A plan's schedule as the UI edits it. Times of day are <c>HH:mm</c> in the computer's time zone;
/// days are <c>mon</c>, <c>tue</c>, … <c>sun</c>.
/// </summary>
/// <param name="Kind">
/// <c>interval</c>: every <paramref name="EveryMinutes"/>, counted from when it was saved, or, with
/// <paramref name="From"/>, <paramref name="To"/> and <paramref name="Days"/>, lined up on the clock
/// from <paramref name="From"/> to <paramref name="To"/> on those days. <c>times</c>: at
/// <paramref name="Times"/> on <paramref name="Days"/>. <c>hours</c>: at <paramref name="Minute"/>
/// past <paramref name="Hours"/> on <paramref name="Days"/>. <c>cron</c>: when <paramref name="Cron"/> says.
/// </param>
/// <param name="NextRuns">The next few times the plan runs; empty when the schedule is off. Set by the host.</param>
public sealed record RunScheduleDto(
    bool Enabled,
    string Kind,
    int? EveryMinutes = null,
    string? From = null,
    string? To = null,
    IReadOnlyList<string>? Times = null,
    int? Minute = null,
    IReadOnlyList<int>? Hours = null,
    IReadOnlyList<string>? Days = null,
    string? Cron = null,
    IReadOnlyList<DateTimeOffset>? NextRuns = null);

/// <summary>The next runs of a schedule being edited, or why it isn't valid.</summary>
public sealed record RunSchedulePreviewDto(IReadOnlyList<DateTimeOffset> NextRuns, string? Error);

/// <summary>Converts schedules to and from <see cref="RunScheduleDto"/>, and keeps them in step with their plans.</summary>
public static class RunSchedules
{
    public const string Interval = "interval";
    public const string Times = "times";
    public const string Hours = "hours";
    public const string Cron = "cron";

    /// <summary>How many of the next runs a schedule reports.</summary>
    public const int PreviewCount = 3;

    private static readonly string[] DayNames = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    public static RunScheduleDto ToDto(RunSchedule schedule, DateTimeOffset now, TimeZoneInfo zone)
    {
        IReadOnlyList<DateTimeOffset> next = schedule.Enabled ? schedule.NextRuns(now, zone, PreviewCount) : [];
        return schedule.Rule switch
        {
            IntervalRule interval => new RunScheduleDto(schedule.Enabled, Interval, EveryMinutes: Minutes(interval.Every), NextRuns: next),
            WindowRule window => new RunScheduleDto(
                schedule.Enabled,
                Interval,
                EveryMinutes: Minutes(window.Every),
                From: Format(window.From),
                To: Format(window.To),
                Days: DaysOf(window.Days),
                NextRuns: next),
            TimesRule times => new RunScheduleDto(
                schedule.Enabled, Times, Times: times.Times.Order().Select(Format).ToList(), Days: DaysOf(times.Days), NextRuns: next),
            HoursRule hours => new RunScheduleDto(
                schedule.Enabled, Hours, Minute: hours.Minute, Hours: hours.Hours.Order().ToList(), Days: DaysOf(hours.Days), NextRuns: next),
            CronRule cron => new RunScheduleDto(schedule.Enabled, Cron, Cron: cron.Expression.Text, NextRuns: next),
        };
    }

    /// <summary>The rule a DTO describes, or why it is not a valid one.</summary>
    public static Result<ScheduleRule> ParseRule(RunScheduleDto dto) => dto.Kind switch
    {
        Interval => ParseInterval(dto),
        Times => ParseTimes(dto),
        Hours => ParseHours(dto),
        Cron => CronExpression.TryParse(dto.Cron, out var expression, out var problem)
            ? new CronRule(expression!)
            : Invalid(problem!),
        _ => Invalid($"'{dto.Kind}' is not a kind of schedule: use '{Interval}', '{Times}', '{Hours}' or '{Cron}'."),
    };

    /// <summary>Runs every few minutes, all the time or within a window of the day.</summary>
    private static Result<ScheduleRule> ParseInterval(RunScheduleDto dto)
    {
        if (dto.EveryMinutes is not { } minutes || minutes <= 0)
        {
            return Invalid("Say how many minutes apart the runs are.");
        }

        var every = TimeSpan.FromMinutes(minutes);
        if (dto.From is null && dto.To is null && dto.Days is null)
        {
            return new IntervalRule(every);
        }

        var from = ParseTime(dto.From ?? "00:00");
        if (!from.IsSuccess)
        {
            return from.Error!;
        }

        var to = ParseTime(dto.To ?? "23:59");
        if (!to.IsSuccess)
        {
            return to.Error!;
        }

        var days = ParseDays(dto.Days);
        return days.IsSuccess ? new WindowRule(every, from.Value, to.Value, days.Value) : days.Error!;
    }

    /// <summary>Runs at set times of the day.</summary>
    private static Result<ScheduleRule> ParseTimes(RunScheduleDto dto)
    {
        var times = new List<TimeOnly>();
        foreach (var text in dto.Times ?? [])
        {
            var time = ParseTime(text);
            if (!time.IsSuccess)
            {
                return time.Error!;
            }

            times.Add(time.Value);
        }

        var days = ParseDays(dto.Days);
        return days.IsSuccess ? new TimesRule(times.Distinct().Order().ToList(), days.Value) : days.Error!;
    }

    /// <summary>Runs at a minute of chosen hours.</summary>
    private static Result<ScheduleRule> ParseHours(RunScheduleDto dto)
    {
        var days = ParseDays(dto.Days);
        return days.IsSuccess
            ? new HoursRule(dto.Minute ?? 0, (dto.Hours ?? []).Distinct().Order().ToList(), days.Value)
            : days.Error!;
    }

    /// <summary>A schedule from a DTO, starting <paramref name="since"/>, or why it is not valid.</summary>
    public static Result<RunSchedule> Parse(RunScheduleDto dto, DateTimeOffset since)
    {
        var rule = ParseRule(dto);
        if (!rule.IsSuccess)
        {
            return rule.Error!;
        }

        var schedule = new RunSchedule(rule.Value, dto.Enabled, since);
        var problems = schedule.Validate();
        return problems.Count == 0 ? schedule : Invalid(string.Join(" ", problems));
    }

    /// <summary>
    /// Points the schedules of the plans at <paramref name="moves"/>' keys to their new paths. The
    /// schedules are local and only a convenience, so a failure is ignored.
    /// </summary>
    public static async Task MoveAsync(
        IRunScheduleStore? store,
        string root,
        IReadOnlyDictionary<string, string> moves,
        CancellationToken cancellationToken)
    {
        if (store is null || moves.Count == 0)
        {
            return;
        }

        await UpdateAsync(store, root, schedules =>
        {
            var changed = false;
            foreach (var (from, to) in moves)
            {
                if (from != to && schedules.Remove(from, out var schedule))
                {
                    schedules[to] = schedule;
                    changed = true;
                }
            }

            return changed;
        }, cancellationToken);
    }

    /// <summary>Drops the schedules of deleted plans; a failure is ignored.</summary>
    public static async Task DeleteAsync(IRunScheduleStore? store, string root, IEnumerable<string> plans, CancellationToken cancellationToken)
    {
        if (store is null)
        {
            return;
        }

        var deleted = plans.ToList();
        await UpdateAsync(store, root, schedules => deleted.Aggregate(false, (changed, plan) => schedules.Remove(plan) || changed), cancellationToken);
    }

    private static int Minutes(TimeSpan span) => (int)span.TotalMinutes;

    private static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static List<string> DaysOf(IEnumerable<DayOfWeek> days) => days.Distinct().Order().Select(day => DayNames[(int)day]).ToList();

    private static Error Invalid(string message) => new(ErrorCodes.InvalidRequest, message);

    private static Result<TimeOnly> ParseTime(string? text) =>
        TimeOnly.TryParseExact(text?.Trim() ?? string.Empty, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : Invalid($"'{text}' is not a time of day (HH:mm).");

    private static Result<IReadOnlyList<DayOfWeek>> ParseDays(IReadOnlyList<string>? names)
    {
        var days = new List<DayOfWeek>();
        foreach (var name in names ?? [])
        {
            var index = Array.IndexOf(DayNames, name.ToLowerInvariant());
            if (index < 0)
            {
                return Invalid($"'{name}' is not a day of the week.");
            }

            days.Add((DayOfWeek)index);
        }

        return days.Distinct().Order().ToList();
    }

    private static async Task UpdateAsync(
        IRunScheduleStore store,
        string root,
        Func<Dictionary<string, RunSchedule>, bool> change,
        CancellationToken cancellationToken)
    {
        var read = await store.ReadAsync(root, cancellationToken);
        if (!read.IsSuccess || read.Value.Count == 0)
        {
            return;
        }

        var schedules = new Dictionary<string, RunSchedule>(read.Value, StringComparer.Ordinal);
        if (change(schedules))
        {
            await store.WriteAsync(root, schedules, cancellationToken);
        }
    }
}

/// <summary>The schedule of a run plan, or <c>null</c> when it has none.</summary>
public sealed class GetRunSchedule(IRunScheduleStore schedules, CurrentWorkspace current, TimeProvider time)
{
    public async Task<Result<RunScheduleDto?>> ExecuteAsync(string path, CancellationToken cancellationToken = default)
    {
        var root = current.RequireRoot();
        var parsed = RunPlanPaths.Parse(path);
        if (!root.IsSuccess || !parsed.IsSuccess)
        {
            return root.IsSuccess ? parsed.Error! : root.Error!;
        }

        var read = await schedules.ReadAsync(root.Value, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error!;
        }

        return read.Value.TryGetValue(parsed.Value.Value, out var schedule)
            ? RunSchedules.ToDto(schedule, time.GetUtcNow(), time.LocalTimeZone)
            : (RunScheduleDto?)null;
    }
}

/// <summary>The next runs of a schedule as it is being edited, as if it were saved now, or why it isn't valid.</summary>
public sealed class PreviewRunSchedule(TimeProvider time)
{
    public RunSchedulePreviewDto Execute(RunScheduleDto schedule)
    {
        var now = time.GetUtcNow();
        var parsed = RunSchedules.Parse(schedule with { Enabled = true }, now);
        return parsed.IsSuccess
            ? new RunSchedulePreviewDto(parsed.Value.NextRuns(now, time.LocalTimeZone, RunSchedules.PreviewCount), null)
            : new RunSchedulePreviewDto([], parsed.Error!.Message);
    }
}

/// <summary>
/// Sets the schedule of a run plan, or removes it when <c>schedule</c> is <c>null</c>. A schedule
/// counts from now, whenever it is saved. The workspace is remembered in the user's settings while
/// it has schedules, so they run whichever workspace is open.
/// </summary>
public sealed class SetRunSchedule(
    IRunScheduleStore schedules,
    IRunPlanStore plans,
    CurrentWorkspace current,
    TimeProvider time,
    IAppSettingsStore? settings = null)
{
    public async Task<Result<RunScheduleDto?>> ExecuteAsync(string path, RunScheduleDto? schedule, CancellationToken cancellationToken = default)
    {
        var root = current.RequireRoot();
        var parsed = RunPlanPaths.Parse(path);
        if (!root.IsSuccess || !parsed.IsSuccess)
        {
            return root.IsSuccess ? parsed.Error! : root.Error!;
        }

        var now = time.GetUtcNow();
        var valid = schedule is null ? Result<RunSchedule?>.Success(null) : Parse(root.Value, parsed.Value, path, schedule, now);
        if (!valid.IsSuccess)
        {
            return valid.Error!;
        }

        var updated = valid.Value;
        var read = await schedules.ReadAsync(root.Value, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error!;
        }

        var all = new Dictionary<string, RunSchedule>(read.Value, StringComparer.Ordinal);
        if (updated is not null)
        {
            all[parsed.Value.Value] = updated;
        }
        else if (!all.Remove(parsed.Value.Value))
        {
            return (RunScheduleDto?)null;
        }

        var written = await schedules.WriteAsync(root.Value, all, cancellationToken);
        if (!written.IsSuccess)
        {
            return written.Error!;
        }

        await ScheduledWorkspaces.RememberAsync(settings, root.Value, all.Count > 0, cancellationToken);
        return updated is null ? null : RunSchedules.ToDto(updated, now, time.LocalTimeZone);
    }

    /// <summary>The schedule for <paramref name="plan"/>, which must exist.</summary>
    private Result<RunSchedule?> Parse(string root, WorkspacePath plan, string path, RunScheduleDto schedule, DateTimeOffset now)
    {
        if (!plans.Exists(root, plan))
        {
            return new Error(ErrorCodes.NotFound, $"The run plan '{path}' does not exist.");
        }

        var valid = RunSchedules.Parse(schedule, now);
        return valid.IsSuccess ? valid.Value : valid.Error!;
    }
}

/// <summary>The workspaces with schedules, kept in the user's settings so their plans run whichever workspace is open.</summary>
public static class ScheduledWorkspaces
{
    /// <summary>The workspace folders with schedules.</summary>
    public static async Task<IReadOnlyList<string>> ListAsync(IAppSettingsStore? settings, CancellationToken cancellationToken) =>
        settings is null ? [] : (await settings.LoadAsync(cancellationToken)).ScheduledWorkspaces ?? [];

    /// <summary>Adds the workspace to the list, or removes it from it; a failure to save is ignored.</summary>
    public static async Task RememberAsync(IAppSettingsStore? settings, string root, bool scheduled, CancellationToken cancellationToken)
    {
        if (settings is null)
        {
            return;
        }

        await settings.UpdateAsync(current =>
        {
            var roots = current.ScheduledWorkspaces ?? [];
            var listed = roots.Contains(root, StringComparer.Ordinal);
            if (listed == scheduled)
            {
                return current;
            }

            var updated = scheduled ? [.. roots, root] : roots.Where(r => r != root).ToList();
            return current with { ScheduledWorkspaces = updated.Count == 0 ? null : updated };
        }, cancellationToken);
    }
}
