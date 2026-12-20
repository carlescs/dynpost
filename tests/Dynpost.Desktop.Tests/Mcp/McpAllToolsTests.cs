using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Dynpost.Application.Captures;
using Dynpost.Application.Certificates;
using Dynpost.Application.Common;
using Dynpost.Application.Cookies;
using Dynpost.Application.Environments;
using Dynpost.Application.Folders;
using Dynpost.Application.Git;
using Dynpost.Application.History;
using Dynpost.Application.Http;
using Dynpost.Application.Interchange;
using Dynpost.Application.OAuth2;
using Dynpost.Application.Requests;
using Dynpost.Application.Runs;
using Dynpost.Application.Search;
using Dynpost.Application.Settings;
using Dynpost.Application.Sharing;
using Dynpost.Application.Workspaces;
using Dynpost.Desktop.Bridge;
using Dynpost.Desktop.Mcp;
using Dynpost.Domain.Environments;
using Dynpost.Domain.Git;
using Dynpost.Domain.Http;
using Dynpost.Domain.Requests;
using Dynpost.Domain.Runs;
using Dynpost.Domain.Workspaces;
using NSubstitute;

namespace Dynpost.Desktop.Tests.Mcp;

public sealed class McpAllToolsTests : IDisposable
{
    private const string Root = "/work/my-api";

    private readonly IWorkspaceRepository _repository = Substitute.For<IWorkspaceRepository>();
    private readonly ILocalOnlyFiles _localFiles = Substitute.For<ILocalOnlyFiles>();
    private readonly IEnvironmentStore _environments = Substitute.For<IEnvironmentStore>();
    private readonly ISecretStore _secrets = Substitute.For<ISecretStore>();
    private readonly IWorkspaceStateStore _state = Substitute.For<IWorkspaceStateStore>();
    private readonly IHttpSender _sender = Substitute.For<IHttpSender>();
    private readonly IRunPlanStore _plans = Substitute.For<IRunPlanStore>();
    private readonly IRunPlanFormat _planFormat = Substitute.For<IRunPlanFormat>();
    private readonly IRunStore _runs = Substitute.For<IRunStore>();
    private readonly IGitService _git = Substitute.For<IGitService>();
    private readonly List<string> _events = [];
    private readonly ServiceProvider _services;
    private readonly McpProtocol _protocol;

