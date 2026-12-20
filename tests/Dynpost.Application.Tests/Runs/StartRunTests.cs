using System.Text;
using Dynpost.Application.Common;
using Dynpost.Application.Cookies;
using Dynpost.Application.Environments;
using Dynpost.Application.Folders;
using Dynpost.Application.Http;
using Dynpost.Application.OAuth2;
using Dynpost.Application.Runs;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Environments;
using Dynpost.Domain.Http;
using Dynpost.Domain.Requests;
using Dynpost.Domain.Runs;
using Dynpost.Domain.Workspaces;
using NSubstitute;

namespace Dynpost.Application.Tests.Runs;

public class StartRunTests
{
    private const string Root = "/work/api";
    private const string PlanFile = "plans/perf/smoke.run.yaml";

    private readonly IRunPlanStore _plans = Substitute.For<IRunPlanStore>();
    private readonly IRunPlanFormat _format = Substitute.For<IRunPlanFormat>();
    private readonly IRunDataReader _data = Substitute.For<IRunDataReader>();
    private readonly IRunBodyReader _bodies = Substitute.For<IRunBodyReader>();
    private readonly IWorkspaceRepository _repository = Substitute.For<IWorkspaceRepository>();
    private readonly IHttpSender _sender = Substitute.For<IHttpSender>();
    private readonly IRunStore _runs = Substitute.For<IRunStore>();
    private readonly RunRegistry _registry = new();
    private readonly IFolderDefaultsStore _folders = Substitute.For<IFolderDefaultsStore>();
    private readonly CurrentWorkspace _current = new();
    private readonly IEnvironmentStore _environments = Substitute.For<IEnvironmentStore>();
    private readonly ISecretStore _secrets = Substitute.For<ISecretStore>();
    private readonly ICapturedValueStore _captures = Substitute.For<ICapturedValueStore>();
    private readonly IWorkspaceStateStore _state = Substitute.For<IWorkspaceStateStore>();

