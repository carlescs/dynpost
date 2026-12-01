using Dynpost.Application.Common;
using Dynpost.Application.Runs;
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
    public async Task AnInterval_IsSavedAndReportedWithItsNextRun()
    {
        var saved = await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "interval", EveryMinutes: 30));

        Assert.Equal(Now.AddMinutes(30), saved.Value!.NextRun);
        var schedule = Assert.Single(_stored).Value;
        Assert.Equal(new IntervalRule(TimeSpan.FromMinutes(30)), schedule.Rule);
        Assert.Equal(Now, schedule.Since);

        var read = await new GetRunSchedule(_schedules, _current, _time).ExecuteAsync(PlanFile);
        Assert.Equal(30, read.Value!.EveryMinutes);
    }

    [Fact]
    public async Task AWeeklySchedule_KeepsItsDaysInWeekOrder()
    {
        var saved = await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, "weekly", At: "18:15", Days: ["fri", "mon", "mon"]));

        Assert.Equal("18:15", saved.Value!.At);
        Assert.Equal(["mon", "fri"], saved.Value.Days);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 18, 15, 0, TimeSpan.Zero), saved.Value.NextRun);
    }

    [Fact]
    public async Task ADisabledSchedule_HasNoNextRun()
    {
        var saved = await Set().ExecuteAsync(PlanFile, new RunScheduleDto(false, "interval", EveryMinutes: 30));

        Assert.Null(saved.Value!.NextRun);
        Assert.False(Assert.Single(_stored).Value.Enabled);
    }

    [Theory]
    [InlineData("interval", null, null)]
    [InlineData("weekly", "25:00", "mon")]
    [InlineData("weekly", "09:00", "someday")]
    [InlineData("weekly", "09:00", null)]
    [InlineData("hourly", null, null)]
    public async Task InvalidSchedules_AreRefused(string kind, string? at, string? day)
    {
        var result = await Set().ExecuteAsync(PlanFile, new RunScheduleDto(true, kind, At: at, Days: day is null ? [] : [day]));

        Assert.Equal(ErrorCodes.InvalidRequest, result.Error?.Code);
        Assert.Empty(_stored);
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
