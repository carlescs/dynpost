using Dynpost.Application.Git;
using Dynpost.Domain.Git;
using Dynpost.Infrastructure.Git;

namespace Dynpost.Infrastructure.Tests.Git;

/// <summary>Runs <see cref="GitCliService"/> against real temporary repositories.</summary>
public sealed class GitCliServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly GitCliService _git = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task MissingFolder_IsReported()
    {
        var result = await _git.GetStatusAsync(_temp.Combine("missing"));

        Assert.Equal(GitErrors.WorkspaceNotFoundCode, result.Error?.Code);
    }

    [Fact]
    public async Task FolderOutsideARepository_IsReported()
    {
        var result = await _git.GetStatusAsync(_temp.Path);

        Assert.Equal(GitErrors.NotARepositoryCode, result.Error?.Code);
    }

    [Fact]
    public async Task Init_CreatesARepositoryThatIgnoresTheLocalFolder()
    {
        var workspace = _temp.Combine("new");
        Write(workspace, "health.yaml", "name: Health\n");
        Write(workspace, ".dynpost/secrets.yaml", "apiToken: secret\n");

        var result = await _git.InitAsync(workspace);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True(Directory.Exists(Path.Combine(workspace, ".git")));
        Assert.Equal(".dynpost/\n", await File.ReadAllTextAsync(Path.Combine(workspace, ".gitignore")));
        var status = await _git.GetStatusAsync(workspace);
        Assert.True(status.IsSuccess, status.Error?.Message);
        Assert.Equal([".gitignore", "health.yaml"], status.Value.Changes.Select(c => c.Path).Order());
    }

    [Fact]
    public async Task MoveTrackedFolder_RenamesItWithGit_EvenWhenOnlyTheCaseChanges()
    {
        var workspace = _temp.Combine("api");
        Write(workspace, "Requests/health.yaml", "name: Health\n");
        TestGit.Run(_temp.Path, "init", "--quiet", workspace);
        TestGit.Configure(workspace);
        TestGit.CommitAll(workspace, "first");
        Write(workspace, "Requests/draft.yaml", "name: Draft\n");

        var result = await _git.MoveTrackedFolderAsync(workspace, "Requests", "requests");

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True(result.Value);
        Assert.Equal(["requests"], new DirectoryInfo(workspace).EnumerateDirectories().Select(d => d.Name).Where(n => n != ".git"));
        Assert.Equal("name: Draft\n", await File.ReadAllTextAsync(Path.Combine(workspace, "requests", "draft.yaml")));
        Assert.Equal("requests/health.yaml\n", TestGit.Run(workspace, "ls-files"));
    }

    [Fact]
    public async Task MoveTrackedFolder_LeavesFoldersGitDoesNotTrack()
    {
        var outside = _temp.Combine("outside");
        Write(outside, "Requests/health.yaml", "name: Health\n");
        var repository = _temp.Combine("repository");
        Write(repository, "Requests/health.yaml", "name: Health\n");
        TestGit.Run(_temp.Path, "init", "--quiet", repository);

        var notARepository = await _git.MoveTrackedFolderAsync(outside, "Requests", "requests");
        var untracked = await _git.MoveTrackedFolderAsync(repository, "Requests", "requests");

        Assert.False(notARepository.Value);
        Assert.False(untracked.Value);
        Assert.True(File.Exists(Path.Combine(outside, "Requests", "health.yaml")));
        Assert.True(File.Exists(Path.Combine(repository, "Requests", "health.yaml")));
    }

    [Fact]
    public async Task Clone_CopiesTheRepositoryIntoANewFolder()
    {
        var source = _temp.Combine("source");
        Write(source, "requests/health.yaml", "name: Health\n");
        TestGit.Run(_temp.Path, "init", "--quiet", source);
        TestGit.Configure(source);
        TestGit.CommitAll(source, "first");
        var destination = _temp.Combine("clones", "api");
        Directory.CreateDirectory(_temp.Combine("clones"));

        var result = await _git.CloneAsync(Url(source), destination);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("name: Health\n", await File.ReadAllTextAsync(Path.Combine(destination, "requests", "health.yaml")));
        Assert.Equal(TestGit.Head(source), TestGit.Head(destination));
    }

    [Fact]
    public async Task Clone_IntoAFolderThatIsNotEmpty_IsReported()
    {
        var source = _temp.Combine("source");
        TestGit.Run(_temp.Path, "init", "--quiet", source);
        var destination = _temp.Combine("taken");
        Write(destination, "notes.txt", "mine");

        var result = await _git.CloneAsync(Url(source), destination);

        Assert.Equal(GitErrors.CloneDestinationExistsCode, result.Error?.Code);
        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(destination, "notes.txt")));
    }

    [Fact]
    public async Task Clone_FromAMissingRepository_IsReported()
    {
        var result = await _git.CloneAsync(Url(_temp.Combine("missing")), _temp.Combine("api"));

        Assert.True(result.IsFailure);
        Assert.False(Directory.Exists(_temp.Combine("api")));
    }

    [Fact]
    public async Task Clone_IntoAMissingParentFolder_IsReported()
    {
        var result = await _git.CloneAsync(Url("https://example.invalid/a.git"), _temp.Combine("missing", "api"));

        Assert.Equal(GitErrors.WorkspaceNotFoundCode, result.Error?.Code);
    }

    [Fact]
    public async Task Init_AppendsToAnExistingGitIgnore()
    {
        var workspace = _temp.Combine("new");
        Write(workspace, ".gitignore", "*.log");

        var result = await _git.InitAsync(workspace);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("*.log\n.dynpost/\n", await File.ReadAllTextAsync(Path.Combine(workspace, ".gitignore")));
    }

    [Fact]
    public async Task Init_LeavesAGitIgnoreThatAlreadyIgnoresTheLocalFolder()
    {
        var workspace = _temp.Combine("new");
        Write(workspace, ".gitignore", "/.dynpost\r\nbin/\r\n");

        var result = await _git.InitAsync(workspace);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("/.dynpost\r\nbin/\r\n", await File.ReadAllTextAsync(Path.Combine(workspace, ".gitignore")));
    }

    [Fact]
    public async Task Init_InsideARepository_IsRefused()
    {
        var repository = InitRepository("repo");
        var workspace = Path.Combine(repository, "api");
        Directory.CreateDirectory(workspace);

        var result = await _git.InitAsync(workspace);

        Assert.Equal(GitErrors.AlreadyARepositoryCode, result.Error?.Code);
        Assert.False(Directory.Exists(Path.Combine(workspace, ".git")));
        Assert.False(File.Exists(Path.Combine(workspace, ".gitignore")));
    }

    [Fact]
    public async Task Init_MissingFolder_IsReported()
    {
        var result = await _git.InitAsync(_temp.Combine("missing"));

        Assert.Equal(GitErrors.WorkspaceNotFoundCode, result.Error?.Code);
    }

    [Fact]
    public async Task MissingGitExecutable_IsReported()
    {
        var git = new GitCliService("dynpost-no-such-git-executable");

        var result = await git.GetStatusAsync(_temp.Path);

        Assert.Equal(GitErrors.GitNotInstalledCode, result.Error?.Code);
    }

    [Fact]
    public async Task Status_ListsWorkspaceChangesRelativeToTheWorkspace()
    {
        var repository = InitRepository("repo");
        var workspace = Path.Combine(repository, "api");
        Write(workspace, "health.yaml", "name: Health\n");
        Write(workspace, "old.yaml", "name: Old\n");
        Write(repository, "README.md", "# Repo\n");
        TestGit.CommitAll(repository, "Initial");

        Write(workspace, "health.yaml", "name: Health check\n");
        File.Delete(Path.Combine(workspace, "old.yaml"));
        Write(workspace, "users/get user.yaml", "name: Get user\n");
        Write(workspace, ".dynpost/secrets.yaml", "apiToken: secret\n");
        Write(repository, "README.md", "# Changed outside the workspace\n");

        var result = await _git.GetStatusAsync(workspace);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var status = result.Value;
        Assert.Equal("main", status.Branch);
        Assert.Null(status.Upstream);
        Assert.False(status.IsMerging);
        Assert.Equal(
            new[]
            {
                new GitChange("health.yaml", GitFileStatus.Modified),
                new GitChange("old.yaml", GitFileStatus.Deleted),
                new GitChange("users/get user.yaml", GitFileStatus.Untracked),
            },
            status.Changes);
    }

    [Fact]
    public async Task Commit_CommitsEveryWorkspaceChange_ButNotLocalOrOutsideFiles()
    {
        var repository = InitRepository("repo");
        var workspace = Path.Combine(repository, "api");
        Write(workspace, "users/create-user.yaml", "name: Create user\n");
        Write(workspace, ".dynpost/secrets.yaml", "apiToken: secret\n");
        Write(repository, "outside.txt", "not part of the workspace\n");

        var result = await _git.CommitAsync(workspace, Message("Add create user"), paths: null);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(TestGit.Head(repository), result.Value);
        Assert.Equal("api/users/create-user.yaml\n", CommittedFiles(repository));
        Assert.Equal("Add create user", TestGit.Run(repository, "log", "-1", "--format=%B").Trim());
        var status = await _git.GetStatusAsync(workspace);
        Assert.Empty(status.Value.Changes);
    }

    [Fact]
    public async Task Discard_RevertsEditsAndDeletions_AndRemovesNewFiles()
    {
        var repository = InitRepository("repo");
        Write(repository, "edited.yaml", "name: Edited\n");
        Write(repository, "deleted.yaml", "name: Deleted\n");
        Write(repository, "old.yaml", "name: Old\n");
        Write(repository, "keep.yaml", "name: Keep\n");
        TestGit.CommitAll(repository, "Initial");
        Write(repository, "edited.yaml", "name: Changed\n");
        File.Delete(Path.Combine(repository, "deleted.yaml"));
        TestGit.Run(repository, "mv", "old.yaml", "renamed.yaml");
        Write(repository, "staged.yaml", "name: Staged\n");
        TestGit.Run(repository, "add", "staged.yaml");
        Write(repository, "untracked/new.yaml", "name: New\n");
        Write(repository, "keep.yaml", "name: Keep changed\n");

        var status = (await _git.GetStatusAsync(repository)).Value;
        var result = await _git.DiscardChangesAsync(repository, status.Changes.Where(c => c.Path != "keep.yaml").ToList());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("name: Edited\n", await File.ReadAllTextAsync(Path.Combine(repository, "edited.yaml")));
        Assert.True(File.Exists(Path.Combine(repository, "deleted.yaml")));
        Assert.True(File.Exists(Path.Combine(repository, "old.yaml")));
        Assert.False(File.Exists(Path.Combine(repository, "renamed.yaml")));
        Assert.False(File.Exists(Path.Combine(repository, "staged.yaml")));
        Assert.False(File.Exists(Path.Combine(repository, "untracked", "new.yaml")));
        var after = (await _git.GetStatusAsync(repository)).Value;
        Assert.Equal(new[] { new GitChange("keep.yaml", GitFileStatus.Modified) }, after.Changes);
    }

    [Fact]
    public async Task Discard_RemovesAnUntrackedFileEvenAfterRestoringItsIgnoreRule()
    {
        var repository = InitRepository("repo");
        Write(repository, ".gitignore", "*.log\n");
        TestGit.CommitAll(repository, "Ignore logs");
        Write(repository, ".gitignore", string.Empty);
        Write(repository, "debug.log", "debug\n");

        var status = (await _git.GetStatusAsync(repository)).Value;
        var result = await _git.DiscardChangesAsync(repository, status.Changes);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.False(File.Exists(Path.Combine(repository, "debug.log")));
        Assert.Equal("*.log\n", await File.ReadAllTextAsync(Path.Combine(repository, ".gitignore")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Commit_WithAGitIgnoredLocalFolder_Succeeds(bool selectedPaths)
    {
        // The usual setup: Dynpost's init adds .dynpost/ to .gitignore, and the folder holds secrets.
        var workspace = _temp.Combine("repo");
        Write(workspace, "a.yaml", "name: A\n");
        Write(workspace, ".dynpost/secrets.yaml", "token: secret\n");
        Assert.True((await _git.InitAsync(workspace)).IsSuccess);
        TestGit.Configure(workspace);

        var result = await _git.CommitAsync(workspace, Message("Add A"), selectedPaths ? ["a.yaml", ".gitignore"] : null);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(".gitignore\na.yaml\n", CommittedFiles(workspace));
    }

    [Fact]
    public async Task Commit_WithAnUnignoredLocalFolder_LeavesItOut()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        Write(repository, ".dynpost/secrets.yaml", "token: secret\n");

        var result = await _git.CommitAsync(repository, Message("Add A"), null);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("a.yaml\n", CommittedFiles(repository));
    }

    [Fact]
    public async Task Commit_WithPaths_CommitsOnlyThosePaths()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        Write(repository, "b.yaml", "name: B\n");

        var result = await _git.CommitAsync(repository, Message("Add A"), ["a.yaml"]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("a.yaml\n", CommittedFiles(repository));
        var status = await _git.GetStatusAsync(repository);
        Assert.Equal(new[] { new GitChange("b.yaml", GitFileStatus.Untracked) }, status.Value.Changes);
    }

    [Fact]
    public async Task Commit_OfRenamesThatOnlyChangeCase_CommitsThem()
    {
        var repository = InitRepository("repo");
        Write(repository, "Requests/health.yaml", "name: Health\n");
        Write(repository, "Requests/users.yaml", "name: Users\n");
        TestGit.CommitAll(repository, "first");
        TestGit.Run(repository, "mv", "Requests", "renaming");
        TestGit.Run(repository, "mv", "renaming", "requests");
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            // A case-sensitive file system: the old name finds the files, as on Windows and macOS.
            TestGit.Run(repository, "config", "core.ignorecase", "true");
            Directory.CreateSymbolicLink(Path.Combine(repository, "Requests"), "requests");
            await File.AppendAllTextAsync(Path.Combine(repository, ".git", "info", "exclude"), "/Requests\n");
        }

        var result = await _git.CommitAsync(repository, Message("Rename"), paths: null);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("requests/health.yaml\nrequests/users.yaml\n", CommittedFiles(repository));
        Assert.Empty((await _git.GetStatusAsync(repository)).Value.Changes);
    }

    [Fact]
    public async Task Commit_WithPaths_LeavesOtherStagedChangesStaged()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        Write(repository, "b.yaml", "name: B\n");
        Write(repository, "c.yaml", "name: C\n");
        TestGit.CommitAll(repository, "first");
        Write(repository, "a.yaml", "name: A2\n");
        Write(repository, "b.yaml", "name: B2\n");
        TestGit.Run(repository, "add", "b.yaml");
        File.Delete(Path.Combine(repository, "c.yaml"));

        var result = await _git.CommitAsync(repository, Message("Edit A, remove C"), ["a.yaml", "c.yaml"]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("a.yaml\nc.yaml\n", CommittedFiles(repository));
        Assert.Equal("name: A2\n", TestGit.Run(repository, "show", "HEAD:a.yaml"));
        Assert.Equal("name: B\n", TestGit.Run(repository, "show", "HEAD:b.yaml"));
        Assert.Equal("M  b.yaml\n", TestGit.Run(repository, "status", "--porcelain"));
    }

    [Fact]
    public async Task Status_ReportsHowMuchOfEachChangeIsStaged()
    {
        var repository = InitRepository("repo");
        Write(repository, "staged.yaml", "name: A\n");
        Write(repository, "partly.yaml", "name: B\n");
        Write(repository, "unstaged.yaml", "name: C\n");
        TestGit.CommitAll(repository, "first");
        Write(repository, "staged.yaml", "name: A2\n");
        Write(repository, "partly.yaml", "name: B2\n");
        TestGit.Run(repository, "add", "staged.yaml", "partly.yaml");
        Write(repository, "partly.yaml", "name: B3\n");
        Write(repository, "unstaged.yaml", "name: C2\n");
        Write(repository, "new.yaml", "name: D\n");

        var status = (await _git.GetStatusAsync(repository)).Value;

        Assert.Equal(
            new[]
            {
                new GitChange("new.yaml", GitFileStatus.Untracked),
                new GitChange("partly.yaml", GitFileStatus.Modified, Index: GitIndexState.PartlyStaged),
                new GitChange("staged.yaml", GitFileStatus.Modified, Index: GitIndexState.Staged),
                new GitChange("unstaged.yaml", GitFileStatus.Modified),
            },
            status.Changes);
        Assert.True(status.HasStagedChanges);
    }

    [Fact]
    public async Task StageThenUnstage_MovesChangesInAndOutOfTheIndex_LeavingTheFiles()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        Write(repository, "gone.yaml", "name: Gone\n");
        TestGit.CommitAll(repository, "first");
        Write(repository, "a.yaml", "name: A2\n");
        File.Delete(Path.Combine(repository, "gone.yaml"));
        Write(repository, "new.yaml", "name: New\n");

        var staged = await _git.StageAsync(repository, ["a.yaml", "gone.yaml", "new.yaml"]);

        Assert.True(staged.IsSuccess, staged.Error?.Message);
        Assert.Equal("M  a.yaml\nD  gone.yaml\nA  new.yaml\n", TestGit.Run(repository, "status", "--porcelain"));

        var unstaged = await _git.UnstageAsync(repository, ["a.yaml", "gone.yaml", "new.yaml"]);

        Assert.True(unstaged.IsSuccess, unstaged.Error?.Message);
        Assert.Equal(" M a.yaml\n D gone.yaml\n?? new.yaml\n", TestGit.Run(repository, "status", "--porcelain"));
        Assert.Equal("name: A2\n", await File.ReadAllTextAsync(Path.Combine(repository, "a.yaml")));
    }

    [Fact]
    public async Task Unstage_BeforeTheFirstCommit_TakesTheFileOutOfTheIndex()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.Run(repository, "add", "a.yaml");

        var result = await _git.UnstageAsync(repository, ["a.yaml"]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Contains("?? a.yaml", TestGit.Run(repository, "status", "--porcelain"));
    }

    [Fact]
    public async Task Stage_OfAPathInTheLocalFolder_IsRefused()
    {
        var repository = InitRepository("repo");

        var result = await _git.StageAsync(repository, [".dynpost/secrets.yaml"]);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task CommitIndex_CommitsOnlyWhatIsStaged()
    {
        var repository = InitRepository("repo");
        var workspace = Path.Combine(repository, "api");
        Write(workspace, "a.yaml", "name: A\n");
        Write(workspace, "b.yaml", "name: B\n");
        Write(repository, "outside.txt", "outside\n");
        TestGit.CommitAll(repository, "first");
        Write(workspace, "a.yaml", "name: A2\n");
        TestGit.Run(repository, "add", "api/a.yaml");
        Write(workspace, "a.yaml", "name: A3\n");
        Write(workspace, "b.yaml", "name: B2\n");
        Write(repository, "outside.txt", "outside 2\n");
        TestGit.Run(repository, "add", "outside.txt");

        var result = await _git.CommitIndexAsync(workspace, Message("Edit A"));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("api/a.yaml\n", CommittedFiles(repository));
        Assert.Equal("name: A2\n", TestGit.Run(repository, "show", "HEAD:api/a.yaml"));
        Assert.Equal("name: A3\n", await File.ReadAllTextAsync(Path.Combine(workspace, "a.yaml")));
        Assert.Equal(" M api/a.yaml\n M api/b.yaml\nM  outside.txt\n", TestGit.Run(repository, "status", "--porcelain"));
    }

    [Fact]
    public async Task CommitIndex_BeforeTheFirstCommit_CommitsTheStagedFiles()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        Write(repository, "b.yaml", "name: B\n");
        TestGit.Run(repository, "add", "a.yaml");

        var result = await _git.CommitIndexAsync(repository, Message("Add A"));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("a.yaml\n", TestGit.Run(repository, "ls-tree", "-r", "--name-only", "HEAD"));
    }

    [Fact]
    public async Task Discard_OfAPartlyStagedFile_KeepsWhatIsStaged()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "first");
        Write(repository, "a.yaml", "name: A2\n");
        TestGit.Run(repository, "add", "a.yaml");
        Write(repository, "a.yaml", "name: A3\n");

        var status = (await _git.GetStatusAsync(repository)).Value;
        var result = await _git.DiscardChangesAsync(repository, status.Changes);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("name: A2\n", await File.ReadAllTextAsync(Path.Combine(repository, "a.yaml")));
        Assert.Equal("M  a.yaml\n", TestGit.Run(repository, "status", "--porcelain"));
    }

    [Fact]
    public async Task Push_WithSetUpstream_PublishesTheBranch()
    {
        var remote = InitBareRemote();
        var repository = InitRepository("repo");
        TestGit.Run(repository, "remote", "add", "origin", remote);
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");

        var push = await _git.PushAsync(repository, setUpstream: true);

        Assert.True(push.IsSuccess, push.Error?.Message);
        var status = await _git.GetStatusAsync(repository);
        Assert.Equal("origin/main", status.Value.Upstream);
        Assert.Equal(0, status.Value.Ahead);
        Assert.Equal(TestGit.Head(repository), TestGit.Run(remote, "rev-parse", "main").Trim());
    }

    [Fact]
    public async Task PushThenPull_SyncsTwoClones()
    {
        var (alice, bob) = InitTwoClones();
        Write(alice, "a.yaml", "name: A changed\n");
        TestGit.CommitAll(alice, "Change A");

        var push = await _git.PushAsync(alice, setUpstream: false);
        var pull = await _git.PullAsync(bob);
        var again = await _git.PullAsync(bob);

        Assert.True(push.IsSuccess, push.Error?.Message);
        Assert.True(pull.IsSuccess, pull.Error?.Message);
        Assert.Equal(PullOutcome.Updated, pull.Value);
        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.Equal(PullOutcome.UpToDate, again.Value);
        Assert.Equal("name: A changed\n", await File.ReadAllTextAsync(Path.Combine(bob, "a.yaml")));
    }

    [Fact]
    public async Task Push_BehindTheRemote_IsRejected()
    {
        var (alice, bob) = InitTwoClones();
        Write(alice, "a.yaml", "name: From Alice\n");
        TestGit.CommitAll(alice, "Alice");
        TestGit.Run(alice, "push", "--quiet");
        Write(bob, "b.yaml", "name: From Bob\n");
        TestGit.CommitAll(bob, "Bob");

        var push = await _git.PushAsync(bob, setUpstream: false);

        Assert.Equal(GitErrors.PushRejectedCode, push.Error?.Code);
    }

    [Fact]
    public async Task Pull_WithConflictingChanges_LeavesTheConflictForTheUser()
    {
        var (alice, bob) = InitTwoClones();
        Write(alice, "a.yaml", "name: From Alice\n");
        TestGit.CommitAll(alice, "Alice");
        TestGit.Run(alice, "push", "--quiet");
        Write(bob, "a.yaml", "name: From Bob\n");
        TestGit.CommitAll(bob, "Bob");

        var pull = await _git.PullAsync(bob);

        Assert.True(pull.IsSuccess, pull.Error?.Message);
        Assert.Equal(PullOutcome.Conflicted, pull.Value);
        var status = (await _git.GetStatusAsync(bob)).Value;
        Assert.True(status.IsMerging);
        Assert.Equal(new[] { new GitChange("a.yaml", GitFileStatus.Conflicted) }, status.Changes);
        Assert.Contains("<<<<<<<", await File.ReadAllTextAsync(Path.Combine(bob, "a.yaml")));
    }

    [Fact]
    public async Task Conflict_ReportsAllVersionsAndTheMergeMessage()
    {
        var bob = await ConflictedMergeAsync();

        var status = (await _git.GetStatusAsync(bob)).Value;
        var conflict = await _git.GetConflictAsync(bob, "a.yaml");

        Assert.StartsWith("Merge branch", status.MergeMessage);
        Assert.DoesNotContain("#", status.MergeMessage);
        Assert.True(conflict.IsSuccess, conflict.Error?.Message);
        Assert.Equal("name: A\n", conflict.Value.Base);
        Assert.Equal("name: From Bob\n", conflict.Value.Ours);
        Assert.Equal("name: From Alice\n", conflict.Value.Theirs);
        Assert.True(conflict.Value.HasConflictMarkers);

        var deletedByThem = (await _git.GetConflictAsync(bob, "d.yaml")).Value;
        Assert.Equal("name: Changed by Bob\n", deletedByThem.Ours);
        Assert.Null(deletedByThem.Theirs);
    }

    [Fact]
    public async Task Conflict_WithTheFileReplacedByASymbolicLink_DoesNotFollowIt()
    {
        var bob = await ConflictedMergeAsync();
        var secret = _temp.Combine("secret.txt");
        await File.WriteAllTextAsync(secret, "password\n");
        File.Delete(Path.Combine(bob, "a.yaml"));
        if (!TryCreateSymbolicLink(Path.Combine(bob, "a.yaml"), secret))
        {
            return; // Creating links needs extra rights on Windows.
        }

        var conflict = await _git.GetConflictAsync(bob, "a.yaml");

        Assert.True(conflict.IsSuccess, conflict.Error?.Message);
        Assert.Equal(secret, conflict.Value.Working);
    }

    [Fact]
    public async Task ResolvingEveryFile_ThenCommitting_CompletesTheMerge()
    {
        var bob = await ConflictedMergeAsync();

        var theirs = await _git.ResolveConflictAsync(bob, "a.yaml", ConflictResolution.Theirs);
        var deleted = await _git.ResolveConflictAsync(bob, "d.yaml", ConflictResolution.Theirs);

        Assert.True(theirs.IsSuccess, theirs.Error?.Message);
        Assert.True(deleted.IsSuccess, deleted.Error?.Message);
        Assert.Equal("name: From Alice\n", await File.ReadAllTextAsync(Path.Combine(bob, "a.yaml")));
        Assert.False(File.Exists(Path.Combine(bob, "d.yaml")));
        var status = (await _git.GetStatusAsync(bob)).Value;
        Assert.True(status.IsMerging);
        Assert.False(status.HasConflicts);

        var commit = await _git.CommitAsync(bob, Message(status.MergeMessage!), paths: null);

        Assert.True(commit.IsSuccess, commit.Error?.Message);
        var after = (await _git.GetStatusAsync(bob)).Value;
        Assert.False(after.IsMerging);
        Assert.Equal(2, TestGit.Run(bob, "rev-list", "--parents", "-n", "1", "HEAD").Trim().Split(' ').Length - 1);
    }

    [Fact]
    public async Task Resolve_Ours_And_Edited()
    {
        var bob = await ConflictedMergeAsync();
        Write(bob, "a.yaml", "name: From Bob and Alice\n");

        var edited = await _git.ResolveConflictAsync(bob, "a.yaml", ConflictResolution.Edited);
        var ours = await _git.ResolveConflictAsync(bob, "d.yaml", ConflictResolution.Ours);

        Assert.True(edited.IsSuccess, edited.Error?.Message);
        Assert.True(ours.IsSuccess, ours.Error?.Message);
        Assert.Equal("name: Changed by Bob\n", await File.ReadAllTextAsync(Path.Combine(bob, "d.yaml")));
        Assert.Equal("name: From Bob and Alice\n", TestGit.Run(bob, "show", ":a.yaml"));
        Assert.False((await _git.GetStatusAsync(bob)).Value.HasConflicts);
    }

    [Fact]
    public async Task AbortMerge_RestoresTheBranch()
    {
        var bob = await ConflictedMergeAsync();

        var abort = await _git.AbortMergeAsync(bob);

        Assert.True(abort.IsSuccess, abort.Error?.Message);
        var status = (await _git.GetStatusAsync(bob)).Value;
        Assert.False(status.IsMerging);
        Assert.Empty(status.Changes);
        Assert.Null(status.MergeMessage);
        Assert.Equal("name: From Bob\n", await File.ReadAllTextAsync(Path.Combine(bob, "a.yaml")));
    }

    /// <summary>
    /// Bob's clone after a pull that conflicts on <c>a.yaml</c> (both changed it) and
    /// <c>d.yaml</c> (Alice deleted it, Bob changed it).
    /// </summary>
    [Fact]
    public async Task Diff_ReadsTheCommittedAndWorkingVersions()
    {
        var repository = InitRepository("repo");
        var workspace = Path.Combine(repository, "api");
        Write(workspace, "users/get.yaml", "name: Get\n");
        Write(workspace, "old.yaml", "name: Old\n");
        TestGit.CommitAll(repository, "Initial");
        Write(workspace, "users/get.yaml", "name: Get user\n");
        Write(workspace, "new.yaml", "name: New\n");
        File.Delete(Path.Combine(workspace, "old.yaml"));

        var modified = await _git.GetFileDiffAsync(workspace, new GitChange("users/get.yaml", GitFileStatus.Modified));
        var added = await _git.GetFileDiffAsync(workspace, new GitChange("new.yaml", GitFileStatus.Untracked));
        var deleted = await _git.GetFileDiffAsync(workspace, new GitChange("old.yaml", GitFileStatus.Deleted));

        Assert.True(modified.IsSuccess, modified.Error?.Message);
        Assert.Equal("name: Get\n", modified.Value.Original);
        Assert.Equal("name: Get user\n", modified.Value.Modified);
        Assert.Null(added.Value.Original);
        Assert.Equal("name: New\n", added.Value.Modified);
        Assert.Equal("name: Old\n", deleted.Value.Original);
        Assert.Null(deleted.Value.Modified);
    }

    [Fact]
    public async Task Diff_OfARename_ReadsTheOriginalAtItsOldPath()
    {
        var workspace = InitRepository("repo");
        Write(workspace, "a.yaml", "name: A\n");
        TestGit.CommitAll(workspace, "Initial");
        TestGit.Run(workspace, "mv", "a.yaml", "b.yaml");
        Write(workspace, "b.yaml", "name: B\n");

        var diff = await _git.GetFileDiffAsync(workspace, new GitChange("b.yaml", GitFileStatus.Renamed, "a.yaml"));

        Assert.True(diff.IsSuccess, diff.Error?.Message);
        Assert.Equal("name: A\n", diff.Value.Original);
        Assert.Equal("name: B\n", diff.Value.Modified);
    }

    [Fact]
    public async Task Diff_BeforeTheFirstCommit_HasNoOriginal()
    {
        var workspace = InitRepository("repo");
        Write(workspace, "a.yaml", "name: A\n");

        var diff = await _git.GetFileDiffAsync(workspace, new GitChange("a.yaml", GitFileStatus.Modified));

        Assert.True(diff.IsSuccess, diff.Error?.Message);
        Assert.Null(diff.Value.Original);
        Assert.Equal("name: A\n", diff.Value.Modified);
    }

    [Fact]
    public async Task Diff_OfABinaryFile_HasNoText()
    {
        var workspace = InitRepository("repo");
        File.WriteAllBytes(Path.Combine(workspace, "logo.png"), [0x89, 0x50, 0x00, 0x01]);

        var diff = await _git.GetFileDiffAsync(workspace, new GitChange("logo.png", GitFileStatus.Untracked));

        Assert.True(diff.Value.IsBinary);
        Assert.Null(diff.Value.Modified);
    }

    [Fact]
    public async Task Diff_OfAPathOutsideTheWorkspace_IsRefused()
    {
        var workspace = InitRepository("repo");

        var diff = await _git.GetFileDiffAsync(workspace, new GitChange("../secret.txt", GitFileStatus.Modified));

        Assert.Equal(GitErrors.FileNotChangedCode, diff.Error?.Code);
    }

    [Fact]
    public async Task Diff_OfAFileRemovedFromTheIndexButKept_ComparesBothVersions()
    {
        var workspace = InitRepository("repo");
        Write(workspace, "a.yaml", "name: A\n");
        TestGit.CommitAll(workspace, "Initial");
        TestGit.Run(workspace, "rm", "--cached", "--quiet", "a.yaml");
        Write(workspace, "a.yaml", "name: A2\n");

        var deleted = await _git.GetFileDiffAsync(workspace, new GitChange("a.yaml", GitFileStatus.Deleted));
        var untracked = await _git.GetFileDiffAsync(workspace, new GitChange("a.yaml", GitFileStatus.Untracked));

        Assert.Equal(("name: A\n", "name: A2\n"), (deleted.Value.Original, deleted.Value.Modified));
        Assert.Equal(("name: A\n", "name: A2\n"), (untracked.Value.Original, untracked.Value.Modified));
    }

    [Fact]
    public async Task Diff_OfASymbolicLink_ShowsItsTarget_WithoutFollowingIt()
    {
        var workspace = InitRepository("repo");
        var secret = _temp.Combine("secret.txt");
        await File.WriteAllTextAsync(secret, "password\n");
        if (!TryCreateSymbolicLink(Path.Combine(workspace, "link.yaml"), secret))
        {
            return; // Creating links needs extra rights on Windows.
        }

        var diff = await _git.GetFileDiffAsync(workspace, new GitChange("link.yaml", GitFileStatus.Untracked));

        Assert.True(diff.IsSuccess, diff.Error?.Message);
        Assert.Equal(secret, diff.Value.Modified);
    }

    [Fact]
    public async Task Diff_ThroughALinkedFolder_IsRefused()
    {
        var workspace = InitRepository("repo");
        var outside = _temp.Combine("outside");
        Write(outside, "secret.yaml", "password\n");
        if (!TryCreateSymbolicLink(Path.Combine(workspace, "linked"), outside))
        {
            return; // Creating links needs extra rights on Windows.
        }

        var diff = await _git.GetFileDiffAsync(workspace, new GitChange("linked/secret.yaml", GitFileStatus.Untracked));

        Assert.Equal(GitErrors.CommandFailedCode, diff.Error?.Code);
        Assert.DoesNotContain("password", diff.Error!.Message);
    }

    [Fact]
    public async Task Remotes_CanBeAddedRenamedChangedAndRemoved()
    {
        var workspace = InitRepository("repo");
        Assert.Empty((await _git.ListRemotesAsync(workspace)).Value);

        Assert.True((await _git.AddRemoteAsync(workspace, Name("origin"), Url("https://example.com/a.git"))).IsSuccess);
        Assert.True((await _git.AddRemoteAsync(workspace, Name("backup"), Url("git@example.com:b.git"))).IsSuccess);
        TestGit.Run(workspace, "remote", "set-url", "--push", "backup", "ssh://example.com/push.git");

        var remotes = (await _git.ListRemotesAsync(workspace)).Value;
        Assert.Equal(
            [
                new GitRemote("backup", "git@example.com:b.git", "ssh://example.com/push.git"),
                new GitRemote("origin", "https://example.com/a.git", "https://example.com/a.git"),
            ],
            remotes);

        Assert.True((await _git.RenameRemoteAsync(workspace, "origin", Name("upstream"))).IsSuccess);
        Assert.True((await _git.SetRemoteUrlAsync(workspace, "upstream", Url("https://example.com/c.git"))).IsSuccess);
        Assert.True((await _git.RemoveRemoteAsync(workspace, "backup")).IsSuccess);

        remotes = (await _git.ListRemotesAsync(workspace)).Value;
        Assert.Equal([new GitRemote("upstream", "https://example.com/c.git", "https://example.com/c.git")], remotes);
    }

    [Fact]
    public async Task Remotes_GitFailures_AreReported()
    {
        var workspace = InitRepository("repo");

        var result = await _git.RemoveRemoteAsync(workspace, "missing");

        Assert.Equal(GitErrors.CommandFailedCode, result.Error?.Code);
    }

    [Fact]
    public void ParseRemotes_ReadsFetchAndPushUrls()
    {
        var remotes = GitCliService.ParseRemotes(
            "origin\thttps://a (fetch)\r\norigin\thttps://a (push)\nfork\t/path with spaces (fetch)\nfork\tssh://p (push)\n");

        Assert.Equal(
            [new GitRemote("fork", "/path with spaces", "ssh://p"), new GitRemote("origin", "https://a", "https://a")],
            remotes);
    }

    [Fact]
    public async Task Pull_OverUncommittedChanges_NamesTheFiles()
    {
        var (alice, bob) = InitTwoClones();
        Write(alice, "a.yaml", "name: From Alice\n");
        TestGit.CommitAll(alice, "Alice");
        TestGit.Run(alice, "push", "--quiet");
        Write(bob, "a.yaml", "name: Unsaved work\n");

        var pull = await _git.PullAsync(bob);

        Assert.Equal(GitErrors.LocalChangesOverwrittenCode, pull.Error?.Code);
        Assert.Contains("a.yaml", pull.Error!.Message);
        Assert.Equal("name: Unsaved work\n", await File.ReadAllTextAsync(Path.Combine(bob, "a.yaml")));
    }

    [Fact]
    public async Task TrackRemoteBranch_ThenPull_JoinsALocalRepositoryWithAnExistingRemote()
    {
        var (alice, _) = InitTwoClones();
        var remote = _temp.Combine("remote.git");
        var local = InitRepository("local");
        Write(local, "b.yaml", "name: B\n");
        TestGit.CommitAll(local, "Local start");
        TestGit.Run(local, "remote", "add", "origin", remote);

        var tracked = await _git.TrackRemoteBranchAsync(local, "main");
        var pull = await _git.PullAsync(local, allowUnrelatedHistories: true);

        Assert.True(tracked.IsSuccess, tracked.Error?.Message);
        Assert.True(tracked.Value);
        Assert.True(pull.IsSuccess, pull.Error?.Message);
        Assert.Equal(PullOutcome.Updated, pull.Value);
        Assert.True(File.Exists(Path.Combine(local, "a.yaml")));
        var status = (await _git.GetStatusAsync(local)).Value;
        Assert.Equal("origin/main", status.Upstream);
        Assert.Equal(2, status.Ahead);
        Assert.Equal(0, status.Behind);
        Assert.True(Directory.Exists(alice));
    }

    [Fact]
    public async Task Pull_UnrelatedHistories_WithoutPermission_IsExplained()
    {
        InitTwoClones();
        var local = InitRepository("local");
        Write(local, "b.yaml", "name: B\n");
        TestGit.CommitAll(local, "Local start");
        TestGit.Run(local, "remote", "add", "origin", _temp.Combine("remote.git"));
        await _git.TrackRemoteBranchAsync(local, "main");

        var pull = await _git.PullAsync(local);

        Assert.Equal(GitErrors.UnrelatedHistoriesCode, pull.Error?.Code);
    }

    [Fact]
    public async Task TrackRemoteBranch_BranchNotOnTheRemote_ReturnsFalse()
    {
        InitTwoClones();
        var local = InitRepository("local");
        TestGit.Run(local, "remote", "add", "origin", _temp.Combine("remote.git"));
        TestGit.Run(local, "checkout", "--quiet", "-b", "feature");

        var tracked = await _git.TrackRemoteBranchAsync(local, "feature");

        Assert.True(tracked.IsSuccess, tracked.Error?.Message);
        Assert.False(tracked.Value);
        Assert.Null((await _git.GetStatusAsync(local)).Value.Upstream);
    }

    [Fact]
    public async Task TrackRemoteBranch_WithoutRemotes_IsReported()
    {
        var local = InitRepository("local");

        var tracked = await _git.TrackRemoteBranchAsync(local, "main");

        Assert.Equal(GitErrors.NoRemoteCode, tracked.Error?.Code);
    }

    [Fact]
    public async Task Status_OfANewRepository_IsUnborn()
    {
        var repository = InitRepository("repo");

        var status = (await _git.GetStatusAsync(repository)).Value;

        Assert.True(status.IsUnborn);
        Assert.False(status.IsUpstreamGone);
    }

    [Fact]
    public async Task Push_ToAnUpstreamWithAnotherName_PushesThere()
    {
        var (alice, _) = InitTwoClones();
        TestGit.Run(alice, "checkout", "--quiet", "-b", "work", "--track", "origin/main");
        Write(alice, "b.yaml", "name: B\n");
        TestGit.CommitAll(alice, "Add B");

        var push = await _git.PushAsync(alice, setUpstream: false);

        Assert.True(push.IsSuccess, push.Error?.Message);
        Assert.Equal(TestGit.Head(alice), TestGit.Run(_temp.Combine("remote.git"), "rev-parse", "main").Trim());
    }

    [Fact]
    public async Task Fetch_ReportsADeletedUpstream_AndPushCreatesItAgain()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "checkout", "--quiet", "-b", "feature");
        TestGit.Run(alice, "push", "--quiet", "--set-upstream", "origin", "feature");
        TestGit.Run(bob, "push", "--quiet", "origin", "--delete", "feature");

        var fetch = await _git.FetchAsync(alice);
        var gone = (await _git.GetStatusAsync(alice)).Value;
        var push = await _git.PushAsync(alice, setUpstream: false);
        var after = (await _git.GetStatusAsync(alice)).Value;

        Assert.True(fetch.IsSuccess, fetch.Error?.Message);
        Assert.True(gone.IsUpstreamGone);
        Assert.True(push.IsSuccess, push.Error?.Message);
        Assert.False(after.IsUpstreamGone);
        Assert.Equal("origin/feature", after.Upstream);
    }

    [Fact]
    public async Task Fetch_PrunesRemoteBranchesDeletedOnTheRemote()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "push", "--quiet", "origin", "HEAD:refs/heads/feature");
        TestGit.Run(bob, "fetch", "--quiet");
        TestGit.Run(alice, "push", "--quiet", "origin", "--delete", "feature");

        var fetch = await _git.FetchAsync(bob);

        Assert.True(fetch.IsSuccess, fetch.Error?.Message);
        var branches = (await _git.ListBranchesAsync(bob)).Value;
        Assert.DoesNotContain(branches, b => b.IsRemote && b.Name == "origin/feature");
    }

    [Fact]
    public async Task Pull_PrunesRemoteBranchesDeletedOnTheRemote()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "push", "--quiet", "origin", "HEAD:refs/heads/feature");
        TestGit.Run(bob, "fetch", "--quiet");
        TestGit.Run(alice, "push", "--quiet", "origin", "--delete", "feature");

        var pull = await _git.PullAsync(bob);

        Assert.True(pull.IsSuccess, pull.Error?.Message);
        var branches = (await _git.ListBranchesAsync(bob)).Value;
        Assert.DoesNotContain(branches, b => b.IsRemote && b.Name == "origin/feature");
    }

    [Fact]
    public async Task DeleteRemoteBranch_DeletesItOnTheRemote_AndKeepsTheLocalBranch()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "checkout", "--quiet", "-b", "feature");
        TestGit.Run(alice, "push", "--quiet", "--set-upstream", "origin", "feature");
        TestGit.Run(alice, "tag", "feature");
        TestGit.Run(alice, "push", "--quiet", "origin", "refs/tags/feature");
        TestGit.Run(alice, "checkout", "--quiet", "main");
        TestGit.Run(bob, "fetch", "--quiet");
        var remote = (await _git.ListBranchesAsync(alice)).Value.Single(b => b.Name == "origin/feature");

        var deleted = await _git.DeleteRemoteBranchAsync(alice, remote);

        Assert.True(deleted.IsSuccess, deleted.Error?.Message);
        var branches = (await _git.ListBranchesAsync(alice)).Value;
        Assert.DoesNotContain(branches, b => b.Name == "origin/feature");
        Assert.Contains(branches, b => !b.IsRemote && b.Name == "feature");
        Assert.Equal(string.Empty, TestGit.Run(bob, "ls-remote", "--heads", "origin", "feature").Trim());
        Assert.NotEqual(string.Empty, TestGit.Run(bob, "ls-remote", "--tags", "origin", "feature").Trim());
    }

    [Fact]
    public async Task DeleteRemoteBranch_FollowsARenamingFetchRefspec()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "push", "--quiet", "origin", "HEAD:refs/heads/release", "HEAD:refs/heads/stable");
        TestGit.Run(bob, "config", "--add", "remote.origin.fetch", "^refs/heads/stable");
        TestGit.Run(bob, "config", "--add", "remote.origin.fetch", "+refs/heads/release:refs/remotes/origin/stable");
        TestGit.Run(bob, "fetch", "--quiet");
        var stable = (await _git.ListBranchesAsync(bob)).Value.Single(b => b.Name == "origin/stable");

        var deleted = await _git.DeleteRemoteBranchAsync(bob, stable);

        Assert.True(deleted.IsSuccess, deleted.Error?.Message);
        Assert.Equal(string.Empty, TestGit.Run(alice, "ls-remote", "--heads", "origin", "release").Trim());
        Assert.NotEqual(string.Empty, TestGit.Run(alice, "ls-remote", "--heads", "origin", "stable").Trim());
    }

    [Theory]
    [InlineData("+refs/heads/*:refs/remotes/origin/*", "refs/remotes/origin/feature/x", "refs/heads/feature/x")]
    [InlineData("+refs/heads/release:refs/remotes/origin/stable", "refs/remotes/origin/stable", "refs/heads/release")]
    [InlineData("+refs/heads/*:refs/remotes/origin/*\n+refs/heads/release:refs/remotes/origin/stable", "refs/remotes/origin/stable", null)]
    [InlineData("+refs/heads/*:refs/remotes/origin/*\n^refs/heads/secret", "refs/remotes/origin/secret", null)]
    [InlineData("+refs/heads/main:refs/remotes/origin/main", "refs/remotes/origin/feature", null)]
    [InlineData("+refs/tags/*:refs/remotes/origin/*", "refs/remotes/origin/v1", null)]
    [InlineData("+refs/heads/*:refs/remotes/origin/*", "refs/remotes/other/x", null)]
    public void MapTrackingRefToRemoteRef_FollowsTheFetchRefspecs(string refspecs, string trackingRef, string? expected)
    {
        Assert.Equal(expected, GitCliService.MapTrackingRefToRemoteRef(refspecs.Split('\n'), trackingRef));
    }

    [Fact]
    public async Task DeleteRemoteBranch_AlreadyDeletedOnTheRemote_DropsTheStaleBranch()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "push", "--quiet", "origin", "HEAD:refs/heads/feature");
        TestGit.Run(bob, "fetch", "--quiet");
        TestGit.Run(alice, "push", "--quiet", "origin", "--delete", "feature");
        var remote = (await _git.ListBranchesAsync(bob)).Value.Single(b => b.Name == "origin/feature");

        var deleted = await _git.DeleteRemoteBranchAsync(bob, remote);

        Assert.True(deleted.IsSuccess, deleted.Error?.Message);
        Assert.DoesNotContain((await _git.ListBranchesAsync(bob)).Value, b => b.Name == "origin/feature");
    }

    [Fact]
    public async Task Fetch_UpdatesTheCommitsToPull()
    {
        var (alice, bob) = InitTwoClones();
        Write(alice, "a.yaml", "name: From Alice\n");
        TestGit.CommitAll(alice, "Alice");
        TestGit.Run(alice, "push", "--quiet");

        var fetch = await _git.FetchAsync(bob);

        Assert.True(fetch.IsSuccess, fetch.Error?.Message);
        Assert.Equal(1, (await _git.GetStatusAsync(bob)).Value.Behind);
        Assert.Equal("name: A\n", await File.ReadAllTextAsync(Path.Combine(bob, "a.yaml")));
    }

    [Fact]
    public async Task Commit_WhileAnotherProcessHoldsTheIndexLock_IsRetried()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        var lockFile = Path.Combine(repository, ".git", "index.lock");
        await File.WriteAllTextAsync(lockFile, string.Empty);
        _ = Task.Delay(100).ContinueWith(_ => File.Delete(lockFile));

        var result = await _git.CommitAsync(repository, Message("Add A"), null);

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    [Fact]
    public async Task Commit_WhileTheIndexStaysLocked_IsReported()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "index.lock"), string.Empty);

        var result = await _git.CommitAsync(repository, Message("Add A"), null);

        Assert.Equal(GitErrors.RepositoryLockedCode, result.Error?.Code);
        Assert.Contains("index.lock", result.Error!.Message);
    }

    [Fact]
    public async Task Commit_WithoutAnIdentity_AsksForOne()
    {
        var repository = InitRepository("repo");
        // Blank local values override any identity in the machine's global configuration.
        TestGit.Run(repository, "config", "user.name", "");
        TestGit.Run(repository, "config", "user.email", "");
        Write(repository, "a.yaml", "name: A\n");

        var commit = await _git.CommitAsync(repository, Message("Add A"), null);
        var identity = await _git.GetIdentityAsync(repository);

        Assert.Equal(GitErrors.IdentityUnknownCode, commit.Error?.Code);
        Assert.False(identity.Value.IsComplete);
    }

    [Fact]
    public async Task SetIdentity_ForTheRepository_IsUsedByCommits()
    {
        var repository = InitRepository("repo");
        Assert.True(GitIdentity.TryCreate("Ada Lovelace", "ada@example.com", out var identity));

        var set = await _git.SetIdentityAsync(repository, identity, global: false);
        var read = await _git.GetIdentityAsync(repository);
        Write(repository, "a.yaml", "name: A\n");
        await _git.CommitAsync(repository, Message("Add A"), null);

        Assert.True(set.IsSuccess, set.Error?.Message);
        Assert.Equal(new GitIdentitySettings("Ada Lovelace", "ada@example.com"), read.Value);
        Assert.Equal("Ada Lovelace <ada@example.com>", TestGit.Run(repository, "log", "-1", "--format=%an <%ae>").Trim());
    }

    private async Task<string> ConflictedMergeAsync()
    {
        var (alice, bob) = InitTwoClones();
        Write(alice, "d.yaml", "name: D\n");
        TestGit.CommitAll(alice, "Add D");
        TestGit.Run(alice, "push", "--quiet");
        TestGit.Run(bob, "pull", "--quiet", "--no-rebase");

        Write(alice, "a.yaml", "name: From Alice\n");
        File.Delete(Path.Combine(alice, "d.yaml"));
        TestGit.CommitAll(alice, "Alice");
        TestGit.Run(alice, "push", "--quiet");
        Write(bob, "a.yaml", "name: From Bob\n");
        Write(bob, "d.yaml", "name: Changed by Bob\n");
        TestGit.CommitAll(bob, "Bob");

        var pull = await _git.PullAsync(bob);
        Assert.Equal(PullOutcome.Conflicted, pull.Value);
        return bob;
    }

    [Fact]
    public async Task Branches_AreCreatedListedSwitchedAndDeleted()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");

        Assert.True(BranchName.TryCreate("feature/login", out var feature, out _));
        var created = await _git.CreateBranchAsync(repository, feature, switchTo: false);
        Assert.True(created.IsSuccess, created.Error?.Message);
        var branches = await _git.ListBranchesAsync(repository);
        Assert.True(branches.IsSuccess, branches.Error?.Message);
        Assert.Equal(["feature/login", "main"], branches.Value.Select(b => b.Name));
        Assert.True(branches.Value.Single(b => b.Name == "main").IsCurrent);
        Assert.Equal("Add A", branches.Value[0].Subject);
        Assert.Equal(TestGit.Head(repository), branches.Value[0].CommitId);
        Assert.NotNull(branches.Value[0].CommittedAt);

        var switched = await _git.SwitchBranchAsync(repository, "feature/login");
        Assert.True(switched.IsSuccess, switched.Error?.Message);
        Assert.Equal("feature/login", (await _git.GetStatusAsync(repository)).Value.Branch);

        Write(repository, "b.yaml", "name: B\n");
        TestGit.CommitAll(repository, "Add B");
        Assert.True((await _git.SwitchBranchAsync(repository, "main")).IsSuccess);
        Assert.False(File.Exists(Path.Combine(repository, "b.yaml")));

        var unmerged = await _git.DeleteBranchAsync(repository, "feature/login", force: false);
        Assert.Equal(GitErrors.BranchNotMergedCode, unmerged.Error?.Code);
        var forced = await _git.DeleteBranchAsync(repository, "feature/login", force: true);
        Assert.True(forced.IsSuccess, forced.Error?.Message);
        Assert.Equal(["main"], (await _git.ListBranchesAsync(repository)).Value.Select(b => b.Name));
    }

    [Fact]
    public async Task CreateBranch_WithSwitch_KeepsUncommittedChanges()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");
        Write(repository, "a.yaml", "name: A2\n");

        Assert.True(BranchName.TryCreate("wip", out var wip, out _));
        var created = await _git.CreateBranchAsync(repository, wip, switchTo: true);

        Assert.True(created.IsSuccess, created.Error?.Message);
        var status = (await _git.GetStatusAsync(repository)).Value;
        Assert.Equal("wip", status.Branch);
        Assert.Null(status.Upstream);
        Assert.Equal("a.yaml", Assert.Single(status.Changes).Path);
        Assert.Equal(GitErrors.BranchExistsCode, (await _git.CreateBranchAsync(repository, wip, switchTo: true)).Error?.Code);
    }

    [Fact]
    public async Task SwitchBranch_ThatWouldOverwriteChanges_IsRefusedAndNamesTheFiles()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");
        TestGit.Run(repository, "switch", "--quiet", "-c", "other");
        Write(repository, "a.yaml", "name: Other\n");
        TestGit.CommitAll(repository, "Change A");
        TestGit.Run(repository, "switch", "--quiet", "main");
        Write(repository, "a.yaml", "name: Mine\n");

        var result = await _git.SwitchBranchAsync(repository, "other");

        Assert.Equal(GitErrors.UncommittedChangesCode, result.Error?.Code);
        Assert.Contains("a.yaml", result.Error!.Message);
        Assert.Equal("name: Mine\n", await File.ReadAllTextAsync(Path.Combine(repository, "a.yaml")));
    }

    [Fact]
    public async Task RemoteBranches_AreListedAndCheckedOutAsTrackingBranches()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "switch", "--quiet", "-c", "feature/x");
        Write(alice, "x.yaml", "name: X\n");
        TestGit.CommitAll(alice, "Add X");
        TestGit.Run(alice, "push", "--quiet", "origin", "feature/x");
        TestGit.Run(bob, "fetch", "--quiet");

        var branches = (await _git.ListBranchesAsync(bob)).Value;
        Assert.Equal(["main", "origin/feature/x", "origin/main"], branches.Select(b => b.Name));
        var remote = branches.Single(b => b.Name == "origin/feature/x");
        Assert.Equal("origin", remote.Remote);
        Assert.Equal("origin/main", branches.Single(b => b.Name == "main").Upstream);

        Assert.True(BranchName.TryCreate(remote.LocalName, out var local, out _));
        var checkedOut = await _git.CheckoutRemoteBranchAsync(bob, remote.Name, local);

        Assert.True(checkedOut.IsSuccess, checkedOut.Error?.Message);
        var status = (await _git.GetStatusAsync(bob)).Value;
        Assert.Equal("feature/x", status.Branch);
        Assert.Equal("origin/feature/x", status.Upstream);
        Assert.True(File.Exists(Path.Combine(bob, "x.yaml")));
    }

    [Fact]
    public async Task MergeBranch_FastForwardsThenMergesWithGitsMessage()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");
        TestGit.Run(repository, "switch", "--quiet", "-c", "feature");
        Write(repository, "b.yaml", "name: B\n");
        TestGit.CommitAll(repository, "Add B");
        TestGit.Run(repository, "switch", "--quiet", "main");

        var fastForward = await _git.MergeBranchAsync(repository, LocalBranch("feature"));

        Assert.True(fastForward.IsSuccess, fastForward.Error?.Message);
        Assert.Equal(MergeOutcome.Merged, fastForward.Value.Outcome);
        Assert.True(File.Exists(Path.Combine(repository, "b.yaml")));
        Assert.Equal(MergeOutcome.UpToDate, (await _git.MergeBranchAsync(repository, LocalBranch("feature"))).Value.Outcome);

        TestGit.Run(repository, "switch", "--quiet", "feature");
        Write(repository, "c.yaml", "name: C\n");
        TestGit.CommitAll(repository, "Add C");
        TestGit.Run(repository, "switch", "--quiet", "main");
        Write(repository, "d.yaml", "name: D\n");
        TestGit.CommitAll(repository, "Add D");

        var merged = await _git.MergeBranchAsync(repository, LocalBranch("feature"));

        Assert.Equal(MergeOutcome.Merged, merged.Value.Outcome);
        Assert.Equal("Merge branch 'feature'", TestGit.Run(repository, "log", "-1", "--format=%s").Trim());
        Assert.False((await _git.GetStatusAsync(repository)).Value.HasChanges);
    }

    [Fact]
    public async Task MergeBranch_ShadowedByATag_MergesTheBranch()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");
        TestGit.Run(repository, "tag", "feature");
        TestGit.Run(repository, "switch", "--quiet", "-c", "feature");
        Write(repository, "b.yaml", "name: B\n");
        TestGit.CommitAll(repository, "Add B");
        TestGit.Run(repository, "switch", "--quiet", "main");

        var merged = await _git.MergeBranchAsync(repository, LocalBranch("feature"));

        Assert.Equal(MergeOutcome.Merged, merged.Value.Outcome);
        Assert.True(File.Exists(Path.Combine(repository, "b.yaml")));
    }

    [Fact]
    public async Task MergeBranch_RemoteBranchWithConflicts_LeavesTheConflictForTheUser()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "switch", "--quiet", "-c", "feature");
        Write(alice, "a.yaml", "name: From Alice\n");
        TestGit.CommitAll(alice, "Alice");
        TestGit.Run(alice, "push", "--quiet", "origin", "feature");
        TestGit.Run(bob, "fetch", "--quiet");
        Write(bob, "a.yaml", "name: From Bob\n");
        TestGit.CommitAll(bob, "Bob");

        var merge = await _git.MergeBranchAsync(bob, RemoteBranch("origin/feature"));

        Assert.True(merge.IsSuccess, merge.Error?.Message);
        Assert.Equal(MergeOutcome.Conflicted, merge.Value.Outcome);
        Assert.Empty(merge.Value.ConflictsOutsideWorkspace);
        var status = (await _git.GetStatusAsync(bob)).Value;
        Assert.True(status.IsMerging);
        Assert.StartsWith("Merge remote-tracking branch 'origin/feature'", status.MergeMessage);
        Assert.Equal(new[] { new GitChange("a.yaml", GitFileStatus.Conflicted) }, status.Changes);
    }

    [Fact]
    public async Task MergeBranch_WithUnrelatedHistory_IsExplained()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");
        TestGit.Run(repository, "switch", "--quiet", "--orphan", "other");
        Write(repository, "b.yaml", "name: B\n");
        TestGit.CommitAll(repository, "Add B");
        TestGit.Run(repository, "switch", "--quiet", "main");

        var merge = await _git.MergeBranchAsync(repository, LocalBranch("other"));

        Assert.Equal(GitErrors.UnrelatedHistoriesCode, merge.Error?.Code);
        Assert.Contains("'other'", merge.Error!.Message);
        Assert.False((await _git.GetStatusAsync(repository)).Value.IsMerging);
    }

    [Fact]
    public async Task MergeBranch_ShadowedByAGitDirectoryRef_MergesTheBranch()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");
        // .git/ORIG_HEAD (left by a reset or merge) wins over a branch of that name.
        TestGit.Run(repository, "update-ref", "ORIG_HEAD", "HEAD");
        TestGit.Run(repository, "switch", "--quiet", "-c", "ORIG_HEAD");
        Write(repository, "b.yaml", "name: B\n");
        TestGit.CommitAll(repository, "Add B");
        TestGit.Run(repository, "switch", "--quiet", "main");

        var merged = await _git.MergeBranchAsync(repository, LocalBranch("ORIG_HEAD"));

        Assert.Equal(MergeOutcome.Merged, merged.Value.Outcome);
        Assert.True(File.Exists(Path.Combine(repository, "b.yaml")));
    }

    [Fact]
    public async Task MergeBranch_RemoteBranchWithALocalNamesake_MergesTheRemoteOne()
    {
        var (alice, bob) = InitTwoClones();
        TestGit.Run(alice, "switch", "--quiet", "-c", "topic");
        Write(alice, "remote.yaml", "name: Remote\n");
        TestGit.CommitAll(alice, "Remote topic");
        TestGit.Run(alice, "push", "--quiet", "origin", "topic");
        TestGit.Run(bob, "fetch", "--quiet");
        TestGit.Run(bob, "switch", "--quiet", "-c", "origin/topic");
        Write(bob, "local.yaml", "name: Local\n");
        TestGit.CommitAll(bob, "Local branch named like the remote one");
        TestGit.Run(bob, "switch", "--quiet", "main");

        var merged = await _git.MergeBranchAsync(bob, RemoteBranch("origin/topic"));

        Assert.Equal(MergeOutcome.Merged, merged.Value.Outcome);
        Assert.True(File.Exists(Path.Combine(bob, "remote.yaml")));
        Assert.False(File.Exists(Path.Combine(bob, "local.yaml")));
    }

    [Fact]
    public async Task MergeBranch_WithMergeOptionsNoCommit_StillCommitsACleanMerge()
    {
        var repository = InitRepository("repo");
        Write(repository, "a.yaml", "name: A\n");
        TestGit.CommitAll(repository, "Add A");
        TestGit.Run(repository, "switch", "--quiet", "-c", "feature");
        Write(repository, "b.yaml", "name: B\n");
        TestGit.CommitAll(repository, "Add B");
        TestGit.Run(repository, "switch", "--quiet", "main");
        Write(repository, "c.yaml", "name: C\n");
        TestGit.CommitAll(repository, "Add C");
        TestGit.Run(repository, "config", "branch.main.mergeOptions", "--no-commit --no-ff");

        var merged = await _git.MergeBranchAsync(repository, LocalBranch("feature"));

        Assert.Equal(MergeOutcome.Merged, merged.Value.Outcome);
        Assert.False((await _git.GetStatusAsync(repository)).Value.IsMerging);
        Assert.Equal("Merge branch 'feature'", TestGit.Run(repository, "log", "-1", "--format=%s").Trim());
    }

    [Fact]
    public async Task MergeBranch_WithChangesOutsideTheWorkspaceFolder_IsRefused()
    {
        var repository = InitRepository("repo");
        Write(repository, "api/a.yaml", "name: A\n");
        Write(repository, "docs/notes.md", "notes\n");
        TestGit.CommitAll(repository, "Add files");
        TestGit.Run(repository, "branch", "feature");
        Write(repository, "docs/notes.md", "edited\n");
        Write(repository, "api/.dynpost/state.json", "{}\n");
        var workspace = Path.Combine(repository, "api");

        var merge = await _git.MergeBranchAsync(workspace, LocalBranch("feature"));

        Assert.Equal(GitErrors.UncommittedChangesCode, merge.Error?.Code);
        Assert.Contains("docs/notes.md", merge.Error!.Message);
        Assert.DoesNotContain(".dynpost", merge.Error.Message);
    }

    [Fact]
    public async Task MergeBranch_ConflictsOutsideTheWorkspaceFolder_AreReported()
    {
        var repository = InitRepository("repo");
        Write(repository, "api/a.yaml", "name: A\n");
        Write(repository, "docs/notes.md", "notes\n");
        TestGit.CommitAll(repository, "Add files");
        TestGit.Run(repository, "switch", "--quiet", "-c", "feature");
        Write(repository, "docs/notes.md", "from feature\n");
        TestGit.CommitAll(repository, "Feature notes");
        TestGit.Run(repository, "switch", "--quiet", "main");
        Write(repository, "docs/notes.md", "from main\n");
        TestGit.CommitAll(repository, "Main notes");

        var merge = await _git.MergeBranchAsync(Path.Combine(repository, "api"), LocalBranch("feature"));

        Assert.True(merge.IsSuccess, merge.Error?.Message);
        Assert.Equal(MergeOutcome.Conflicted, merge.Value.Outcome);
        Assert.Equal(["docs/notes.md"], merge.Value.ConflictsOutsideWorkspace);
    }

    [Fact]
    public void ParsePorcelainPaths_SkipsTheOriginalPathOfRenames()
    {
        var paths = GitCliService.ParsePorcelainPaths(" M a.yaml\0R  new.yaml\0old.yaml\0M  b.yaml\0");

        Assert.Equal(["a.yaml", "new.yaml", "b.yaml"], paths);
    }

    private static GitBranch LocalBranch(string name) => new(name, null, false, null, string.Empty, null, string.Empty);

    private static GitBranch RemoteBranch(string name) =>
        new(name, name[..name.IndexOf('/')], false, null, string.Empty, null, string.Empty);

    [Fact]
    public void ParseBranches_AssignsRemoteBranchesToTheLongestMatchingRemote()
    {
        var output = string.Join('\n',
            "refs/heads/main\0abc\0origin/main\0*\02026-01-02T03:04:05+00:00\0\0Initial",
            "refs/remotes/origin/HEAD\0abc\0\0 \02026-01-02T03:04:05+00:00\0refs/remotes/origin/main\0Initial",
            "refs/remotes/team/eu/feature\0def\0\0 \0\0\0Work");

        var branches = GitCliService.ParseBranches(output, ["origin", "team", "team/eu"]);

        Assert.Equal(["main", "team/eu/feature"], branches.Select(b => b.Name));
        Assert.True(branches[0].IsCurrent);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), branches[0].CommittedAt);
        Assert.Equal("team/eu", branches[1].Remote);
        Assert.Equal("feature", branches[1].LocalName);
        Assert.Null(branches[1].CommittedAt);
    }

    private string InitRepository(string name)
    {
        var path = _temp.Combine(name);
        Directory.CreateDirectory(path);
        TestGit.Run(path, "init", "--quiet", "--initial-branch=main");
        TestGit.Configure(path);
        return path;
    }

    private string InitBareRemote()
    {
        var path = _temp.Combine("remote.git");
        Directory.CreateDirectory(path);
        TestGit.Run(path, "init", "--quiet", "--bare", "--initial-branch=main");
        return path;
    }

    /// <summary>A remote with one commit on <c>main</c>, cloned twice.</summary>
    private (string Alice, string Bob) InitTwoClones()
    {
        var remote = InitBareRemote();
        var seed = InitRepository("seed");
        Write(seed, "a.yaml", "name: A\n");
        TestGit.CommitAll(seed, "Add A");
        TestGit.Run(seed, "push", "--quiet", remote, "main");

        string Clone(string name)
        {
            // Set before checkout, so a global core.autocrlf=true (Windows runners) can't rewrite
            // line endings and make the clone look modified.
            TestGit.Run(_temp.Path, "clone", "--quiet", "--config", "core.autocrlf=false", remote, name);
            var path = _temp.Combine(name);
            TestGit.Configure(path, name);
            return path;
        }

        return (Clone("alice"), Clone("bob"));
    }

    private static void Write(string folder, string relativePath, string content)
    {
        var path = Path.Combine(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static bool TryCreateSymbolicLink(string path, string target)
    {
        try
        {
            if (Directory.Exists(target))
            {
                Directory.CreateSymbolicLink(path, target);
            }
            else
            {
                File.CreateSymbolicLink(path, target);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static RemoteName Name(string text) =>
        RemoteName.TryCreate(text, out var name, out var error) ? name : throw new ArgumentException(error);

    private static RemoteUrl Url(string text) =>
        RemoteUrl.TryCreate(text, out var url, out var error) ? url : throw new ArgumentException(error);

    private static CommitMessage Message(string text) =>
        CommitMessage.TryCreate(text, out var message) ? message : throw new ArgumentException(text);

    private static string CommittedFiles(string repository) =>
        TestGit.Run(repository, "show", "--name-only", "--format=", "HEAD").ReplaceLineEndings("\n").TrimStart('\n');
}
