using Dynpost.Application.Common;
using Dynpost.Application.Git;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Git;
using NSubstitute;
using static Dynpost.Application.Tests.Git.GitTestData;

namespace Dynpost.Application.Tests.Git;

public class StagingUseCasesTests
{
    private readonly IGitService _git = Substitute.For<IGitService>();

    private static readonly GitChange Unstaged = new("a.yaml", GitFileStatus.Modified);
    private static readonly GitChange Staged = new("b.yaml", GitFileStatus.Modified, Index: GitIndexState.Staged);
    private static readonly GitChange Partly = new("c.yaml", GitFileStatus.Modified, Index: GitIndexState.PartlyStaged);
    private static readonly GitChange Renamed = new("new.yaml", GitFileStatus.Renamed, "old.yaml", GitIndexState.Staged);
    private static readonly GitChange Conflicted = new("d.yaml", GitFileStatus.Conflicted);

    public StagingUseCasesTests()
    {
        _git.StageAsync(default!, default!, default).ReturnsForAnyArgs(Ok(Unit.Value));
        _git.UnstageAsync(default!, default!, default).ReturnsForAnyArgs(Ok(Unit.Value));
    }

    private void Changes(params GitChange[] changes) =>
        _git.GetStatusAsync(WorkspacePath, Arg.Any<CancellationToken>()).Returns(Ok(Status(changes: changes)));

    private static IReadOnlyList<string> Paths(params string[] paths) =>
        Arg.Is<IReadOnlyList<string>>(p => p.SequenceEqual(paths));

    [Fact]
    public async Task Stage_WithoutPaths_StagesEveryChangeNotFullyStaged()
    {
        Changes(Unstaged, Staged, Partly, Conflicted);

        var result = await new StageChanges(_git, OpenedWorkspace()).ExecuteAsync(null);

        Assert.True(result.IsSuccess, result.Error?.Message);
        _ = _git.Received(1).StageAsync(WorkspacePath, Paths("a.yaml", "c.yaml"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Stage_GivenPaths_StagesThem()
    {
        Changes(Unstaged, Partly);

        var result = await new StageChanges(_git, OpenedWorkspace()).ExecuteAsync(["c.yaml"]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        _ = _git.Received(1).StageAsync(WorkspacePath, Paths("c.yaml"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Stage_OfAFileWithoutChanges_IsRefused()
    {
        Changes(Unstaged);

        var result = await new StageChanges(_git, OpenedWorkspace()).ExecuteAsync(["elsewhere.yaml"]);

        Assert.Equal(GitErrors.PathsNotChangedCode, result.Error?.Code);
        _ = _git.DidNotReceiveWithAnyArgs().StageAsync(default!, default!, default);
    }

    [Fact]
    public async Task Stage_OfAConflictedFile_IsRefused()
    {
        Changes(Conflicted);

        var result = await new StageChanges(_git, OpenedWorkspace()).ExecuteAsync(["d.yaml"]);

        Assert.Equal(GitErrors.UnresolvedConflictsCode, result.Error?.Code);
    }

    [Fact]
    public async Task Stage_WhenEverythingIsStaged_HasNothingToDo()
    {
        Changes(Staged);

        var result = await new StageChanges(_git, OpenedWorkspace()).ExecuteAsync(null);

        Assert.Equal(GitErrors.NothingToStageCode, result.Error?.Code);
    }

    [Fact]
    public async Task Staging_DuringAMerge_IsRefused()
    {
        _git.GetStatusAsync(WorkspacePath, Arg.Any<CancellationToken>())
            .Returns(Ok(Status(merging: true, changes: [Unstaged])));

        var result = await new StageChanges(_git, OpenedWorkspace()).ExecuteAsync(["a.yaml"]);

        Assert.Equal(GitErrors.StagingDuringMergeCode, result.Error?.Code);
    }

    [Fact]
    public async Task Staging_WithoutAWorkspace_IsReported()
    {
        var result = await new StageChanges(_git, new CurrentWorkspace()).ExecuteAsync(null);

        Assert.Equal(ErrorCodes.NoWorkspace, result.Error?.Code);
    }

    [Fact]
    public async Task Unstage_WithoutPaths_UnstagesEveryStagedChange_WithARenamesOriginal()
    {
        Changes(Unstaged, Staged, Partly, Renamed);

        var result = await new UnstageChanges(_git, OpenedWorkspace()).ExecuteAsync([]);

        Assert.True(result.IsSuccess, result.Error?.Message);
        _ = _git.Received(1).UnstageAsync(
            WorkspacePath,
            Paths("b.yaml", "c.yaml", "new.yaml", "old.yaml"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Unstage_OfAFileThatIsNotStaged_HasNothingToDo()
    {
        Changes(Unstaged);

        var result = await new UnstageChanges(_git, OpenedWorkspace()).ExecuteAsync(["a.yaml"]);

        Assert.Equal(GitErrors.NothingToStageCode, result.Error?.Code);
    }

    [Fact]
    public async Task GitFailure_IsReturned()
    {
        Changes(Unstaged);
        _git.StageAsync(default!, default!, default)
            .ReturnsForAnyArgs(Result<Unit>.Failure(GitErrors.CommandFailed("add", "locked")));

        var result = await new StageChanges(_git, OpenedWorkspace()).ExecuteAsync(null);

        Assert.Equal(GitErrors.CommandFailedCode, result.Error?.Code);
    }
}