    public StartRunTests()
    {
        _current.Open(Root);
        _state.LoadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(WorkspaceState.Default);
        _secrets.LoadAsync(Root, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>.Success(new Dictionary<string, IReadOnlyDictionary<string, string>>()));
        _captures.LoadAsync(Root, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>.Success(new Dictionary<string, IReadOnlyDictionary<string, string>>()));
        _folders.ReadAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>()).Returns(FolderDefaults.Empty);
        _plans.ReadAsync(Root, WorkspacePath.Parse(PlanFile), Arg.Any<CancellationToken>()).Returns("plan");
        _repository.FileExists(Root, Arg.Any<WorkspacePath>()).Returns(true);
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users/{{id}}"));
        _runs.SaveAsync(Root, Arg.Any<RunResultDto>(), Arg.Any<CancellationToken>()).Returns(Unit.Value);
        _runs.SaveSamplesAsync(Root, Arg.Any<string>(), Arg.Any<IReadOnlyList<SampleDto>>(), Arg.Any<CancellationToken>()).Returns(Unit.Value);
    }

    private StartRun Create()
    {
        var time = TimeProvider.System;
        return new StartRun(
            _plans,
            _format,
            _data,
            _bodies,
            _repository,
            _sender,
            new ActiveEnvironment(_environments, _secrets, _captures, _state, _current),
            new OAuth2Tokens(_sender, Substitute.For<IOAuth2TokenStore>(), Substitute.For<IAuthorizationBrowser>(), time),
            _runs,
            _registry,
            _current,
            time,
            new FolderInheritance(_folders));
    }

    private void UsePlan(RunPlan plan) => _format.Parse("plan").Returns(plan);

    private static RunPlan Plan(
        int threads = 2,
        int iterations = 3,
        RunDataSource? data = null,
        Dictionary<string, RunAssertion>? assertions = null,
        RunThresholds? thresholds = null,
        params string[] requests) => new(
            "Smoke",
            (requests.Length == 0 ? ["users/get.yaml"] : requests).Select(WorkspacePath.Parse).ToList(),
            new RunLoad(threads, iterations, null, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, null),
            data,
            assertions ?? new Dictionary<string, RunAssertion>(),
            thresholds ?? RunThresholds.None);

    private static HttpResponseData Response(int status = 200, string body = "ok") =>
        new(status, "OK", [], Encoding.UTF8.GetBytes(body), false, TimeSpan.FromMilliseconds(5));

    private async Task<RunResultDto> RunToEndAsync(string runId)
    {
        var progress = new GetRunProgress(_registry, _runs, _current);
        for (var i = 0; i < 200; i++)
        {
            var result = (await progress.ExecuteAsync(runId)).Value;
            if (result.State != "running")
            {
                return result;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("The run didn't finish.");
    }

    [Fact]
    public async Task Execute_SendsEveryRequestOnEveryIterationOfEveryThread()
    {
        UsePlan(Plan(requests: ["users/get.yaml", "users/get.yaml"]));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        Assert.Equal("completed", run.State);
        Assert.Equal(2 * 3 * 2, run.Total.Samples);
        Assert.Equal(0, run.Total.Errors);
        Assert.Equal(12, run.Requests.Single().Stats.Samples);
        Assert.True(run.Passed);
        await _runs.Received(1).SaveAsync(Root, Arg.Is<RunResultDto>(r => r.RunId == started.Value.RunId), Arg.Any<CancellationToken>());
    }

    private void ExistingEnvironment(string id, string host)
    {
        _environments.Exists(Root, id).Returns(true);
        _environments.ReadAsync(Root, id, Arg.Any<CancellationToken>())
            .Returns(new EnvironmentDefinition(id, [new EnvironmentVariable("host", host)]));
    }

    private void UseHostRequest()
    {
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://{{host}}/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());
    }

    private static List<WorkspacePath> Environments(params string[] ids) => ids.Select(id => WorkspacePath.Parse($"environments/{id}")).ToList();

    [Fact]
    public async Task Execute_UsesTheEnvironmentsOfThePlanOverTheSelectedOne()
    {
        ExistingEnvironment("dev.yaml", "dev.test");
        ExistingEnvironment("load.yaml", "load.test");
        _state.LoadAsync(Root, Arg.Any<CancellationToken>()).Returns(new WorkspaceState("dev.yaml"));
        UsePlan(Plan(threads: 1, iterations: 1) with { Environments = Environments("load.yaml") });
        UseHostRequest();

        var started = await Create().ExecuteAsync(PlanFile, false);
        await RunToEndAsync(started.Value.RunId);

        await _sender.Received(1).SendAsync(Arg.Is<OutgoingRequest>(r => r.Url.Host == "load.test"), Arg.Any<CancellationToken>());
        await _sender.DidNotReceive().SendAsync(Arg.Is<OutgoingRequest>(r => r.Url.Host == "dev.test"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_SendsEachIterationWithEveryEnvironmentInSequence_RecordingWhichOne()
    {
        ExistingEnvironment("dev.yaml", "dev.test");
        ExistingEnvironment("load.yaml", "load.test");
        UsePlan(Plan(threads: 1, iterations: 2) with { Environments = Environments("dev.yaml", "load.yaml") });
        UseHostRequest();
        var hosts = new System.Collections.Concurrent.ConcurrentQueue<string>();
        _sender.SendAsync(Arg.Do<OutgoingRequest>(r => hosts.Enqueue(r.Url.Host)), Arg.Any<CancellationToken>()).Returns(Response());

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        Assert.Equal(4, run.Total.Samples);
        Assert.Equal(["dev.test", "load.test", "dev.test", "load.test"], hosts);
        await _runs.Received(1).SaveSamplesAsync(
            Root,
            started.Value.RunId,
            Arg.Is<IReadOnlyList<SampleDto>>(samples => samples.Select(s => s.Environment).SequenceEqual(new[] { "dev.yaml", "load.yaml", "dev.yaml", "load.yaml" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_KeepsStatisticsByEnvironment()
    {
        ExistingEnvironment("dev.yaml", "dev.test");
        ExistingEnvironment("load.yaml", "load.test");
        UsePlan(Plan(threads: 1, iterations: 3) with { Environments = Environments("dev.yaml", "load.yaml") });
        UseHostRequest();
        _sender.SendAsync(Arg.Is<OutgoingRequest>(r => r.Url.Host == "load.test"), Arg.Any<CancellationToken>()).Returns(Response(500));

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        Assert.NotNull(run.Environments);
        Assert.Equal(["environments/dev.yaml", "environments/load.yaml"], run.Environments.Select(e => e.Environment));
        Assert.Equal(["dev.yaml", "load.yaml"], run.Environments.Select(e => e.Name));
        Assert.Equal([3L, 3L], run.Environments.Select(e => e.Stats.Samples));
        Assert.Equal([0L, 3L], run.Environments.Select(e => e.Stats.Errors));
    }

    [Theory]
    [InlineData(200, null)]
    [InlineData(204, null)]
    [InlineData(101, "HTTP 101")]
    [InlineData(302, "HTTP 302")]
    [InlineData(404, "HTTP 404")]
    [InlineData(503, "HTTP 503")]
    public async Task Execute_CountsStatusesOutside2xxAsErrorsWithoutAStatusAssertion(int status, string? error)
    {
        UsePlan(Plan(threads: 1, iterations: 1));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response(status));

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        Assert.Equal(error is null ? 0 : 1, run.Total.Errors);
        Assert.Equal(error, run.FailedSamples.SingleOrDefault()?.Error);
    }

    [Fact]
    public async Task Execute_HasNoStatisticsByEnvironmentWithTheSelectedOne()
    {
        UsePlan(Plan(threads: 1, iterations: 1));
        UseHostRequest();

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        Assert.Null(run.Environments);
    }

    [Fact]
    public async Task Execute_SkipsDisabledEnvironments_WhichNeedNotExist()
    {
        ExistingEnvironment("load.yaml", "load.test");
        UsePlan(Plan(threads: 1, iterations: 2) with
        {
            Environments = Environments("gone.yaml", "load.yaml"),
            DisabledEnvironments = ["environments/gone.yaml"],
        });
        UseHostRequest();

        var started = await Create().ExecuteAsync(PlanFile, false);
        Assert.True(started.IsSuccess, started.Error?.Message);
        var run = await RunToEndAsync(started.Value.RunId);

        Assert.Equal(2, run.Total.Samples);
        Assert.Equal(["environments/load.yaml"], run.Environments!.Select(e => e.Environment));
        await _sender.Received(2).SendAsync(Arg.Is<OutgoingRequest>(r => r.Url.Host == "load.test"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_TakesOneEnvironmentPerIterationInRoundRobin()
    {
        ExistingEnvironment("dev.yaml", "dev.test");
        ExistingEnvironment("load.yaml", "load.test");
        UsePlan(Plan(threads: 1, iterations: 3) with { Environments = Environments("dev.yaml", "load.yaml"), EnvironmentOrder = RequestOrder.RoundRobin });
        UseHostRequest();
        var hosts = new System.Collections.Concurrent.ConcurrentQueue<string>();
        _sender.SendAsync(Arg.Do<OutgoingRequest>(r => hosts.Enqueue(r.Url.Host)), Arg.Any<CancellationToken>()).Returns(Response());

        var started = await Create().ExecuteAsync(PlanFile, false);
        await RunToEndAsync(started.Value.RunId);

        Assert.Equal(["dev.test", "load.test", "dev.test"], hosts);
    }

    [Fact]
    public async Task Execute_UsesTheSelectedEnvironmentWhenThePlanNamesNone()
    {
        ExistingEnvironment("dev.yaml", "dev.test");
        _state.LoadAsync(Root, Arg.Any<CancellationToken>()).Returns(new WorkspaceState("dev.yaml"));
        UsePlan(Plan(threads: 1, iterations: 1));
        UseHostRequest();

        var started = await Create().ExecuteAsync(PlanFile, false);
        await RunToEndAsync(started.Value.RunId);

        await _sender.Received(1).SendAsync(Arg.Is<OutgoingRequest>(r => r.Url.Host == "dev.test"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_FailsWhenThePlansEnvironmentDoesNotExist()
    {
        ExistingEnvironment("dev.yaml", "dev.test");
        UsePlan(Plan() with { Environments = Environments("dev.yaml", "gone.yaml") });

        var started = await Create().ExecuteAsync(PlanFile, false);

        Assert.False(started.IsSuccess);
        Assert.Equal(ErrorCodes.InvalidFile, started.Error!.Code);
        Assert.Contains("environments/gone.yaml", started.Error.Message);
        await _sender.DidNotReceive().SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_SendsRequestsWithTheHeadersAndAuthOfTheirFolders()
    {
        UsePlan(Plan(threads: 1, iterations: 1, requests: ["requests/users/get.yaml"]));
        _folders.ReadAsync(Root, WorkspacePath.Parse("requests/users"), Arg.Any<CancellationToken>())
            .Returns(new FolderDefaults([new KeyValueEntry("Accept", "application/json")], new BearerAuth("folder-token")));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));

        var started = await Create().ExecuteAsync(PlanFile, false);
        await RunToEndAsync(started.Value.RunId);

        await _sender.Received(1).SendAsync(
            Arg.Is<OutgoingRequest>(r => r.Headers.SequenceEqual(new[]
            {
                KeyValuePair.Create("Accept", "application/json"),
                KeyValuePair.Create("Authorization", "Bearer folder-token"),
            })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_UsesFolderVariables_UnderTheCsvRow()
    {
        UsePlan(Plan(1, 1, new RunDataSource(WorkspacePath.Parse("perf/users.csv"), SelectionMode.Sequential, EndBehavior.Recycle))
            with { Requests = [WorkspacePath.Parse("requests/users/get.yaml")] });
        _data.ReadCsvAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<IReadOnlyDictionary<string, string>>>.Success([new Dictionary<string, string> { ["id"] = "7" }]));
        _folders.ReadAsync(Root, WorkspacePath.Parse("requests/users"), Arg.Any<CancellationToken>())
            .Returns(new FolderDefaults(variables: [new KeyValueEntry("id", "1"), new KeyValueEntry("base", "https://folder.test/users")]));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "{{base}}/{{id}}"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var started = await Create().ExecuteAsync(PlanFile, false);
        Assert.True(started.IsSuccess, started.Error?.Message);
        await RunToEndAsync(started.Value.RunId);

        await _sender.Received(1).SendAsync(
            Arg.Is<OutgoingRequest>(r => r.Url.AbsoluteUri == "https://folder.test/users/7"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_RefusesFolderVariablesThatLoop()
    {
        UsePlan(Plan(threads: 1, iterations: 1, requests: ["requests/users/get.yaml"]));
        _folders.ReadAsync(Root, WorkspacePath.Parse("requests/users"), Arg.Any<CancellationToken>())
            .Returns(new FolderDefaults(variables: [new KeyValueEntry("a", "{{a}}")]));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/{{a}}"));

        var started = await Create().ExecuteAsync(PlanFile, false);

        Assert.Equal(ErrorCodes.InvalidRequest, started.Error?.Code);
        await _sender.DidNotReceive().SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_LogsEveryRequestWithItsResponseAndSavesTheLog()
    {
        UsePlan(Plan(threads: 2, iterations: 3));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response(body: "{\"id\":1}"));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        var page = (await new GetRunSamples(_registry, _runs, _current).ExecuteAsync(run.RunId, 0, 4, false)).Value;
        Assert.Equal(6, page.Logged);
        Assert.Equal(6, page.Matching);
        Assert.Equal(6, page.Sent);
        Assert.Equal(4, page.Samples.Count);
        Assert.All(page.Samples, sample => Assert.Equal("{\"id\":1}", sample.ResponsePreview));
        Assert.Empty(run.SlowestSamples.Where(sample => sample.ResponsePreview is not null));
        await _runs.Received(1).SaveSamplesAsync(
            Root,
            run.RunId,
            Arg.Is<IReadOnlyList<SampleDto>>(samples => samples.Count == 6),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_SavesEachLoggedResponseWhenThePlanAsksFor()
    {
        UsePlan(Plan(threads: 1, iterations: 2) with { SaveResponses = true });
        _runs.SaveResponseAsync(Root, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(Unit.Value);
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(
            new HttpResponseData(200, "OK", [new("Content-Type", "application/pdf")], Encoding.ASCII.GetBytes("%PDF-1.7"), false, TimeSpan.FromMilliseconds(5)));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/report"));

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        var samples = (await new GetRunSamples(_registry, _runs, _current).ExecuteAsync(run.RunId, 0, 10, false)).Value.Samples;
        Assert.Equal(["1.pdf", "2.pdf"], samples.Select(s => s.ResponseFile!).Order());
        Assert.All(samples, s => Assert.Null(s.Error));
        Assert.All(samples, s => Assert.Equal("application/pdf", s.ContentType));
        // A PDF's bytes are no use as text, so it gets no preview.
        Assert.All(samples, s => Assert.Null(s.ResponsePreview));
        await _runs.Received(1).SaveResponseAsync(Root, run.RunId, "1.pdf", Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_SavesNoResponsesByDefault()
    {
        UsePlan(Plan(threads: 1, iterations: 2));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/report"));

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        var samples = (await new GetRunSamples(_registry, _runs, _current).ExecuteAsync(run.RunId, 0, 10, false)).Value.Samples;
        Assert.Equal(2, samples.Count);
        Assert.All(samples, s => Assert.Null(s.ResponseFile));
        await _runs.DidNotReceiveWithAnyArgs().SaveResponseAsync(default!, default!, default!, default!, default);
    }

    [Fact]
    public async Task GetRunResponse_ReadsASavedResponseAsBase64()
    {
        _runs.GetResponseAsync(Root, "run-1", "3.pdf", Arg.Any<CancellationToken>()).Returns(new byte[] { 1, 2, 3 });
        var query = new GetRunResponse(_runs, _current);

        Assert.Equal("AQID", (await query.ExecuteAsync("run-1", "3.pdf")).Value.Body);
        Assert.Equal(RunErrorCodes.ResponseNotFound, (await query.ExecuteAsync("run-1", "../x.pdf")).Error!.Code);
    }

    [Theory]
    [InlineData("application/pdf", "pdf")]
    [InlineData("application/problem+json", "json")]
    [InlineData("text/plain", "txt")]
    [InlineData(null, "bin")]
    public void RunResponseFiles_NamesFilesAfterTheirMediaType(string? mediaType, string extension)
    {
        var name = RunResponseFiles.Name(7, mediaType);

        Assert.Equal($"7.{extension}", name);
        Assert.True(RunResponseFiles.IsValidName(name));
    }

    [Fact]
    public async Task GetRunSamples_ReadsTheLogOfAFinishedRunFromTheStore()
    {
        var stats = new StatsDto(3, 1, 33.33, 1, 2, 2, 3, 3, 3, 3, 1.5, 0, 10, new Dictionary<string, long>(), new Dictionary<string, long>());
        _runs.GetAsync(Root, "old", Arg.Any<CancellationToken>())
            .Returns(new RunResultDto("old", PlanFile, "Smoke", "completed", DateTimeOffset.UnixEpoch, 1000, 1, 0, stats, [], [], [], true, [], [], null));
        SampleDto Sample(int iteration, string? error) =>
            new("users/get.yaml", 1, iteration, iteration * 10, 5, error is null ? 200 : 500, error, "GET", "https://api.test", null, null);
        _runs.GetSamplesAsync(Root, "old", Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<SampleDto>>.Success([Sample(1, null), Sample(2, "HTTP 500"), Sample(3, null)]));

        var page = (await new GetRunSamples(_registry, _runs, _current).ExecuteAsync("old", 0, 10, true)).Value;

        Assert.Equal(3, page.Logged);
        Assert.Equal(1, page.Matching);
        Assert.Equal(3, page.Sent);
        Assert.Equal(2, Assert.Single(page.Samples).Iteration);
    }

    [Fact]
    public void GetRunSamples_PagesWithinTheLog()
    {
        var log = Enumerable.Range(0, 7)
            .Select(i => new SampleDto("a.yaml", 1, i, i, 1, 200, null, "GET", null, null, null))
            .ToList();

        var page = GetRunSamples.Page(log, 20, 5, 10, false);

        Assert.Equal(5, page.Offset);
        Assert.Equal([5, 6], page.Samples.Select(s => s.Iteration));
        Assert.Equal(7, GetRunSamples.Page(log, 20, 50, 10, false).Offset);
        Assert.Empty(GetRunSamples.Page(log, 20, 50, 10, false).Samples);
        Assert.Single(GetRunSamples.Page(log, 20, 0, 0, false).Samples);
    }

    [Fact]
    public async Task Execute_SendsOneRandomRequestPerIterationFollowingTheWeights()
    {
        UsePlan(Plan(requests: ["users/get.yaml", "users/list.yaml"]) with
        {
            Order = RequestOrder.Random,
            Weights = new Dictionary<string, double> { ["users/list.yaml"] = 0 },
        });
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        Assert.Equal("completed", run.State);
        Assert.Equal(2 * 3, run.Total.Samples);
        Assert.Equal(6, run.Requests.Single(r => r.Request == "users/get.yaml").Stats.Samples);
    }

    [Fact]
    public async Task Execute_SkipsDisabledRequestsEvenWhenTheirFilesAreMissing()
    {
        UsePlan(Plan(1, 2, requests: ["users/get.yaml", "users/gone.yaml"]) with { Disabled = ["users/gone.yaml"] });
        _repository.FileExists(Root, WorkspacePath.Parse("users/gone.yaml")).Returns(false);
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var started = await Create().ExecuteAsync(PlanFile, false);
        var run = await RunToEndAsync(started.Value.RunId);

        Assert.Equal("completed", run.State);
        Assert.Equal(2, run.Total.Samples);
        Assert.Equal("users/get.yaml", Assert.Single(run.Requests).Request);
    }

    [Fact]
    public async Task Execute_RefusesAPlanWithEveryRequestDisabled()
    {
        UsePlan(Plan() with { Disabled = ["users/get.yaml"] });

        var started = await Create().ExecuteAsync(PlanFile, false);

        Assert.False(started.IsSuccess);
        Assert.Equal(ErrorCodes.InvalidFile, started.Error!.Code);
        await _sender.DidNotReceive().SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_LaysCsvRowsOverTheVariables()
    {
        UsePlan(Plan(1, 2, new RunDataSource(WorkspacePath.Parse("perf/users.csv"), SelectionMode.Sequential, EndBehavior.Recycle)));
        _data.ReadCsvAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<IReadOnlyDictionary<string, string>>>.Success(
            [
                new Dictionary<string, string> { ["id"] = "7" },
                new Dictionary<string, string> { ["id"] = "8" },
            ]));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var started = await Create().ExecuteAsync(PlanFile, false);
        await RunToEndAsync(started.Value.RunId);

        await _sender.Received(1).SendAsync(Arg.Is<OutgoingRequest>(r => r.Url.AbsolutePath == "/users/7"), Arg.Any<CancellationToken>());
        await _sender.Received(1).SendAsync(Arg.Is<OutgoingRequest>(r => r.Url.AbsolutePath == "/users/8"), Arg.Any<CancellationToken>());
    }

    private void UseBodyFiles(params RunBodyFile[] files) =>
        _bodies.ReadFolderAsync(Root, WorkspacePath.Parse("perf/bodies"), Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<RunBodyFile>>.Success(files));

    private static Dictionary<string, RunBodySource> Bodies(SelectionMode mode = SelectionMode.Sequential, EndBehavior onEof = EndBehavior.Recycle) =>
        new() { ["users/get.yaml"] = new RunBodySource(WorkspacePath.Parse("perf/bodies"), "*.json", mode, onEof) };

    [Fact]
    public async Task Execute_SendsTheFilesOfABodyFolderInTurnWithVariablesResolved()
    {
        UsePlan(Plan(1, 3) with { Bodies = Bodies() });
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Create", RequestMethod.Post, "https://api.test/users", body: new RequestBody(BodyType.Json, "{}")));
        UseBodyFiles(
            new RunBodyFile(WorkspacePath.Parse("perf/bodies/a.json"), "{\"n\":\"a\"}"),
            new RunBodyFile(WorkspacePath.Parse("perf/bodies/b.json"), "{\"n\":\"{{who}}\"}"));
        var sent = new System.Collections.Concurrent.ConcurrentQueue<string>();
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                sent.Enqueue(((TextBody)call.Arg<OutgoingRequest>().Body!).Content);

                return Result<HttpResponseData>.Success(Response());
            });

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        // The second file uses a variable no one defines, so that sample fails without being sent.
        Assert.Equal(["{\"n\":\"a\"}", "{\"n\":\"a\"}"], sent);
        var failed = Assert.Single(run.FailedSamples);
        Assert.Equal("perf/bodies/b.json", failed.BodyFile);
        Assert.Contains("who", failed.Error);
        await _bodies.Received(1).ReadFolderAsync(Root, WorkspacePath.Parse("perf/bodies"), "*.json", true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_SendsBinaryBodyFilesAsIs()
    {
        UsePlan(Plan(1, 1) with { Bodies = Bodies() });
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Upload", RequestMethod.Put, "https://api.test/files", body: new RequestBody(BodyType.Binary, "old.bin")));
        UseBodyFiles(new RunBodyFile(WorkspacePath.Parse("perf/bodies/a.bin"), null));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        Assert.Equal(0, run.Total.Errors);
        await _bodies.Received(1).ReadFolderAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<string?>(), false, Arg.Any<CancellationToken>());
        await _sender.Received(1).SendAsync(
            Arg.Is<OutgoingRequest>(r => ((BinaryBody)r.Body!).FilePath == Path.GetFullPath(Path.Combine(Root, "perf/bodies/a.bin"))),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_EndsAThreadWhenItsBodyFilesRunOutWithStop()
    {
        UsePlan(Plan(1, 10) with { Bodies = Bodies(onEof: EndBehavior.Stop) });
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Create", RequestMethod.Post, "https://api.test/users", body: new RequestBody(BodyType.Text, "x")));
        UseBodyFiles(
            new RunBodyFile(WorkspacePath.Parse("perf/bodies/a.json"), "a"),
            new RunBodyFile(WorkspacePath.Parse("perf/bodies/b.json"), "b"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        Assert.Equal("completed", run.State);
        Assert.Equal(2, run.Total.Samples);
    }

    [Theory]
    [InlineData(BodyType.None)]
    [InlineData(BodyType.Form)]
    public async Task Execute_RejectsBodyFoldersForRequestsWithoutATextOrBinaryBody(BodyType type)
    {
        UsePlan(Plan(1, 1) with { Bodies = Bodies() });
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Create", RequestMethod.Post, "https://api.test/users", body: new RequestBody(type, "")));

        var result = await Create().ExecuteAsync(PlanFile, false);

        Assert.Equal(ErrorCodes.InvalidRequest, result.Error!.Code);
        Assert.Contains("users/get.yaml", result.Error.Message);
        await _bodies.DidNotReceiveWithAnyArgs().ReadFolderAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task Execute_ReportsBodyFoldersThatCantBeRead()
    {
        UsePlan(Plan(1, 1) with { Bodies = Bodies() });
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Create", RequestMethod.Post, "https://api.test/users", body: new RequestBody(BodyType.Json, "{}")));
        _bodies.ReadFolderAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new Error(ErrorCodes.InvalidFile, "The body folder 'perf/bodies' has no files."));

        var result = await Create().ExecuteAsync(PlanFile, false);

        Assert.Equal("The body folder 'perf/bodies' has no files.", result.Error!.Message);
    }

    [Fact]
    public async Task Execute_CountsHttpErrorsAndFailedAssertionsAndKeepsThoseSamples()
    {
        var assertions = new Dictionary<string, RunAssertion>
        {
            ["users/get.yaml"] = new(["201"], null, null, null),
        };
        UsePlan(Plan(1, 2, assertions: assertions, thresholds: RunThresholds.None with { ErrorRatePercent = 10 }));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response(200, "nope"));

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        Assert.True(run.State == "completed", $"Expected a completed run, got '{run.State}': {run.Message}");
        Assert.Equal(2, run.Total.Samples);
        Assert.Equal(2, run.Total.Errors);
        Assert.Equal("Expected status 201, got 200", Assert.Single(run.Total.ErrorReasons.Keys));
        Assert.Equal(2, run.FailedSamples.Count);
        Assert.Equal("nope", run.FailedSamples[0].ResponsePreview);
        Assert.False(run.Passed);
        Assert.False(run.Thresholds.Single().Passed);
    }

    [Fact]
    public async Task Execute_DecodesAssertionBodiesUsingTheResponseCharset()
    {
        UsePlan(Plan(1, 1, assertions: new Dictionary<string, RunAssertion>
        {
            ["users/get.yaml"] = new([], null, "café", null),
        }));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>())
            .Returns(new HttpResponseData(
                200,
                "OK",
                [KeyValuePair.Create("Content-Type", "text/plain; charset=iso-8859-1")],
                [0x63, 0x61, 0x66, 0xe9],
                false,
                TimeSpan.Zero));

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        Assert.Equal(0, run.Total.Errors);
    }

    [Fact]
    public async Task Execute_MasksQueryApiKeysResolvedFromIterationVariables()
    {
        UsePlan(Plan(
            1,
            1,
            new RunDataSource(WorkspacePath.Parse("perf/users.csv"), SelectionMode.Sequential, EndBehavior.Recycle)));
        _data.ReadCsvAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<IReadOnlyDictionary<string, string>>>.Success(
                [new Dictionary<string, string> { ["key"] = "api_key", ["value"] = "sensitive-value" }]));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition(
                "Get",
                RequestMethod.Get,
                "https://api.test/users",
                auth: new ApiKeyAuth("{{key}}", "{{value}}", ApiKeyLocation.Query)));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response(500));

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        var url = Assert.Single(run.FailedSamples).Url;
        Assert.Contains("api_key=••••••", url);
        Assert.DoesNotContain("sensitive-value", url);
    }

    [Fact]
    public async Task Execute_ReportsMissingVariablesAsErrorsWithoutSending()
    {
        UsePlan(Plan(1, 1));

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        Assert.Equal(1, run.Total.Errors);
        Assert.Contains("id", run.FailedSamples.Single().Error);
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, default);
    }

    [Fact]
    public async Task Execute_RequiresConfirmationForVeryLargeRuns()
    {
        UsePlan(Plan(threads: 500));

        var result = await Create().ExecuteAsync(PlanFile, false);

        Assert.Equal(RunErrorCodes.ConfirmationRequired, result.Error!.Code);
    }

    [Fact]
    public async Task Execute_ReportsPlansThatReferToMissingRequests()
    {
        UsePlan(Plan());
        _repository.FileExists(Root, Arg.Any<WorkspacePath>()).Returns(false);

        var result = await Create().ExecuteAsync(PlanFile, false);

        Assert.Contains("users/get.yaml", result.Error!.Message);
    }

    [Fact]
    public async Task Cancel_StopsTheRunAndKeepsThePartialResults()
    {
        UsePlan(Plan(1, 1_000_000));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await Task.Delay(5, call.Arg<CancellationToken>());
                return Result<HttpResponseData>.Success(Response());
            });
        var started = await Create().ExecuteAsync(PlanFile, false);
        var progress = new GetRunProgress(_registry, _runs, _current);
        while ((await progress.ExecuteAsync(started.Value.RunId)).Value.Total.Samples == 0)
        {
            await Task.Delay(10);
        }

        Assert.True(new CancelRun(_registry).Execute(started.Value.RunId).IsSuccess);
        var run = await RunToEndAsync(started.Value.RunId);

        Assert.Equal("cancelled", run.State);
        Assert.True(run.Total.Samples > 0);
        Assert.Null(run.Passed);
    }

    [Fact]
    public async Task Execute_RejectsAPlanThatIsAlreadyRunning()
    {
        UsePlan(Plan(1, 1_000_000));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await Task.Delay(5, call.Arg<CancellationToken>());
                return Result<HttpResponseData>.Success(Response());
            });
        var started = await Create().ExecuteAsync(PlanFile, false);

        var second = await Create().ExecuteAsync(PlanFile, false);
        new CancelRun(_registry).Execute(started.Value.RunId);

        Assert.Equal(ErrorCodes.AlreadyExists, second.Error!.Code);
    }

    [Fact]
    public async Task Execute_ReservesAPlanBeforeAwaitingPreparation()
    {
        UsePlan(Plan(1, 1));
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRead = new TaskCompletionSource<Result<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _plans.ReadAsync(Root, WorkspacePath.Parse(PlanFile), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                readStarted.SetResult();
                return releaseRead.Task;
            });
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var firstTask = Create().ExecuteAsync(PlanFile, false);
        await readStarted.Task;
        var second = await Create().ExecuteAsync(PlanFile, false);
        releaseRead.SetResult(Result<string>.Success("plan"));
        var first = await firstTask;

        Assert.True(first.IsSuccess);
        Assert.Equal(ErrorCodes.AlreadyExists, second.Error!.Code);
    }

    [Fact]
    public async Task Execute_AllowsTheSamePlanPathInDifferentWorkspaces()
    {
        UsePlan(Plan(1, 1_000_000));
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await Task.Delay(10, call.Arg<CancellationToken>());
                return Result<HttpResponseData>.Success(Response());
            });
        var first = await Create().ExecuteAsync(PlanFile, false);
        _current.Open("/work/other");
        _plans.ReadAsync("/work/other", WorkspacePath.Parse(PlanFile), Arg.Any<CancellationToken>()).Returns("plan");
        _repository.ReadRequestAsync("/work/other", Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _repository.FileExists("/work/other", Arg.Any<WorkspacePath>()).Returns(true);
        _runs.SaveAsync("/work/other", Arg.Any<RunResultDto>(), Arg.Any<CancellationToken>()).Returns(Unit.Value);

        var second = await Create().ExecuteAsync(PlanFile, false);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess, second.Error?.Message);
        new CancelRun(_registry).Execute(first.Value.RunId);
        new CancelRun(_registry).Execute(second.Value.RunId);
        await RunToEndAsync(first.Value.RunId);
        await RunToEndAsync(second.Value.RunId);
    }

    [Fact]
    public async Task Execute_WaitsForPersistenceAndReportsSaveFailures()
    {
        UsePlan(Plan(1, 1));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());
        var save = new TaskCompletionSource<Result<Unit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runs.SaveAsync(Root, Arg.Any<RunResultDto>(), Arg.Any<CancellationToken>()).Returns(_ => save.Task);

        var started = await Create().ExecuteAsync(PlanFile, false);
        while (_registry.Find(started.Value.RunId)!.State == "running")
        {
            await Task.Delay(5);
        }

        var progress = new GetRunProgress(_registry, _runs, _current).ExecuteAsync(started.Value.RunId);
        Assert.False(progress.IsCompleted);
        save.SetResult(new Error(ErrorCodes.Io, "disk full"));
        var run = (await progress).Value;

        Assert.Equal("completed", run.State);
        Assert.Contains("disk full", run.Message!);
    }

    [Fact]
    public async Task Execute_DoesNotSendAfterDurationWhileWaitingForRateLimit()
    {
        var plan = Plan(3, 100_000) with
        {
            Load = new RunLoad(3, null, TimeSpan.FromSeconds(1), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, 1),
        };
        UsePlan(plan);
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        Assert.Equal(1, run.Total.Samples);
    }

    [Fact]
    public async Task Execute_BoundsRampUpAndThinkTimeByTheRunDuration()
    {
        var plan = Plan(2, 100_000, requests: ["users/get.yaml", "users/get.yaml"]) with
        {
            // The second thread would start, and the first send again, well after the run ends; the
            // run still lasts long enough for the first send on a slow, busy machine.
            Load = new RunLoad(
                2,
                null,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromSeconds(10),
                null),
        };
        UsePlan(plan);
        _repository.ReadRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>()).Returns(Response());

        var run = await RunToEndAsync((await Create().ExecuteAsync(PlanFile, false)).Value.RunId);

        Assert.Equal(1, run.Total.Samples);
    }
}
