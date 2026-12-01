using Dynpost.Application.Common;
using Dynpost.Application.Runs;
using Dynpost.Application.Settings;
using Dynpost.Application.Sharing;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Runs;
using Dynpost.Domain.Workspaces;
using NSubstitute;

namespace Dynpost.Application.Tests.Runs;

public class RunScheduleUseCaseTests
{
    private const string Root = "/work/api";
    private const string PlanFile = "plans/smoke.run.yaml";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly IRunScheduleStore _schedules = Substitute.For<IRunScheduleStore>();
    private readonly IRunPlanStore _plans = Substitute.For<IRunPlanStore>();
    private readonly IRunStore _runs = Substitute.For<IRunStore>();
    private readonly CurrentWorkspace _current = new();
    private readonly TestTime _time = new();
    private IReadOnlyDictionary<string, RunSchedule> _stored = new Dictionary<string, RunSchedule>();

    public RunScheduleUseCaseTests()
    {
        _current.Open(Root);
        _plans.Exists(Root, WorkspacePath.Parse(PlanFile)).Returns(true);
        _schedules.ReadAsync(Root, Arg.Any<CancellationToken>())
            .Returns(_ => Result<IReadOnlyDictionary<string, RunSchedule>>.Success(_stored));
        _schedules.WriteAsync(Root, Arg.Any<IReadOnlyDictionary<string, RunSchedule>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _stored = call.Arg<IReadOnlyDictionary<string, RunSchedule>>();
                return Unit.Value;
            });
    }

    private SetRunSchedule Set() => new(_schedules, _plans, _current, _time);

    [Fact]
    public async Task AnInterval_IsSavedAndReportedWithItsNextRuns()
    {
        var saved = await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "interval", EveryMinutes: 30));

        Assert.Equal([Now.AddMinutes(30), Now.AddMinutes(60), Now.AddMinutes(90)], saved.Value!.NextRuns);
        var schedule = Assert.Single(_stored).Value;
        Assert.Equal(new IntervalRule(TimeSpan.FromMinutes(30)), schedule.Rule);
        Assert.Equal(Now, schedule.Since);

        var read = await new GetRunSchedule(_schedules, _current, _time).ExecuteAsync(PlanFile);
        Assert.Equal(30, read.Value!.EveryMinutes);
        Assert.Null(read.Value.From);
    }

    [Fact]
    public async Task AnIntervalWithinHours_IsAWindowOnTheClock()
    {
        var saved = await Set().ExecuteAsync(
            PlanFile, new RunScheduleDto(true, "interval", EveryMinutes: 15, From: "9:00", To: "18:00", Days: ["tue"]));

        Assert.Equal(new WindowRule(TimeSpan.FromMinutes(15), new TimeOnly(9, 0), new TimeOnly(18, 0), [DayOfWeek.Tuesday]), _stored[PlanFile].Rule);
        Assert.Equal("09:00", saved.Value!.From);
        Assert.Equal(Now.AddMinutes(15), saved.Value.NextRuns![0]);
    }

    [Fact]
    public async Task SeveralTimesADay_KeepTheirTimesAndDaysInOrder()
    {
        var saved = await Set().ExecuteAsync(
            PlanFile, new RunScheduleDto(true, "times", Times: ["18:15", "08:30", "18:15"], Days: ["fri", "mon", "mon"]));

        Assert.Equal(["08:30", "18:15"], saved.Value!.Times);
        Assert.Equal(["mon", "fri"], saved.Value.Days);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 8, 30, 0, TimeSpan.Zero), saved.Value.NextRuns![0]);
    }

    [Fact]
    public async Task HoursAndCron_AreSavedAndReadBack()
    {
        var hours = await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "hours", Minute: 5, Hours: [17, 9], Days: ["tue"]));
        Assert.Equal([9, 17], hours.Value!.Hours);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 9, 5, 0, TimeSpan.Zero), hours.Value.NextRuns![0]);

        var cron = await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "cron", Cron: " 0  12 * * * "));
        Assert.Equal("0 12 * * *", cron.Value!.Cron);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), cron.Value.NextRuns![0]);
    }

    [Fact]
    public async Task ADisabledSchedule_HasNoNextRuns()
    {
        var saved = await Set().ExecuteAsync(PlanFile, new RunScheduleDto(false, "interval", EveryMinutes: 30));

        Assert.Empty(saved.Value!.NextRuns!);
        Assert.False(Assert.Single(_stored).Value.Enabled);
    }

    public static TheoryData<RunScheduleDto> InvalidSchedules => new()
    {
        new RunScheduleDto(true, "interval"),
        new RunScheduleDto(true, "interval", EveryMinutes: 10, From: "18:00", To: "09:00", Days: ["mon"]),
        new RunScheduleDto(true, "times", Times: ["25:00"], Days: ["mon"]),
        new RunScheduleDto(true, "times", Times: ["09:00"], Days: ["someday"]),
        new RunScheduleDto(true, "times", Times: ["09:00"], Days: []),
        new RunScheduleDto(true, "hours", Minute: 5, Hours: [], Days: ["mon"]),
        new RunScheduleDto(true, "cron", Cron: "every day"),
        new RunScheduleDto(true, "hourly"),
    };

    [Theory]
    [MemberData(nameof(InvalidSchedules))]
    public async Task InvalidSchedules_AreRefused(RunScheduleDto schedule)
    {
        var result = await Set().ExecuteAsync(PlanFile, schedule);

        Assert.Equal(ErrorCodes.InvalidRequest, result.Error?.Code);
        Assert.Empty(_stored);
    }

    [Fact]
    public void Preview_ListsTheNextRuns_OrSaysWhatIsWrong()
    {
        var preview = new PreviewRunSchedule(_time);

        Assert.Equal(
            [new(2026, 12, 1, 9, 30, 0, TimeSpan.Zero), new(2026, 12, 1, 10, 30, 0, TimeSpan.Zero), new(2026, 12, 1, 11, 30, 0, TimeSpan.Zero)],
            preview.Execute(new RunScheduleDto(false, "cron", Cron: "30 * * * *")).NextRuns);
        Assert.Contains("five fields", preview.Execute(new RunScheduleDto(true, "cron", Cron: "30 *")).Error);
    }

    [Fact]
    public async Task TheWorkspace_IsRememberedWhileItHasSchedules()
    {
        var settings = Substitute.For<IAppSettingsStore>();
        var current = AppSettings.Default;
        settings.UpdateAsync(Arg.Any<Func<AppSettings, AppSettings>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                current = call.Arg<Func<AppSettings, AppSettings>>()(current);
                return Result<AppSettings>.Success(current);
            });
        var set = new SetRunSchedule(_schedules, _plans, _current, _time, settings);

        await set.ExecuteAsync(PlanFile, new RunScheduleDto(true, "interval", EveryMinutes: 30));
        Assert.Equal([Root], current.ScheduledWorkspaces);

        await set.ExecuteAsync(PlanFile, null);
        Assert.Null(current.ScheduledWorkspaces);
    }

    [Fact]
    public async Task APlanThatDoesNotExist_CantBeScheduled()
    {
        var result = await Set().ExecuteAsync("plans/missing.run.yaml", new RunScheduleDto(true, "interval", EveryMinutes: 5));

        Assert.Equal(ErrorCodes.NotFound, result.Error?.Code);
    }

    [Fact]
    public async Task ANullSchedule_RemovesIt()
    {
        await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "interval", EveryMinutes: 30));

        var removed = await Set().ExecuteAsync(PlanFile, null);

        Assert.True(removed.IsSuccess);
        Assert.Null(removed.Value);
        Assert.Empty(_stored);
    }

    [Fact]
    public async Task DeletingAPlan_DropsItsSchedule()
    {
        await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "interval", EveryMinutes: 30));
        _runs.DeletePlanAsync(Root, PlanFile, Arg.Any<CancellationToken>()).Returns(Unit.Value);
        var delete = new DeleteRunPlan(_plans, _runs, new RunRegistry(), Substitute.For<ILocalOnlyFiles>(), _current, _schedules);

        await delete.ExecuteAsync(PlanFile);

        Assert.Empty(_stored);
    }

    [Fact]
    public async Task MovingAPlan_TakesItsScheduleAlong()
    {
        await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "interval", EveryMinutes: 30));

        await RunSchedules.MoveAsync(
            _schedules, Root, new Dictionary<string, string> { [PlanFile] = "plans/perf/smoke.run.yaml" }, CancellationToken.None);

        Assert.Equal(["plans/perf/smoke.run.yaml"], _stored.Keys);
    }

    [Fact]
    public async Task ListRunPlans_MarksThePlansWithASchedule()
    {
        await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "interval", EveryMinutes: 30));
        var format = Substitute.For<IRunPlanFormat>();
        _plans.List(Root).Returns(Result<IReadOnlyList<WorkspacePath>>.Success([WorkspacePath.Parse(PlanFile), WorkspacePath.Parse("plans/other.run.yaml")]));
        _plans.ReadAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>()).Returns(new Error(ErrorCodes.Io, "unreadable"));
        var localFiles = Substitute.For<ILocalOnlyFiles>();
        localFiles.List(Root).Returns(Result<IReadOnlySet<WorkspacePath>>.Success(new HashSet<WorkspacePath>()));

        var plans = await new ListRunPlans(_plans, format, localFiles, _current, _schedules).ExecuteAsync();

        Assert.Equal([true, false], plans.Value.Select(plan => plan.Scheduled));
    }

    private sealed class TestTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
