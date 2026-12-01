using Dynpost.Application.Common;
using Dynpost.Application.Runs;
using Dynpost.Application.Settings;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Runs;
using Dynpost.Domain.Workspaces;
using NSubstitute;

namespace Dynpost.Application.Tests.Runs;

public class RunSchedulerTests
{
    private const string Root = "/work/api";
    private const string PlanFile = "plans/smoke.run.yaml";
    private static readonly DateTimeOffset Since = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly IRunScheduleStore _schedules = Substitute.For<IRunScheduleStore>();
    private readonly IRunPlanStore _plans = Substitute.For<IRunPlanStore>();
    private readonly CurrentWorkspace _current = new();
    private readonly RunRegistry _registry = new();
    private readonly TestTime _time = new(Since);
    private readonly List<string> _started = [];
    private readonly List<ScheduledRunNotice> _notices = [];
    private Result<StartedRunDto>? _startResult;

    public RunSchedulerTests()
    {
        _current.Open(Root);
        UseSchedule(new RunSchedule(new IntervalRule(TimeSpan.FromMinutes(10)), true, Since));
    }

    private void UseSchedule(RunSchedule schedule) =>
        _schedules.ReadAsync(Root, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyDictionary<string, RunSchedule>>.Success(new Dictionary<string, RunSchedule> { [PlanFile] = schedule }));

    private RunScheduler Create(IAppSettingsStore? settings = null)
    {
        var scheduler = new RunScheduler(_schedules, _current, _registry, Start, _time, settings);
        scheduler.Start(_notices.Add);
        return scheduler;
    }

    private Task<Result<StartedRunDto>> Start(string root, string path, CancellationToken cancellationToken)
    {
        _started.Add(root == Root ? path : $"{root}:{path}");
        if (_startResult is { } result)
        {
            return Task.FromResult(result);
        }

        var run = new ActiveRun("run-1", root, path, Plan(), _time.GetUtcNow());
        _registry.Add(run);
        return Task.FromResult<Result<StartedRunDto>>(new StartedRunDto("run-1"));
    }

    private static RunPlan Plan() => new(
        "Smoke",
        [WorkspacePath.Parse("requests/users.yaml")],
        new RunLoad(1, 1, null, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, null),
        null,
        new Dictionary<string, RunAssertion>(),
        RunThresholds.None);

    [Fact]
    public async Task APlanDueSinceTheLastCheck_IsStartedAndReported()
    {
        var scheduler = Create();
        await scheduler.TickAsync();

        _time.Now = Since.AddMinutes(10).AddSeconds(5);
        await scheduler.TickAsync();

        Assert.Equal([PlanFile], _started);
        var notice = Assert.Single(_notices);
        Assert.Equal("started", notice.State);
        Assert.Equal("run-1", notice.RunId);
        Assert.Equal("Smoke", notice.PlanName);
    }

    [Fact]
    public async Task TheOutcome_IsReportedOnceTheRunIsSaved()
    {
        var scheduler = Create();
        await scheduler.TickAsync();
        _time.Now = Since.AddMinutes(10);
        await scheduler.TickAsync();

        var run = _registry.Find("run-1")!;
        run.Finish("completed");
        run.CompletePersistence(null);
        await Task.Delay(50);

        Assert.Equal(["started", "completed"], _notices.Select(n => n.State));
        Assert.Equal("Smoke finished", _notices[1].Title);
        Assert.Contains("0 requests", _notices[1].Message);
    }

    [Fact]
    public async Task TimesMissedBeforeTheAppStarted_AreSkipped()
    {
        _time.Now = Since.AddHours(5);
        var scheduler = Create();
        _time.Now = Since.AddHours(5).AddSeconds(15);

        await scheduler.TickAsync();

        Assert.Empty(_started);
    }

    [Fact]
    public async Task APlanNotDueYet_IsNotStarted()
    {
        var scheduler = Create();
        await scheduler.TickAsync();

        _time.Now = Since.AddMinutes(9);
        await scheduler.TickAsync();

        Assert.Empty(_started);
    }

    [Fact]
    public async Task ADisabledSchedule_NeverStarts()
    {
        UseSchedule(new RunSchedule(new IntervalRule(TimeSpan.FromMinutes(10)), false, Since));
        var scheduler = Create();
        await scheduler.TickAsync();

        _time.Now = Since.AddHours(1);
        await scheduler.TickAsync();

        Assert.Empty(_started);
    }

    [Fact]
    public async Task APlanThatCantStart_IsReportedWithTheReason()
    {
        _startResult = new Error(ErrorCodes.InvalidFile, "The plan is broken.");
        var scheduler = Create();
        await scheduler.TickAsync();

        _time.Now = Since.AddMinutes(10);
        await scheduler.TickAsync();

        var notice = Assert.Single(_notices);
        Assert.Equal("notStarted", notice.State);
        Assert.Null(notice.RunId);
        Assert.Equal("The plan is broken.", notice.Message);
        Assert.Equal("smoke.run.yaml didn't run", notice.Title);
    }

    [Fact]
    public async Task APlanStillRunning_IsNotStartedAgain()
    {
        _registry.Add(new ActiveRun("run-0", Root, PlanFile, Plan(), Since));
        var scheduler = Create();
        await scheduler.TickAsync();

        _time.Now = Since.AddMinutes(10);
        await scheduler.TickAsync();

        Assert.Empty(_started);
        Assert.Equal("notStarted", Assert.Single(_notices).State);
    }

    [Fact]
    public async Task TheSchedulesOfAWorkspaceThatIsNotOpen_RunToo()
    {
        const string other = "/work/other";
        var settings = Substitute.For<IAppSettingsStore>();
        settings.LoadAsync(Arg.Any<CancellationToken>()).Returns(AppSettings.Default with { ScheduledWorkspaces = [other] });
        _schedules.ReadAsync(other, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyDictionary<string, RunSchedule>>.Success(new Dictionary<string, RunSchedule>
            {
                ["plans/nightly.run.yaml"] = new(new IntervalRule(TimeSpan.FromMinutes(5)), true, Since),
            }));
        _current.Open("/work/third");
        var scheduler = Create(settings);

        _time.Now = Since.AddMinutes(5);
        await scheduler.TickAsync();

        Assert.Equal([$"{other}:plans/nightly.run.yaml"], _started);
        var notice = Assert.Single(_notices);
        Assert.Equal(other, notice.Root);
        Assert.Equal("other", notice.Workspace);
    }

    [Fact]
    public async Task TheOpenWorkspace_RunsEvenIfTheSettingsDontListIt()
    {
        var settings = Substitute.For<IAppSettingsStore>();
        settings.LoadAsync(Arg.Any<CancellationToken>()).Returns(AppSettings.Default);
        var scheduler = Create(settings);

        _time.Now = Since.AddMinutes(10);
        await scheduler.TickAsync();

        Assert.Equal([PlanFile], _started);
    }

    [Fact]
    public void Summary_SaysWhatTheRunSentAndHowItsThresholdsWent()
    {
        var stats = new StatsDto(1200, 6, 0.5, 1, 10, 9, 20, 230.4, 300, 400, 20, 0, 0, new Dictionary<string, long>(), new Dictionary<string, long>());
        var run = new RunResultDto(
            "run-1", PlanFile, "Smoke", "completed", Since, 1000, 1, 0, stats, [], [],
            [new ThresholdDto("p95", "200 ms", "230.4 ms", false)], false, [], [], null);

        Assert.Equal("1,200 requests, 0.5% errors, p95 230.4 ms. 1 threshold(s) failed.", RunScheduler.Summary(run));
    }

    private sealed class TestTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
