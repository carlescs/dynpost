using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Dynpost.Application.Certificates;
using Dynpost.Application.Common;
using Dynpost.Application.Environments;
using Dynpost.Application.Secrets;
using Dynpost.Application.Git;
using Dynpost.Application.History;
using Dynpost.Application.Requests;
using Dynpost.Application.Runs;
using Dynpost.Application.Settings;
using Dynpost.Application.Workspaces;
using Dynpost.Application.Sharing;
using Dynpost.Desktop.Bridge;
using Dynpost.Domain.Git;
using Dynpost.Domain.Requests;
using Dynpost.Domain.Workspaces;
using NSubstitute;

namespace Dynpost.Desktop.Tests.Bridge;

/// <summary>The git and last-workspace messages, through the real router and use cases.</summary>
public sealed class GitBridgeTests : IDisposable
{
    private const string Folder = "/work/my-api";

    private readonly ILocalOnlyFiles _localFiles = CreateLocalFiles();
    private readonly IGitService _git = Substitute.For<IGitService>();
    private readonly IWorkspaceRepository _repository = Substitute.For<IWorkspaceRepository>();
    private readonly IAppSettingsStore _settings = Substitute.For<IAppSettingsStore>();
    private readonly IRequestFileFormat _format = Substitute.For<IRequestFileFormat>();
    private readonly CurrentWorkspace _current = new();
    private readonly IFileDialogs _dialogs = Substitute.For<IFileDialogs>();
    private readonly ServiceProvider _services;
    private readonly BridgeRouter _router;

    private static IWorkspaceLayoutStore UpToDateLayout()
    {
        var layout = Substitute.For<IWorkspaceLayoutStore>();
        layout.ReadVersionAsync(default!, default).ReturnsForAnyArgs(Result<int>.Success(WorkspaceLayout.CurrentLayoutVersion));
        return layout;
    }

    public GitBridgeTests()
    {
        _services = new ServiceCollection()
            .AddSingleton(_git)
            .AddSingleton(_localFiles)
            .AddSingleton(_repository)
            .AddSingleton(_settings)
            .AddSingleton(_current)
            .AddSingleton(_format)
            .AddSingleton(UpToDateLayout())
            .AddSingleton(Substitute.For<IRunPlanStore>())
            .AddSingleton(Substitute.For<IRunPlanFormat>())
            .AddSingleton(Substitute.For<IHistoryStore>())
            .AddSingleton(Substitute.For<IRunStore>())
            .AddSingleton<LowerCaseSystemFolders>()
            .AddTransient<MigrateWorkspaceLayout>()
            .AddTransient<OpenWorkspace>()
            .AddTransient<OpenLastWorkspace>()
            .AddTransient<GetGitStatus>()
            .AddTransient<InitRepository>()
            .AddTransient<CloneRepository>()
            .AddTransient<CommitChanges>()
            .AddTransient<DiscardChanges>()
            .AddTransient<StageChanges>()
            .AddTransient<UnstageChanges>()
            .AddTransient<PullChanges>()
            .AddTransient<PushChanges>()
            .AddTransient<FetchChanges>()
            .AddTransient<GetGitIdentity>()
            .AddTransient<SetGitIdentity>()
            .AddTransient<GetConflict>()
            .AddTransient<ResolveConflict>()
            .AddTransient<AbortMerge>()
            .AddTransient<GetGitHistory>()
            .AddTransient<GetCommit>()
            .AddTransient<GetCommitFile>()
            .AddTransient<GetFileDiff>()
            .AddTransient<ListBranches>()
            .AddTransient<SwitchBranch>()
            .AddTransient<CreateBranch>()
            .AddTransient<CheckoutRemoteBranch>()
            .AddTransient<DeleteBranch>()
            .AddTransient<DeleteRemoteBranch>()
            .AddTransient<MergeBranch>()
            .AddTransient<ListStashes>()
            .AddTransient<StashChanges>()
            .AddTransient<ApplyStash>()
            .AddTransient<DropStash>()
            .AddTransient<ListWorktrees>()
            .AddTransient<CreateWorktree>()
            .AddTransient<RemoveWorktree>()
            .AddSingleton(Substitute.For<ISecretStore>())
            .AddSingleton(Substitute.For<IClientCertificateStore>())
            .AddSingleton(Substitute.For<IDotEnvValues>())
            .AddTransient<ListRemotes>()
            .AddTransient<AddRemote>()
            .AddTransient<UpdateRemote>()
            .AddTransient<RemoveRemote>()
            .BuildServiceProvider();
        _router = BridgeHandlers.Create(_services, _dialogs, Substitute.For<IAppWindow>());
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task GitStatus_WithoutAWorkspace_IsReported()
    {
        var response = await SendAsync("git.status");

        Assert.False(response.GetProperty("ok").GetBoolean());
        Assert.Equal(ErrorCodes.NoWorkspace, ErrorCode(response));
    }

    [Fact]
    public async Task GitStatus_ReturnsTheStatusWithStringStatuses()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<GitStatus>.Success(
            new GitStatus(
                "main",
                null,
                1,
                0,
                false,
                [
                    new GitChange("requests/users/get-user.yaml", GitFileStatus.Modified),
                    new GitChange("new.yaml", GitFileStatus.Renamed, "old.yaml", GitIndexState.PartlyStaged),
                ])));

