using System.Globalization;
using Dynpost.Application.Common;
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
/// A plan's schedule as the UI edits it.
/// </summary>
/// <param name="Kind"><c>interval</c> (every <paramref name="EveryMinutes"/>) or <c>weekly</c> (at <paramref name="At"/> on <paramref name="Days"/>).</param>
/// <param name="At">The time of day, <c>HH:mm</c>, in the computer's time zone.</param>
/// <param name="Days">Days of the week: <c>mon</c>, <c>tue</c>, … <c>sun</c>.</param>
/// <param name="NextRun">When the plan runs next; <c>null</c> when the schedule is off.</param>
public sealed record RunScheduleDto(
    bool Enabled,
    string Kind,
    int? EveryMinutes = null,
    string? At = null,
    IReadOnlyList<string>? Days = null,
    DateTimeOffset? NextRun = null);

/// <summary>Converts schedules to and from <see cref="RunScheduleDto"/>, and keeps them in step with their plans.</summary>
public static class RunSchedules
{
    public const string Interval = "interval";
    public const string Weekly = "weekly";

    private static readonly string[] DayNames = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    public static RunScheduleDto ToDto(RunSchedule schedule, DateTimeOffset now, TimeZoneInfo zone)
    {
        var next = schedule.Enabled ? schedule.NextAfter(now > schedule.Since ? now : schedule.Since, zone) : null;
        return schedule.Rule switch
        {
            IntervalRule interval => new RunScheduleDto(schedule.Enabled, Interval, EveryMinutes: (int)interval.Every.TotalMinutes, NextRun: next),
            WeeklyRule weekly => new RunScheduleDto(
                schedule.Enabled,
                Weekly,
                At: weekly.At.ToString("HH:mm", CultureInfo.InvariantCulture),
                Days: weekly.Days.Order().Select(day => DayNames[(int)day]).ToList(),
                NextRun: next),
        };
    }

    /// <summary>The rule a DTO describes, or why it is not a valid one.</summary>
    public static Result<ScheduleRule> ParseRule(RunScheduleDto dto)
    {
        switch (dto.Kind)
        {
            case Interval:
                if (dto.EveryMinutes is not { } minutes || minutes <= 0)
                {
                    return new Error(ErrorCodes.InvalidRequest, "Say how many minutes apart the runs are.");
                }

                return new IntervalRule(TimeSpan.FromMinutes(minutes));
            case Weekly:
                if (!TimeOnly.TryParseExact(dto.At ?? string.Empty, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                {
                    return new Error(ErrorCodes.InvalidRequest, $"'{dto.At}' is not a time of day (HH:mm).");
                }

                var days = new List<DayOfWeek>();
                foreach (var name in dto.Days ?? [])
                {
                    var index = Array.IndexOf(DayNames, name.ToLowerInvariant());
                    if (index < 0)
                    {
                        return new Error(ErrorCodes.InvalidRequest, $"'{name}' is not a day of the week.");
                    }

                    if (!days.Contains((DayOfWeek)index))
                    {
                        days.Add((DayOfWeek)index);
                    }
                }

                return new WeeklyRule(at, days.Order().ToList());
            default:
                return new Error(ErrorCodes.InvalidRequest, $"'{dto.Kind}' is not a kind of schedule: use '{Interval}' or '{Weekly}'.");
        }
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

/// <summary>
/// Sets the schedule of a run plan, or removes it when <c>schedule</c> is <c>null</c>. An interval
/// is counted from now, whenever the schedule is saved.
/// </summary>
public sealed class SetRunSchedule(IRunScheduleStore schedules, IRunPlanStore plans, CurrentWorkspace current, TimeProvider time)
{
    public async Task<Result<RunScheduleDto?>> ExecuteAsync(string path, RunScheduleDto? schedule, CancellationToken cancellationToken = default)
    {
        var root = current.RequireRoot();
        var parsed = RunPlanPaths.Parse(path);
        if (!root.IsSuccess || !parsed.IsSuccess)
        {
            return root.IsSuccess ? parsed.Error! : root.Error!;
        }

        RunSchedule? updated = null;
        var now = time.GetUtcNow();
        if (schedule is not null)
        {
            if (!plans.Exists(root.Value, parsed.Value))
            {
                return new Error(ErrorCodes.NotFound, $"The run plan '{path}' does not exist.");
            }

            var rule = RunSchedules.ParseRule(schedule);
            if (!rule.IsSuccess)
            {
                return rule.Error!;
            }

            updated = new RunSchedule(rule.Value, schedule.Enabled, now);
            var problems = updated.Validate();
            if (problems.Count > 0)
            {
                return new Error(ErrorCodes.InvalidRequest, string.Join(" ", problems));
            }
        }

        var read = await schedules.ReadAsync(root.Value, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error!;
        }

        var all = new Dictionary<string, RunSchedule>(read.Value, StringComparer.Ordinal);
        if (updated is null)
        {
            if (!all.Remove(parsed.Value.Value))
            {
                return (RunScheduleDto?)null;
            }
        }
        else
        {
            all[parsed.Value.Value] = updated;
        }

        var written = await schedules.WriteAsync(root.Value, all, cancellationToken);
        if (!written.IsSuccess)
        {
            return written.Error!;
        }

        return updated is null ? null : RunSchedules.ToDto(updated, now, time.LocalTimeZone);
    }
}