    public McpAllToolsTests()
    {
        _state.LoadAsync(Root, Arg.Any<CancellationToken>()).Returns(WorkspaceState.Default);
        _state.SaveAsync(Root, Arg.Any<WorkspaceState>(), Arg.Any<CancellationToken>()).Returns(Unit.Value);
        _localFiles.List(Root).Returns(Result<IReadOnlySet<WorkspacePath>>.Success(new HashSet<WorkspacePath>()));
        _secrets.LoadAsync(Root, Arg.Any<CancellationToken>()).Returns(new Dictionary<string, IReadOnlyDictionary<string, string>>());
        _secrets.SaveAsync(Root, Arg.Any<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(), Arg.Any<CancellationToken>()).Returns(Unit.Value);

        var appSettings = Substitute.For<IAppSettingsStore>();
        appSettings.LoadAsync(Arg.Any<CancellationToken>()).Returns(AppSettings.Default);
        var workspaceVars = Substitute.For<IWorkspaceVariablesStore>();
        workspaceVars.ReadAsync(Root, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<EnvironmentVariable>>.Success([]));

        var requestFormat = Substitute.For<IRequestFileFormat>();
        requestFormat.Parse(Arg.Any<string>(), Arg.Any<WorkspacePath>())
            .Returns(Result<HttpRequestDefinition>.Success(new HttpRequestDefinition("U", RequestMethod.Get, "https://api.test/u")));

        _services = new ServiceCollection()
            .AddEmptyFolderDefaults()
            .AddSingleton(_repository)
            .AddSingleton(_localFiles)
            .AddSingleton(_environments)
            .AddSingleton(_secrets)
            .AddSingleton(_state)
            .AddSingleton(_sender)
            .AddSingleton(_plans)
            .AddSingleton(_planFormat)
            .AddSingleton(_runs)
            .AddSingleton(_git)
            .AddSingleton(appSettings)
            .AddSingleton(workspaceVars)
            .AddSingleton(requestFormat)
            .AddSingleton(Substitute.For<IRunDataReader>())
            .AddSingleton(Substitute.For<IRunBodyReader>())
            .AddSingleton(Substitute.For<IHistoryStore>())
            .AddSingleton(Substitute.For<ICookieJarStore>())
            .AddSingleton(Substitute.For<ICapturedValueStore>())
            .AddSingleton(Substitute.For<IOAuth2TokenStore>())
            .AddSingleton(Substitute.For<IAuthorizationBrowser>())
            .AddSingleton(Substitute.For<IFuzzyMatcher>())
            .AddSingleton(Substitute.For<IExternalFiles>())
            .AddSingleton(Substitute.For<IClientCertificateStore>())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<CurrentWorkspace>()
            .AddSingleton<InFlightRequests>()
            .AddSingleton<ResponseBodies>()
            .AddSingleton<ResponseHistory>()
            .AddSingleton<OAuth2Tokens>()
            .AddSingleton<RunRegistry>()
            .AddTransient<ActiveEnvironment>()
            .AddTransient<FolderInheritance>()
            .AddTransient<GetWorkspaceTree>()
            .AddTransient<SearchWorkspace>()
            .AddTransient<LoadRequest>()
            .AddTransient<CreateRequest>()
            .AddTransient<SaveRequest>()
            .AddTransient<MoveRequest>()
            .AddTransient<CreateFolder>()
            .AddTransient<LoadFolderSettings>()
            .AddTransient<SaveFolderSettings>()
            .AddTransient<SendRequest>()
            .AddTransient<SendRequestFile>()
            .AddTransient<ListEnvironments>()
            .AddTransient<CreateEnvironment>()
            .AddTransient<SelectEnvironment>()
            .AddTransient<ListRunPlans>()
            .AddTransient<OpenRunPlan>()
            .AddTransient<CreateRunPlan>()
            .AddTransient<SaveRunPlan>()
            .AddTransient<MoveRunPlan>()
            .AddTransient<ListRuns>()
            .AddTransient<GetRunProgress>()
            .AddTransient<GetRunSamples>()
            .AddTransient<CompareRuns>()
            .AddTransient<DeleteRun>()
            .AddTransient<GetGitStatus>()
            .AddTransient<GetFileDiff>()
            .AddTransient<GetGitHistory>()
            .AddTransient<GetCommit>()
            .BuildServiceProvider();

        _services.GetRequiredService<CurrentWorkspace>().Open(Root);

        var events = new HostEvents();
        events.Connect(msg =>
        {
            _events.Add(msg);
            return Task.CompletedTask;
        });
        _protocol = new McpProtocol(McpTools.Create(_services, events), "1.0.0");
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task WorkspaceAndSearchTools_ReturnWorkspaceAndMatches()
    {
        var req = new RequestFileEntry(
            WorkspacePath.Parse("requests/users.yaml"),
            Result<HttpRequestDefinition>.Success(new HttpRequestDefinition("Users", RequestMethod.Get, "https://api.test/users")));
        _repository.FolderExists(Root).Returns(true);
        _repository.ListAsync(Root, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<WorkspaceEntry>>.Success([req]));
        _repository.ReadTextAsync(Root, WorkspacePath.Parse("requests/users.yaml"), Arg.Any<CancellationToken>())
            .Returns("name: Users\nurl: https://api.test/users");

        AssertOk(await CallToolAsync("get_workspace", "{}"));
        AssertOk(await CallToolAsync("search_workspace", """{ "query": "users", "matchCase": false, "fuzzy": false }"""));
    }

    [Fact]
    public async Task RequestAndFolderTools_CreateSaveMoveAndConfigureSettings()
    {
        _repository.FolderExists(Root).Returns(true);
        _repository.DirectoryExists(Root, WorkspacePath.Parse("requests")).Returns(true);
        _repository.DirectoryExists(Root, WorkspacePath.Parse("requests/sub")).Returns(true);
        _repository.FileExists(Root, WorkspacePath.Parse("requests/get-users.yaml")).Returns(true);
        _repository.ReadRequestAsync(Root, WorkspacePath.Parse("requests/get-users.yaml"), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get users", RequestMethod.Get, "https://api.test/users"));
        _repository.WriteRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<HttpRequestDefinition>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _repository.MoveFile(Root, WorkspacePath.Parse("requests/get-users.yaml"), WorkspacePath.Parse("requests/sub/get-users.yaml"))
            .Returns(Unit.Value);
        _repository.CreateFolder(Root, WorkspacePath.Parse("requests/sub")).Returns(Unit.Value);

        AssertOk(await CallToolAsync("create_request", """
            {
              "folder": "requests",
              "request": {
                "name": "Get users", "method": "GET", "url": "https://api.test/users",
                "params": [], "headers": [], "auth": { "type": "none" }, "body": { "type": "none", "content": "" }
              }
            }
            """));

        AssertOk(await CallToolAsync("save_request", """
            {
              "path": "requests/get-users.yaml",
              "request": {
                "name": "Get users", "method": "GET", "url": "https://api.test/users/v2",
                "params": [], "headers": [], "auth": { "type": "none" }, "body": { "type": "none", "content": "" }
              }
            }
            """));

        AssertOk(await CallToolAsync("move_request", """{ "path": "requests/get-users.yaml", "folder": "requests/sub" }"""));
        AssertOk(await CallToolAsync("create_folder", """{ "parent": "requests", "name": "sub" }"""));
        AssertOk(await CallToolAsync("get_folder_settings", """{ "path": "requests" }"""));
        AssertOk(await CallToolAsync("save_folder_settings", """
            {
              "path": "requests",
              "settings": { "headers": [], "auth": { "type": "inherit" }, "variables": [] }
            }
            """));
    }

    [Fact]
    public async Task SendRequestTool_HandlesInlineSavedAndMissingInput()
    {
        _repository.FileExists(Root, WorkspacePath.Parse("requests/users.yaml")).Returns(true);
        _repository.ReadRequestAsync(Root, WorkspacePath.Parse("requests/users.yaml"), Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Users", RequestMethod.Get, "https://api.test/users"));
        _sender.SendAsync(Arg.Any<OutgoingRequest>(), Arg.Any<CancellationToken>())
            .Returns(new HttpResponseData(200, "OK", [], Encoding.UTF8.GetBytes("ok"), false, TimeSpan.FromMilliseconds(5)));

        AssertOk(await CallToolAsync("send_request", """
            {
              "request": {
                "name": "Ping", "method": "GET", "url": "https://api.test/ping",
                "params": [], "headers": [], "auth": { "type": "none" }, "body": { "type": "none", "content": "" }
              }
            }
            """));

        AssertOk(await CallToolAsync("send_request", """{ "path": "requests/users.yaml" }"""));

        var invalid = await CallToolAsync("send_request", "{}");
        Assert.True(invalid["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task EnvironmentTools_ListCreateWithHiddenSecretsAndSelect()
    {
        _environments.ListAsync(Root, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<EnvironmentFile>>.Success([new EnvironmentFile("prod.yaml", new EnvironmentDefinition("Prod"))]));
        _environments.WriteAsync(Root, "dev.yaml", Arg.Any<EnvironmentDefinition>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _environments.ReadAsync(Root, "dev.yaml", Arg.Any<CancellationToken>())
            .Returns(new EnvironmentDefinition("Dev", [new EnvironmentVariable("apiKey", "", true)]));

        AssertOk(await CallToolAsync("list_environments", "{}"));

        var created = await CallToolAsync("create_environment", """
            {
              "environment": {
                "name": "Dev",
                "cookieJar": true,
                "variables": [{ "name": "apiKey", "value": "top-secret", "secret": true }]
              }
            }
            """);
        AssertOk(created);
        Assert.DoesNotContain("top-secret", created.ToJsonString());

        _environments.Exists(Root, "dev.yaml").Returns(true);
        AssertOk(await CallToolAsync("select_environment", """{ "id": "dev.yaml" }"""));
    }

    [Fact]
    public async Task RunPlanAndRunTools_ListReadSaveMoveSamplesCompareAndDelete()
    {
        var planPath = WorkspacePath.Parse("plans/smoke.run.yaml");
        _plans.List(Root).Returns(Result<IReadOnlyList<WorkspacePath>>.Success([planPath]));
        _plans.ReadAsync(Root, planPath, Arg.Any<CancellationToken>()).Returns("name: Smoke");
        _plans.Exists(Root, planPath).Returns(true);
        _repository.DirectoryExists(Root, WorkspacePath.Parse("plans/sub")).Returns(true);
        _plans.WriteAsync(Root, planPath, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        _plans.Move(Root, planPath, WorkspacePath.Parse("plans/sub/smoke.run.yaml")).Returns(Unit.Value);
        _planFormat.Parse(Arg.Any<string>()).Returns(new RunPlan(
            "Smoke",
            [WorkspacePath.Parse("requests/u.yaml")],
            new RunLoad(1, 1, null, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, null),
            null,
            new Dictionary<string, RunAssertion>(),
            new RunThresholds(null, null, null, null, null, null, null)));

        var stats = new StatsDto(10, 0, 0, 1, 10, 10, 10, 10, 10, 10, 5, 0, 0, new Dictionary<string, long>(), new Dictionary<string, long>());
        _runs.ListAsync(Root, "plans/smoke.run.yaml", Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<RunSummaryDto>>.Success([new RunSummaryDto("r1", "plans/smoke.run.yaml", "Smoke", "completed", DateTimeOffset.UnixEpoch, 1000, true, 10, 0, 0, 10, 5)]));
        _runs.GetAsync(Root, "r1", Arg.Any<CancellationToken>())
            .Returns(new RunResultDto("r1", "plans/smoke.run.yaml", "Smoke", "completed", DateTimeOffset.UnixEpoch, 1000, 1, 0, stats, [], [], [], null, [], [], null));
        _runs.GetAsync(Root, "r2", Arg.Any<CancellationToken>())
            .Returns(new RunResultDto("r2", "plans/smoke.run.yaml", "Smoke", "completed", DateTimeOffset.UnixEpoch, 1000, 1, 0, stats, [], [], [], null, [], [], null));
        _runs.GetSamplesAsync(Root, "r1", Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<SampleDto>>.Success(Array.Empty<SampleDto>()));
        _runs.MovePlanAsync(Root, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Unit.Value);
        _runs.DeleteAsync(Root, "r1", Arg.Any<CancellationToken>()).Returns(Unit.Value);

        AssertOk(await CallToolAsync("list_run_plans", "{}"));
        AssertOk(await CallToolAsync("read_run_plan", """{ "path": "plans/smoke.run.yaml" }"""));
        AssertOk(await CallToolAsync("save_run_plan", """{ "path": "plans/smoke.run.yaml", "yaml": "name: Smoke" }"""));
        AssertOk(await CallToolAsync("move_run_plan", """{ "path": "plans/smoke.run.yaml", "folder": "plans/sub" }"""));
        AssertOk(await CallToolAsync("list_runs", """{ "path": "plans/smoke.run.yaml" }"""));
        AssertOk(await CallToolAsync("get_run_samples", """{ "runId": "r1" }"""));
        AssertOk(await CallToolAsync("compare_runs", """{ "baselineRunId": "r1", "runId": "r2" }"""));
        AssertOk(await CallToolAsync("delete_runs", """{ "runIds": ["r1"] }"""));
    }

    [Fact]
    public async Task GitTools_StatusDiffLogAndShow()
    {
        var change = new GitChange("requests/u.yaml", GitFileStatus.Modified);
        _git.GetStatusAsync(Root, Arg.Any<CancellationToken>())
            .Returns(new GitStatus("main", null, 0, 0, false, [change]));
        _git.GetFileDiffAsync(Root, change, Arg.Any<CancellationToken>())
            .Returns(new GitFileDiff("requests/u.yaml", GitFileStatus.Modified, null, "old", "new", false));
        _git.GetLogAsync(Root, 0, 21, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<GitCommitInfo>>.Success(new List<GitCommitInfo> { new("abc1234", [], "Alice", "a@b.c", DateTimeOffset.UnixEpoch, "Init") }));
        _git.GetCommitAsync(Root, "abc1234", Arg.Any<CancellationToken>())
            .Returns(new GitCommitDetails(new GitCommitInfo("abc1234", [], "Alice", "a@b.c", DateTimeOffset.UnixEpoch, "Init"), "", [change]));

        AssertOk(await CallToolAsync("git_status", "{}"));
        AssertOk(await CallToolAsync("git_diff", """{ "path": "requests/u.yaml" }"""));
        AssertOk(await CallToolAsync("git_log", """{ "skip": 0, "limit": 20 }"""));
        AssertOk(await CallToolAsync("git_show", """{ "commitId": "abc1234" }"""));
    }

    [Fact]
    public void ForAssistant_ResponseDto_HandlesBase64AndPlainText()
    {
        var timings = new TimingsDto(1, 1, 1, 1, 6);
        var binary = new ResponseDto(200, "OK", [], "application/octet-stream", "AQID", "base64", 3, false, 10, "file.bin", timings);
        var omitted = McpTools.ForAssistant(binary);
        Assert.Equal("omitted", omitted.BodyEncoding);
        Assert.Contains("3 bytes", omitted.Body);

        var small = new ResponseDto(200, "OK", [], "text/plain", "hello", "text", 5, false, 10, "file.txt", timings);
        Assert.Same(small, McpTools.ForAssistant(small));
    }

    private static void AssertOk(JsonNode result) =>
        Assert.False(result["isError"]!.GetValue<bool>(), result.ToJsonString());

    private async Task<JsonNode> CallToolAsync(string name, string argumentsJson)
    {
        var response = await _protocol.HandleAsync($$"""
            {
              "jsonrpc": "2.0",
              "id": 1,
              "method": "tools/call",
              "params": {
                "name": "{{name}}",
                "arguments": {{argumentsJson}}
              }
            }
            """);
        return response!["result"]!;
    }
}