        var response = await SendAsync("git.status");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal("main", payload.GetProperty("branch").GetString());
        Assert.Equal(1, payload.GetProperty("ahead").GetInt32());
        Assert.False(payload.GetProperty("merging").GetBoolean());
        var changes = payload.GetProperty("changes");
        Assert.Equal("requests/users/get-user.yaml", changes[0].GetProperty("path").GetString());
        Assert.Equal("modified", changes[0].GetProperty("status").GetString());
        Assert.Equal("renamed", changes[1].GetProperty("status").GetString());
        Assert.Equal("old.yaml", changes[1].GetProperty("originalPath").GetString());
        Assert.False(changes[0].GetProperty("staged").GetBoolean());
        Assert.True(changes[0].GetProperty("unstaged").GetBoolean());
        Assert.True(changes[1].GetProperty("staged").GetBoolean());
        Assert.True(changes[1].GetProperty("unstaged").GetBoolean());
    }

    [Fact]
    public void GitChange_SendsEveryFieldTheClientReads()
    {
        var json = JsonSerializer.SerializeToElement(
            GitChangeDto.From(new GitChange("a.yaml", GitFileStatus.Modified)),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(
            ["originalPath", "path", "staged", "status", "unstaged"],
            json.EnumerateObject().Select(p => p.Name).Order().ToArray());
    }

    [Theory]
    [InlineData("git.stage")]
    [InlineData("git.unstage")]
    public async Task GitStageAndUnstage_PassThePaths(string type)
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<GitStatus>.Success(
            new GitStatus("main", null, 0, 0, false, [new GitChange("a.yaml", GitFileStatus.Modified, Index: GitIndexState.PartlyStaged)])));
        _git.StageAsync(default!, default!, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));
        _git.UnstageAsync(default!, default!, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var response = await SendAsync(type, """{ "paths": ["a.yaml"] }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Equal("a.yaml", response.GetProperty("payload").GetProperty("changes")[0].GetProperty("path").GetString());
        var paths = Arg.Is<IReadOnlyList<string>>(p => p.SequenceEqual(new[] { "a.yaml" }));
        if (type == "git.stage")
        {
            _ = _git.Received(1).StageAsync(Folder, paths, Arg.Any<CancellationToken>());
        }
        else
        {
            _ = _git.Received(1).UnstageAsync(Folder, paths, Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task GitStage_WithoutPaths_StagesEverything()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<GitStatus>.Success(
            new GitStatus("main", null, 0, 0, false, [new GitChange("a.yaml", GitFileStatus.Modified)])));
        _git.StageAsync(default!, default!, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var response = await SendAsync("git.stage", "{}");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        _ = _git.Received(1).StageAsync(Folder, Arg.Is<IReadOnlyList<string>>(p => p.SequenceEqual(new[] { "a.yaml" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitCommit_PassesTheMessageAndPaths()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>()).Returns(
            Result<GitStatus>.Success(new GitStatus("main", "origin/main", 0, 0, false, [new GitChange("a.yaml", GitFileStatus.Modified)])),
            Result<GitStatus>.Success(new GitStatus("main", "origin/main", 1, 0, false, [])));
        _git.CommitAsync(default!, default!, default, default).ReturnsForAnyArgs(Result<string>.Success("abc123"));

        var response = await SendAsync("git.commit", """{ "message": "Update A", "paths": ["a.yaml"] }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Equal("abc123", response.GetProperty("payload").GetProperty("commitId").GetString());
        _ = _git.Received(1).CommitAsync(
            Folder,
            Arg.Is<CommitMessage>(m => m.Value == "Update A"),
            Arg.Is<IReadOnlyList<string>?>(p => p != null && p.SequenceEqual(new[] { "a.yaml" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitCommit_WithoutAMessage_IsReported()
    {
        _current.Open(Folder);

        var response = await SendAsync("git.commit", """{ "message": "  " }""");

        Assert.Equal(GitErrors.InvalidCommitMessageCode, ErrorCode(response));
    }

    [Fact]
    public async Task GitPull_ReturnsTheOutcome()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", "origin/main", 0, 0, false, [])));
        _git.PullAsync(Folder, Arg.Any<bool>(), Arg.Any<GitCredentials?>(), Arg.Any<CancellationToken>()).Returns(Result<PullOutcome>.Success(PullOutcome.UpToDate));

        var response = await SendAsync("git.pull");

        Assert.Equal("upToDate", response.GetProperty("payload").GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task GitStatus_ReportsUnbornBranchesAndDeletedUpstreams()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<GitStatus>.Success(
            new GitStatus("main", "origin/main", 0, 0, false, [], IsUnborn: true, IsUpstreamGone: true)));

        var payload = (await SendAsync("git.status")).GetProperty("payload");

        Assert.True(payload.GetProperty("unborn").GetBoolean());
        Assert.True(payload.GetProperty("upstreamGone").GetBoolean());
    }

    [Fact]
    public async Task GitFetch_ReturnsTheNewStatus()
    {
        _current.Open(Folder);
        _git.ListRemotesAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<GitRemote>>.Success([new GitRemote("origin", "u", "u")]));
        _git.FetchAsync(Folder, Arg.Any<GitCredentials?>(), Arg.Any<CancellationToken>()).Returns(Result<Unit>.Success(Unit.Value));
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", "origin/main", 0, 3, false, [])));

        var response = await SendAsync("git.fetch");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Equal(3, response.GetProperty("payload").GetProperty("behind").GetInt32());
    }

    [Fact]
    public async Task GitIdentity_CanBeReadAndSet()
    {
        _current.Open(Folder);
        _git.GetIdentityAsync(Folder, Arg.Any<CancellationToken>()).Returns(
            Result<GitIdentitySettings>.Success(new GitIdentitySettings(null, null)),
            Result<GitIdentitySettings>.Success(new GitIdentitySettings("Ada", "ada@example.com")));
        _git.SetIdentityAsync(default!, default!, default, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var read = await SendAsync("git.identity");
        var set = await SendAsync("git.identity.set", """{ "name": "Ada", "email": "ada@example.com", "global": false }""");

        Assert.Equal(System.Text.Json.JsonValueKind.Null, read.GetProperty("payload").GetProperty("name").ValueKind);
        Assert.Equal("Ada", set.GetProperty("payload").GetProperty("name").GetString());
        _ = _git.Received(1).SetIdentityAsync(Folder, Arg.Any<GitIdentity>(), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitPush_Rejected_IsReported()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", "origin/main", 1, 0, false, [])));
        _git.PushAsync(default!, default, default, default)
            .ReturnsForAnyArgs(Result<Unit>.Failure(GitErrors.PushRejected("! refs/heads/main [rejected]")));

        var response = await SendAsync("git.push");

        Assert.Equal(GitErrors.PushRejectedCode, ErrorCode(response));
    }

    [Fact]
    public async Task GitInit_InitializesTheWorkspaceAndReturnsTheStatus()
    {
        _current.Open(Folder);
        _git.InitAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<Unit>.Success(Unit.Value));
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", null, 0, 0, false, [])));

        var response = await SendAsync("git.init");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Equal("main", response.GetProperty("payload").GetProperty("branch").GetString());
        await _git.Received(1).InitAsync(Folder, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitPull_SignsInWithTheCredentialsGiven()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", "origin/main", 0, 1, false, [])));
        _git.PullAsync(default!, default, default, default).ReturnsForAnyArgs(Result<PullOutcome>.Success(PullOutcome.Updated));

        var response = await SendAsync(
            "git.pull", """{ "signIn": { "url": "https://github.com", "username": "me", "password": "token" } }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        await _git.Received(1).PullAsync(
            Folder, false, Arg.Is<GitCredentials?>(c => c != null && c.Password == "token"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitPush_SignInFailure_NamesTheUrlToSignInTo()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", "origin/main", 1, 0, false, [])));
        _git.PushAsync(default!, default, default, default)
            .ReturnsForAnyArgs(Result<Unit>.Failure(GitErrors.AuthenticationFailed("denied", "https://github.com")));

        var response = await SendAsync("git.push", "{}");

        Assert.Equal(GitErrors.AuthenticationFailedCode, ErrorCode(response));
        Assert.Equal("https://github.com", response.GetProperty("error").GetProperty("target").GetString());
    }

    [Fact]
    public async Task PickCloneFolder_ReturnsTheChosenFolder()
    {
        _dialogs.PickFolderAsync(Arg.Any<string>()).Returns("/work");

        var response = await SendAsync("workspace.pickCloneFolder");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Equal("/work", response.GetProperty("payload").GetString());
    }

    [Fact]
    public async Task Clone_ClonesAndOpensTheNewFolder()
    {
        var destination = Path.Combine("/work", "renamed");
        _repository.FolderExists("/work").Returns(true);
        _repository.FolderExists(destination).Returns(true);
        _repository.ListAsync(destination, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<WorkspaceEntry>>.Success([]));
        _git.CloneAsync(default!, default!, default, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var response = await SendAsync(
            "workspace.clone",
            """{ "url": "https://example.com/team/my-api.git", "parentFolder": "/work", "name": "renamed" }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Equal(destination, response.GetProperty("payload").GetProperty("root").GetString());
        await _git.Received(1).CloneAsync(
            Arg.Is<RemoteUrl>(u => u.Value == "https://example.com/team/my-api.git"), destination, Arg.Any<GitCredentials?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Clone_Failure_IsReported()
    {
        _repository.FolderExists("/work").Returns(true);
        _git.CloneAsync(default!, default!, default, default)
            .ReturnsForAnyArgs(Result<Unit>.Failure(GitErrors.AuthenticationFailed("denied")));

        var response = await SendAsync("workspace.clone", """{ "url": "https://example.com/my-api.git", "parentFolder": "/work" }""");

        Assert.False(response.GetProperty("ok").GetBoolean());
        Assert.Equal(GitErrors.AuthenticationFailedCode, ErrorCode(response));
    }

    [Fact]
    public async Task OpenLast_WithNothingRemembered_ReturnsNull()
    {
        _settings.LoadAsync(Arg.Any<CancellationToken>()).Returns(AppSettings.Default);

        var response = await SendAsync("workspace.openLast");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Equal(JsonValueKind.Null, response.GetProperty("payload").ValueKind);
    }

    [Fact]
    public async Task GitConflict_ReturnsBothSides()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<GitStatus>.Success(
            new GitStatus("main", "origin/main", 1, 1, true, [new GitChange("a.yaml", GitFileStatus.Conflicted)], "Merge branch 'main'")));
        _git.GetConflictAsync(Folder, "a.yaml", Arg.Any<CancellationToken>()).Returns(Result<GitConflict>.Success(
            new GitConflict("a.yaml", "name: A\n", "name: Bob\n", null, "name: Bob\n")));

        var response = await SendAsync("git.conflict", """{ "path": "a.yaml" }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal("name: Bob\n", payload.GetProperty("ours").GetString());
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("theirs").ValueKind);
        Assert.False(payload.GetProperty("hasConflictMarkers").GetBoolean());
    }

    [Theory]
    [InlineData("ours", ConflictResolution.Ours)]
    [InlineData("theirs", ConflictResolution.Theirs)]
    public async Task GitResolve_PassesTheUsersChoice(string name, ConflictResolution resolution)
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>()).Returns(
            Result<GitStatus>.Success(new GitStatus("main", "origin/main", 1, 1, true, [new GitChange("a.yaml", GitFileStatus.Conflicted)])),
            Result<GitStatus>.Success(new GitStatus("main", "origin/main", 1, 1, true, [new GitChange("a.yaml", GitFileStatus.Modified)], "Merge")));
        _git.ResolveConflictAsync(default!, default!, default, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var response = await SendAsync("git.resolve", $$"""{ "path": "a.yaml", "resolution": "{{name}}" }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Equal("Merge", response.GetProperty("payload").GetProperty("mergeMessage").GetString());
        _ = _git.Received(1).ResolveConflictAsync(Folder, "a.yaml", resolution, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitResolve_UnknownResolution_IsRejected()
    {
        _current.Open(Folder);

        var response = await SendAsync("git.resolve", """{ "path": "a.yaml", "resolution": "both" }""");

        Assert.Equal("bad_payload", ErrorCode(response));
        _ = _git.DidNotReceiveWithAnyArgs().ResolveConflictAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task GitAbortMerge_WithoutAMerge_IsReported()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", "origin/main", 0, 0, false, [])));

        var response = await SendAsync("git.abortMerge");

        Assert.Equal(GitErrors.NotMergingCode, ErrorCode(response));
    }

    [Fact]
    public async Task GitLog_ReturnsAPageOfCommits()
    {
        _current.Open(Folder);
        IReadOnlyList<GitCommitInfo> log =
        [
            new("abc1234", ["def5678"], "Alice", "alice@example.com", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), "Add users"),
        ];
        _git.GetLogAsync(Folder, 50, 51, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<GitCommitInfo>>.Success(log));

        var response = await SendAsync("git.log", """{ "skip": 50 }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.False(payload.GetProperty("hasMore").GetBoolean());
        var commit = payload.GetProperty("commits")[0];
        Assert.Equal("abc1234", commit.GetProperty("id").GetString());
        Assert.Equal("def5678", commit.GetProperty("parents")[0].GetString());
        Assert.Equal("Alice", commit.GetProperty("authorName").GetString());
        Assert.Equal("Add users", commit.GetProperty("subject").GetString());
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), commit.GetProperty("date").GetDateTimeOffset());
    }

    [Fact]
    public async Task GitShow_ReturnsTheMessageAndFiles()
    {
        _current.Open(Folder);
        _git.GetCommitAsync(Folder, "abc1234", Arg.Any<CancellationToken>()).Returns(Result<GitCommitDetails>.Success(
            new GitCommitDetails(
                new GitCommitInfo("abc1234", [], "Alice", "alice@example.com", DateTimeOffset.UnixEpoch, "Initial"),
                "Details",
                [new GitChange("a.yaml", GitFileStatus.Added)])));

        var response = await SendAsync("git.show", """{ "commitId": "abc1234" }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal("Initial", payload.GetProperty("commit").GetProperty("subject").GetString());
        Assert.Equal("Details", payload.GetProperty("body").GetString());
        Assert.Equal("added", payload.GetProperty("files")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task GitCommitFile_ReturnsBothVersions_AndHidesBinaryContent()
    {
        _current.Open(Folder);
        _git.GetCommitAsync(Folder, "abc1234", Arg.Any<CancellationToken>()).Returns(Result<GitCommitDetails>.Success(
            new GitCommitDetails(
                new GitCommitInfo("abc1234", ["def5678"], "Alice", "alice@example.com", DateTimeOffset.UnixEpoch, "Change"),
                "",
                [new GitChange("a.yaml", GitFileStatus.Modified), new GitChange("logo.png", GitFileStatus.Modified)])));
        _git.ReadFileAtCommitAsync(Folder, "def5678", "a.yaml", Arg.Any<CancellationToken>()).Returns(Result<string?>.Success("name: A\n"));
        _git.ReadFileAtCommitAsync(Folder, "abc1234", "a.yaml", Arg.Any<CancellationToken>()).Returns(Result<string?>.Success("name: B\n"));
        _git.ReadFileAtCommitAsync(Folder, "def5678", "logo.png", Arg.Any<CancellationToken>()).Returns(Result<string?>.Success("PNG\0\0"));
        _git.ReadFileAtCommitAsync(Folder, "abc1234", "logo.png", Arg.Any<CancellationToken>()).Returns(Result<string?>.Success("PNG\0\x01"));
        _format.Parse(default!, default!).ReturnsForAnyArgs(
            new HttpRequestDefinition("Get user", RequestMethod.Get, "https://x", [], [], RequestAuth.None, RequestBody.None));

        var text = await SendAsync("git.commitFile", """{ "commitId": "abc1234", "path": "a.yaml" }""");
        var binary = await SendAsync("git.commitFile", """{ "commitId": "abc1234", "path": "logo.png" }""");

        Assert.True(text.GetProperty("ok").GetBoolean(), text.ToString());
        Assert.Equal("name: A\n", text.GetProperty("payload").GetProperty("before").GetString());
        Assert.Equal("name: B\n", text.GetProperty("payload").GetProperty("after").GetString());
        Assert.Equal("modified", text.GetProperty("payload").GetProperty("change").GetProperty("status").GetString());
        Assert.True(binary.GetProperty("payload").GetProperty("binary").GetBoolean());
        Assert.Equal(JsonValueKind.Null, binary.GetProperty("payload").GetProperty("after").ValueKind);
    }

    [Fact]
    public async Task GitDiff_ReturnsBothVersions_AndTheParsedRequests()
    {
        _current.Open(Folder);
        var change = new GitChange("requests/users/get-user.yaml", GitFileStatus.Modified);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", null, 0, 0, false, [change])));
        _git.GetFileDiffAsync(Folder, change, Arg.Any<CancellationToken>())
            .Returns(Result<GitFileDiff>.Success(new GitFileDiff(change.Path, change.Status, null, "a", "b")));
        _format.Parse(default!, default!).ReturnsForAnyArgs(
            new HttpRequestDefinition("Get user", RequestMethod.Get, "https://x", [], [], RequestAuth.None, RequestBody.None));

        var response = await SendAsync("git.diff", """{ "path": "requests/users/get-user.yaml" }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal("modified", payload.GetProperty("status").GetString());
        Assert.Equal("a", payload.GetProperty("original").GetString());
        Assert.Equal("b", payload.GetProperty("modified").GetString());
        Assert.False(payload.GetProperty("binary").GetBoolean());
        Assert.True(payload.GetProperty("isRequest").GetBoolean());
        Assert.Equal("GET", payload.GetProperty("modifiedRequest").GetProperty("method").GetString());
    }

    [Fact]
    public async Task GitRemoteList_ReturnsTheRemotes()
    {
        _current.Open(Folder);
        _git.ListRemotesAsync(Folder, Arg.Any<CancellationToken>()).Returns(
            Result<IReadOnlyList<GitRemote>>.Success([new GitRemote("origin", "https://a", "ssh://b")]));

        var response = await SendAsync("git.remote.list");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var remote = Assert.Single(response.GetProperty("payload").EnumerateArray());
        Assert.Equal("origin", remote.GetProperty("name").GetString());
        Assert.Equal("https://a", remote.GetProperty("fetchUrl").GetString());
        Assert.Equal("ssh://b", remote.GetProperty("pushUrl").GetString());
    }

    [Fact]
    public async Task GitRemoteAdd_AddsTheRemote()
    {
        _current.Open(Folder);
        _git.ListRemotesAsync(Folder, Arg.Any<CancellationToken>()).Returns(
            Result<IReadOnlyList<GitRemote>>.Success([]),
            Result<IReadOnlyList<GitRemote>>.Success([new GitRemote("origin", "https://a", "https://a")]));
        _git.AddRemoteAsync(default!, default!, default!).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var response = await SendAsync("git.remote.add", """{ "name": "origin", "url": "https://a" }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        Assert.Single(response.GetProperty("payload").EnumerateArray());
    }

    [Fact]
    public async Task GitRemoteUpdate_AndRemove_ReportUnknownRemotes()
    {
        _current.Open(Folder);
        _git.ListRemotesAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<GitRemote>>.Success([]));

        var update = await SendAsync("git.remote.update", """{ "name": "origin", "newName": "up", "url": "https://a" }""");
        var remove = await SendAsync("git.remote.remove", """{ "name": "origin" }""");

        Assert.Equal(GitErrors.RemoteNotFoundCode, ErrorCode(update));
        Assert.Equal(GitErrors.RemoteNotFoundCode, ErrorCode(remove));
    }

    [Fact]
    public async Task GitBranchList_ReturnsBranchesWithTheLocalBranchTrackingEachRemoteOne()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", "origin/main", 0, 0, false, [])));
        _git.ListBranchesAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<GitBranch>>.Success([
            new GitBranch("main", null, true, "origin/main", "a1", null, "Init"),
            new GitBranch("origin/main", "origin", false, null, "a1", null, "Init"),
            new GitBranch("origin/feature/x", "origin", false, null, "b2", null, "X"),
        ]));

        var response = await SendAsync("git.branch.list");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal("main", payload.GetProperty("status").GetProperty("branch").GetString());
        var branches = payload.GetProperty("branches");
        Assert.True(branches[0].GetProperty("current").GetBoolean());
        Assert.Equal("main", branches[1].GetProperty("trackedBy").GetString());
        Assert.Equal("feature/x", branches[2].GetProperty("localName").GetString());
        Assert.Equal(JsonValueKind.Null, branches[2].GetProperty("trackedBy").ValueKind);
    }

    [Fact]
    public async Task GitBranchDelete_PassesForce()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", null, 0, 0, false, [])));
        _git.ListBranchesAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<GitBranch>>.Success([
            new GitBranch("main", null, true, null, "a1", null, "Init"),
            new GitBranch("old", null, false, null, "b2", null, "Old"),
        ]));
        _git.DeleteBranchAsync(default!, default!, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var response = await SendAsync("git.branch.delete", """{ "name": "old", "force": true }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        await _git.Received(1).DeleteBranchAsync(Folder, "old", true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitBranchDeleteRemote_DeletesTheRemoteBranch()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", null, 0, 0, false, [])));
        var topic = new GitBranch("origin/topic", "origin", false, null, "b2", null, "Topic");
        _git.ListBranchesAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<GitBranch>>.Success([
            new GitBranch("main", null, true, null, "a1", null, "Init"),
            topic,
        ]));
        _git.DeleteRemoteBranchAsync(default!, default!, default, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var response = await SendAsync(
            "git.branch.deleteRemote",
            """{ "name": "origin/topic", "signIn": { "url": "https://github.com", "username": "me", "password": "token" } }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        await _git.Received(1).DeleteRemoteBranchAsync(
            Folder, topic, Arg.Is<GitCredentials?>(c => c != null && c.Password == "token"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitBranchMerge_ReturnsTheOutcomeStatusAndBranches()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", null, 0, 0, false, [])));
        _git.ListBranchesAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<GitBranch>>.Success([
            new GitBranch("main", null, true, null, "a1", null, "Init"),
            new GitBranch("feature", null, false, null, "b2", null, "Work"),
        ]));
        _git.MergeBranchAsync(Folder, Arg.Is<GitBranch>(b => b.Name == "feature"), Arg.Any<CancellationToken>())
            .Returns(Result<BranchMergeResult>.Success(new BranchMergeResult(MergeOutcome.Conflicted, ["docs/notes.md"])));

        var response = await SendAsync("git.branch.merge", """{ "name": "feature", "remote": false }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal("conflicted", payload.GetProperty("outcome").GetString());
        Assert.Equal("main", payload.GetProperty("status").GetProperty("branch").GetString());
        Assert.Equal(2, payload.GetProperty("branches").GetArrayLength());
        Assert.Equal("docs/notes.md", payload.GetProperty("conflictsOutsideWorkspace")[0].GetString());
    }

    private static readonly GitStash Stash =
        new(0, "aaa111", "Login work", "main", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

    private void HasStashes(GitStatus status)
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<GitStatus>.Success(status));
        _git.ListStashesAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<GitStash>>.Success([Stash]));
    }

    [Fact]
    public async Task GitStashList_SendsEveryFieldTheClientReads()
    {
        HasStashes(new GitStatus("main", null, 0, 0, false, []));

        var response = await SendAsync("git.stash.list");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal(["status", "stashes"], payload.EnumerateObject().Select(p => p.Name));
        var stash = payload.GetProperty("stashes")[0];
        // The fields of GitStash in models/messages.ts.
        Assert.Equal(["id", "index", "message", "branch", "date"], stash.EnumerateObject().Select(p => p.Name));
        Assert.Equal("aaa111", stash.GetProperty("id").GetString());
        Assert.Equal("Login work", stash.GetProperty("message").GetString());
    }

    [Fact]
    public async Task GitStashPush_PassesTheMessage()
    {
        HasStashes(new GitStatus("main", null, 0, 0, false, [new GitChange("a.yaml", GitFileStatus.Modified)]));
        _git.StashAsync(default!, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var response = await SendAsync("git.stash.push", """{ "message": "Login work" }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        await _git.Received(1).StashAsync(Folder, "Login work", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitStashPush_WithNothingToStash_IsReported()
    {
        HasStashes(new GitStatus("main", null, 0, 0, false, []));

        var response = await SendAsync("git.stash.push", "{}");

        Assert.Equal(GitErrors.NothingToStashCode, ErrorCode(response));
    }

    [Fact]
    public async Task GitStashApply_ReturnsTheOutcomeStatusAndStashes()
    {
        HasStashes(new GitStatus("main", null, 0, 0, false, []));
        _git.ApplyStashAsync(Folder, Stash, true, Arg.Any<CancellationToken>())
            .Returns(Result<StashApplyResult>.Success(new StashApplyResult(StashApplyOutcome.Conflicted, ["docs/notes.md"])));

        var response = await SendAsync("git.stash.apply", """{ "id": "aaa111", "pop": true }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal(
            ["outcome", "status", "stashes", "conflictsOutsideWorkspace"],
            payload.EnumerateObject().Select(p => p.Name));
        Assert.Equal("conflicted", payload.GetProperty("outcome").GetString());
        Assert.Equal("docs/notes.md", payload.GetProperty("conflictsOutsideWorkspace")[0].GetString());
    }

    [Fact]
    public async Task GitStashDrop_DropsTheEntry_AndReportsUnknownOnes()
    {
        HasStashes(new GitStatus("main", null, 0, 0, false, []));
        _git.DropStashAsync(default!, default!).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));

        var dropped = await SendAsync("git.stash.drop", """{ "id": "aaa111" }""");
        var unknown = await SendAsync("git.stash.drop", """{ "id": "zzz" }""");

        Assert.True(dropped.GetProperty("ok").GetBoolean(), dropped.ToString());
        await _git.Received(1).DropStashAsync(Folder, Stash, Arg.Any<CancellationToken>());
        Assert.Equal(GitErrors.StashNotFoundCode, ErrorCode(unknown));
    }

    private static readonly GitWorktree MainWorktree = new("/work", Folder, "main", "a1", IsMain: true, IsCurrent: true);
    private static readonly GitWorktree FeatureWorktree = new("/work-feature", "/work-feature/my-api", "feature", "b2", false, false);

    [Fact]
    public async Task GitWorktreeList_SendsEveryFieldTheClientReads()
    {
        _current.Open(Folder);
        _git.ListWorktreesAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<GitWorktree>>.Success([MainWorktree, FeatureWorktree]));

        var response = await SendAsync("git.worktree.list");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var worktree = response.GetProperty("payload")[1];
        // The fields of GitWorktree in models/messages.ts.
        Assert.Equal(
            ["path", "workspaceFolder", "branch", "head", "main", "current", "locked", "prunable"],
            worktree.EnumerateObject().Select(p => p.Name));
        Assert.Equal("/work-feature/my-api", worktree.GetProperty("workspaceFolder").GetString());
    }

    [Fact]
    public async Task GitWorktreePickFolder_ReturnsTheChosenFolder()
    {
        _dialogs.PickFolderAsync(Arg.Any<string>()).Returns("/work");

        var response = await SendAsync("git.worktree.pickFolder");

        Assert.Equal("/work", response.GetProperty("payload").GetString());
    }

    [Fact]
    public async Task GitWorktreeAdd_CreatesTheWorktree()
    {
        _current.Open(Folder);
        _git.GetStatusAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<GitStatus>.Success(new GitStatus("main", null, 0, 0, false, [])));
        _git.ListBranchesAsync(Folder, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<GitBranch>>.Success([
            new GitBranch("main", null, true, null, "a1", null, "Init"),
        ]));
        _repository.FolderExists(Arg.Any<string>()).Returns(true);
        _git.AddWorktreeAsync(default!, default!, default!, default).ReturnsForAnyArgs(Result<Unit>.Success(Unit.Value));
        _git.ListWorktreesAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<GitWorktree>>.Success([MainWorktree, FeatureWorktree]));
        var secrets = _services.GetRequiredService<ISecretStore>();
        secrets.LoadAsync(default!).ReturnsForAnyArgs(
            Result<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>.Success(
                new Dictionary<string, IReadOnlyDictionary<string, string>>()));
        _services.GetRequiredService<IClientCertificateStore>().LoadAsync(default!).ReturnsForAnyArgs(
            Result<IReadOnlyDictionary<string, IReadOnlyList<Domain.Http.ClientCertificateSetting>>>.Success(
                new Dictionary<string, IReadOnlyList<Domain.Http.ClientCertificateSetting>>()));
        _services.GetRequiredService<IDotEnvValues>().CopyAsync(default!, default!).ReturnsForAnyArgs(Result<bool>.Success(false));

        var response = await SendAsync(
            "git.worktree.add",
            """{ "parentFolder": "/", "name": "work-feature", "branch": "feature", "createBranch": true }""");

        Assert.True(response.GetProperty("ok").GetBoolean(), response.ToString());
        var payload = response.GetProperty("payload");
        Assert.Equal(["worktree", "worktrees", "warning"], payload.EnumerateObject().Select(p => p.Name));
        Assert.Equal("/work-feature", payload.GetProperty("worktree").GetProperty("path").GetString());
        await _git.Received(1).AddWorktreeAsync(Folder, Path.Combine("/", "work-feature"), "feature", true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GitWorktreeRemove_RefusesTheOpenWorktree()
    {
        _current.Open(Folder);
        _git.ListWorktreesAsync(Folder, Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<GitWorktree>>.Success([MainWorktree, FeatureWorktree with { IsCurrent = true }]));

        var response = await SendAsync("git.worktree.remove", """{ "path": "/work-feature", "force": true }""");

        Assert.Equal(GitErrors.WorktreeInUseCode, ErrorCode(response));
        await _git.DidNotReceiveWithAnyArgs().RemoveWorktreeAsync(default!, default!, default);
    }

    private async Task<JsonElement> SendAsync(string type, string? payload = null)
    {
        var message = payload is null
            ? $$"""{ "id": "1", "type": "{{type}}" }"""
            : $$"""{ "id": "1", "type": "{{type}}", "payload": {{payload}} }""";
        var json = await _router.HandleAsync(message);
        Assert.NotNull(json);
        return JsonDocument.Parse(json).RootElement;
    }

    private static string? ErrorCode(JsonElement response) =>
        response.GetProperty("error").GetProperty("code").GetString();

    private static ILocalOnlyFiles CreateLocalFiles()
    {
        var files = Substitute.For<ILocalOnlyFiles>();
        files.List(Arg.Any<string>()).Returns(new HashSet<WorkspacePath>());
        return files;
    }
}
