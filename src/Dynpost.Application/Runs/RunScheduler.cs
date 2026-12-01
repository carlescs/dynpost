using System.Diagnostics;
using System.Globalization;
using Dynpost.Application.Common;
using Dynpost.Application.Settings;
using Dynpost.Application.Workspaces;

namespace Dynpost.Application.Runs;

/// <summary>What happened to a scheduled run, to tell the user about it.</summary>
/// <param name="Root">The folder of the plan's workspace, which may not be the open one.</param>
/// <param name="Path">The workspace path of the plan.</param>
/// <param name="PlanName">The plan's name, or its file name when it couldn't be read.</param>
/// <param name="RunId">The run, to show its results; <c>null</c> when it didn't start.</param>
/// <param name="State">
/// <c>started</c>, then <c>completed</c>, <c>cancelled</c> or <c>failed</c> when it ends;
/// <c>notStarted</c> when it couldn't start.
/// </param>
/// <param name="Passed">Whether a completed run met its thresholds; <c>null</c> otherwise, or when it has none.</param>
/// <param name="Message">One line about the outcome, such as the requests sent and errors.</param>
public sealed record ScheduledRunNotice(
    string Root,
    string Path,
    string PlanName,
    string? RunId,
    string State,
    bool? Passed,
    string Message)
{
    /// <summary>The name of the plan's workspace folder.</summary>
    public string Workspace => System.IO.Path.GetFileName(Root.TrimEnd('/', '\\')) is { Length: > 0 } name ? name : Root;

    /// <summary>A short headline, such as <c>Checkout smoke passed</c>.</summary>
    public string Title => State switch
    {
        "started" => $"{PlanName} started",
        "completed" when Passed == false => $"{PlanName} failed its thresholds",
        "completed" when Passed == true => $"{PlanName} passed",
        "completed" => $"{PlanName} finished",
        "cancelled" => $"{PlanName} was stopped",
        "failed" => $"{PlanName} failed",
        _ => $"{PlanName} didn't run",
    };
}

/// <summary>Starts a run of the plan at a path of the workspace at a root, as <see cref="StartRun"/> does with a large run confirmed.</summary>
public delegate Task<Result<StartedRunDto>> StartScheduledRun(string root, string path, CancellationToken cancellationToken);

/// <summary>
/// Starts the scheduled plans of every workspace with schedules (those the user's settings list,
/// and the open one) in the background when they are due, whichever workspace is open, like the
/// Run button does (a large run needs no confirmation: scheduling it was the go-ahead), and
/// reports each start and outcome. Only times that pass while the app runs count; missed ones are
/// skipped. A plan that is still running when it is due again is not started twice.
/// </summary>
public sealed class RunScheduler(
    IRunScheduleStore schedules,
    CurrentWorkspace current,
    RunRegistry registry,
    StartScheduledRun startRun,
    TimeProvider time,
    IAppSettingsStore? settings = null)
{
    /// <summary>How often the schedules are checked.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Action<ScheduledRunNotice> _notify = _ => { };
    private ITimer? _timer;
    private DateTimeOffset? _checkedUntil;

    /// <summary>Checks the schedules every <see cref="CheckEvery"/> from now on, reporting to <paramref name="notify"/>.</summary>
    public void Start(Action<ScheduledRunNotice> notify)
    {
        _notify = notify;
        _checkedUntil ??= time.GetUtcNow();
        _timer ??= time.CreateTimer(_ => _ = TickAsync(), null, CheckEvery, CheckEvery);
    }

    /// <summary>
    /// Starts the plans that became due since the last check (or since <see cref="Start"/>, so
    /// times missed before the app started are skipped).
    /// </summary>
    public async Task TickAsync(CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            var now = time.GetUtcNow();
            var from = _checkedUntil ?? now;
            _checkedUntil = now;
            if (from >= now)
            {
                return;
            }

            var roots = new List<string>(await ScheduledWorkspaces.ListAsync(settings, cancellationToken));
            if (current.Root is { } open && !roots.Contains(open, StringComparer.Ordinal))
            {
                roots.Add(open);
            }

            foreach (var root in roots)
            {
                // A workspace that was moved or deleted reads as having no schedules.
                var read = await schedules.ReadAsync(root, cancellationToken);
                if (!read.IsSuccess)
                {
                    continue;
                }

                foreach (var (path, schedule) in read.Value.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    if (schedule.IsDue(from, now, time.LocalTimeZone))
                    {
                        await StartAsync(root, path, cancellationToken);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // A failed check must never stop the timer or the app.
            Trace.TraceError($"Checking the run schedules failed: {ex}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StartAsync(string root, string path, CancellationToken cancellationToken)
    {
        var fileName = Path.GetFileName(path);
        if (registry.IsBusy(root, path))
        {
            Notify(new ScheduledRunNotice(root, path, fileName, null, "notStarted", null, "It was still running from before, so it wasn't started again."));
            return;
        }

        var started = await startRun(root, path, cancellationToken);
        if (!started.IsSuccess)
        {
            Notify(new ScheduledRunNotice(root, path, fileName, null, "notStarted", null, started.Error!.Message));
            return;
        }

        var run = registry.Find(started.Value.RunId);
        var name = run?.Plan.Name is { Length: > 0 } planName ? planName : fileName;
        Notify(new ScheduledRunNotice(root, path, name, started.Value.RunId, "started", null, "Started on schedule."));
        if (run is not null)
        {
            _ = ReportWhenDoneAsync(run, name);
        }
    }

    private async Task ReportWhenDoneAsync(ActiveRun run, string name)
    {
        await run.Persistence;
        var result = run.ToDto();
        // A plan without thresholds neither passes nor fails.
        var passed = result.Thresholds.Count > 0 ? result.Passed : null;
        Notify(new ScheduledRunNotice(run.Root, run.PlanPath, name, run.RunId, result.State, passed, Summary(result)));
    }

    /// <summary>One line about a finished run: what it sent, how it went and its thresholds.</summary>
    public static string Summary(RunResultDto run)
    {
        var total = run.Total;
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{total.Samples:N0} requests, {total.ErrorPercent:0.##}% errors, p95 {total.P95:0.#} ms.");
        var verdict = run.State switch
        {
            "completed" when run.Passed == true && run.Thresholds.Count > 0 => " Thresholds passed.",
            "completed" when run.Passed == false => $" {run.Thresholds.Count(t => !t.Passed)} threshold(s) failed.",
            "cancelled" => " Stopped before the end.",
            "failed" => run.Message is { Length: > 0 } why ? $" Failed: {why}" : " Failed.",
            _ => string.Empty,
        };
        return line + verdict;
    }

    private void Notify(ScheduledRunNotice notice)
    {
        try
        {
            _notify(notice);
        }
        catch (Exception ex)
        {
            Trace.TraceError($"Reporting a scheduled run failed: {ex}");
        }
    }
}
