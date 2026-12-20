using Dynpost.Application.Common;
using Dynpost.Application.Sharing;
using Dynpost.Application.Folders;
using Dynpost.Application.Requests;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Requests;
using Dynpost.Domain.Workspaces;
using NSubstitute;

namespace Dynpost.Application.Tests;

public class DuplicateUseCaseTests
{
    private const string Root = "/work/my-api";

    private readonly IWorkspaceRepository _repository = Substitute.For<IWorkspaceRepository>();
    private readonly ILocalOnlyFiles _localFiles = Substitute.For<ILocalOnlyFiles>();
    private readonly CurrentWorkspace _current = new();

    public DuplicateUseCaseTests()
    {
        _current.Open(Root);
        _repository.WriteRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<HttpRequestDefinition>(), Arg.Any<CancellationToken>())
            .Returns(Result<bool>.Success(true));
        _repository.CreateFolder(Root, Arg.Any<WorkspacePath>()).Returns(Unit.Value);
        _repository.CopyFile(Root, Arg.Any<WorkspacePath>(), Arg.Any<WorkspacePath>()).Returns(Unit.Value);
        _repository.DeleteFolder(Root, Arg.Any<WorkspacePath>()).Returns(Unit.Value);
    }

    [Fact]
    public async Task DuplicateRequest_WritesACopyNamedAfterTheOriginal()
    {
        var path = P("requests/users/get-user.yaml");
        _repository.FileExists(Root, path).Returns(true);
        _repository.ReadRequestAsync(Root, path, Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get user", RequestMethod.Get, "/users/1"));

        var result = await new DuplicateRequest(_repository, _localFiles, _current).ExecuteAsync("requests/users/get-user.yaml");

        Assert.Equal("requests/users/get-user-copy.yaml", result.Value.Path);
        Assert.Equal("Get user copy", result.Value.Request.Name);
        await _repository.Received(1).WriteRequestAsync(
            Root,
            P("requests/users/get-user-copy.yaml"),
            Arg.Is<HttpRequestDefinition>(r => r.Name == "Get user copy" && r.Url == "/users/1"),
            Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().WriteRequestAsync(Root, path, Arg.Any<HttpRequestDefinition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DuplicateRequest_FollowsTheFileNameCollisionRules()
    {
        var path = P("requests/get-user.yaml");
        _repository.FileExists(Root, path).Returns(true);
        _repository.FileExists(Root, P("requests/get-user-copy.yaml")).Returns(true);
        _repository.ReadRequestAsync(Root, path, Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get user", RequestMethod.Get, "/users/1"));

        var result = await new DuplicateRequest(_repository, _localFiles, _current).ExecuteAsync("requests/get-user.yaml");

        Assert.Equal("requests/get-user-copy-2.yaml", result.Value.Path);
    }

    [Fact]
    public async Task DuplicateRequest_ConcurrentCopiesGetTheirOwnFiles()
    {
        var path = P("requests/get-user.yaml");
        var written = new System.Collections.Concurrent.ConcurrentDictionary<WorkspacePath, byte>();
        _repository.FileExists(Root, Arg.Any<WorkspacePath>()).Returns(call =>
        {
            var candidate = call.ArgAt<WorkspacePath>(1);
            return candidate == path || written.ContainsKey(candidate);
        });
        _repository.ReadRequestAsync(Root, path, Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get user", RequestMethod.Get, "/users/1"));
        _repository.WriteRequestAsync(Root, Arg.Any<WorkspacePath>(), Arg.Any<HttpRequestDefinition>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await Task.Delay(20);
                written.TryAdd(call.ArgAt<WorkspacePath>(1), 0);
                return Result<bool>.Success(true);
            });

        var results = await Task.WhenAll(
            new DuplicateRequest(_repository, _localFiles, _current).ExecuteAsync("requests/get-user.yaml"),
            new DuplicateRequest(_repository, _localFiles, _current).ExecuteAsync("requests/get-user.yaml"));

        Assert.Equal(["requests/get-user-copy-2.yaml", "requests/get-user-copy.yaml"], results.Select(r => r.Value.Path).Order());
    }

    [Fact]
    public async Task DuplicateRequest_ReportsUnreadableFiles()
    {
        var path = P("requests/broken.yaml");
        _repository.FileExists(Root, path).Returns(true);
        _repository.ReadRequestAsync(Root, path, Arg.Any<CancellationToken>())
            .Returns(Result<HttpRequestDefinition>.Failure(ErrorCodes.InvalidFile, "Bad YAML."));

        var result = await new DuplicateRequest(_repository, _localFiles, _current).ExecuteAsync("requests/broken.yaml");

        Assert.Equal(ErrorCodes.InvalidFile, result.Error?.Code);
        await _repository.DidNotReceiveWithAnyArgs().WriteRequestAsync(default!, default!, default!, default);
    }

    [Theory]
    [InlineData("dynpost.yaml", ErrorCodes.InvalidPath)]
    [InlineData("environments/dev.yaml", ErrorCodes.InvalidPath)]
    [InlineData("requests/missing.yaml", ErrorCodes.NotFound)]
    public async Task DuplicateRequest_RejectsInvalidPaths(string path, string code)
    {
        var result = await new DuplicateRequest(_repository, _localFiles, _current).ExecuteAsync(path);

        Assert.Equal(code, result.Error?.Code);
    }

    [Fact]
    public void DuplicateFolder_CopiesEverythingIntoANewFolder()
    {
        _repository.DirectoryExists(Root, P("requests/api/users")).Returns(true);
        _repository.ReadFolderContents(Root, P("requests/api/users")).Returns(new FolderContents(
            [P("requests/api/users/get-user.yaml"), P("requests/api/users/admin/list.yaml"), P("requests/api/users/notes.md")],
            [P("requests/api/users/admin"), P("requests/api/users/admin/deep")],
            []));

        var result = new DuplicateFolder(_repository, _localFiles, _current).Execute("requests/api/users");

        Assert.Equal("requests/api/users copy", result.Value.Path);
        Received.InOrder(() =>
        {
            _repository.CreateFolder(Root, P("requests/api/users copy"));
            _repository.CreateFolder(Root, P("requests/api/users copy/admin"));
            _repository.CreateFolder(Root, P("requests/api/users copy/admin/deep"));
        });
        _repository.Received(1).CopyFile(Root, P("requests/api/users/get-user.yaml"), P("requests/api/users copy/get-user.yaml"));
        _repository.Received(1).CopyFile(Root, P("requests/api/users/admin/list.yaml"), P("requests/api/users copy/admin/list.yaml"));
        _repository.Received(1).CopyFile(Root, P("requests/api/users/notes.md"), P("requests/api/users copy/notes.md"));
        _repository.Received(3).CopyFile(Root, Arg.Any<WorkspacePath>(), Arg.Any<WorkspacePath>());
        _repository.DidNotReceiveWithAnyArgs().MoveFolder(default!, default!, default!);
    }

    [Theory]
    [InlineData("requests/users/link", null)]
    [InlineData(null, "requests/admin/a:b.txt")]
    public void DuplicateFolder_RefusesFoldersItCannotCopyCompletely(string? link, string? unsupported)
    {
        _repository.DirectoryExists(Root, P("requests/users")).Returns(true);
        _repository.ReadFolderContents(Root, P("requests/users")).Returns(new FolderContents(
            [P("requests/users/a.yaml")],
            [],
            link is null ? [] : [P(link)],
            unsupported is null ? [] : [unsupported]));

        var result = new DuplicateFolder(_repository, _localFiles, _current).Execute("requests/users");

        Assert.Equal(ErrorCodes.InvalidPath, result.Error?.Code);
        Assert.Contains(link ?? "requests/users/" + unsupported, result.Error!.Message);
        _repository.DidNotReceiveWithAnyArgs().CreateFolder(default!, default!);
        _repository.DidNotReceiveWithAnyArgs().CopyFile(default!, default!, default!);
    }

    [Fact]
    public void DuplicateFolder_NumbersTheCopyWhenTheNameIsTaken()
    {
        _repository.DirectoryExists(Root, P("requests/users")).Returns(true);
        _repository.EntryExists(Root, P("requests/users copy")).Returns(true);
        _repository.ReadFolderContents(Root, P("requests/users")).Returns(new FolderContents([], [], []));

        var result = new DuplicateFolder(_repository, _localFiles, _current).Execute("requests/users");

        Assert.Equal("requests/users copy 2", result.Value.Path);
        _repository.Received(1).CreateFolder(Root, P("requests/users copy 2"));
    }

    [Fact]
    public void DuplicateFolder_RemovesAPartialCopyWhenCopyingFails()
    {
        _repository.DirectoryExists(Root, P("requests/users")).Returns(true);
        _repository.ReadFolderContents(Root, P("requests/users")).Returns(new FolderContents([P("requests/users/a.yaml")], [], []));
        _repository.CopyFile(Root, P("requests/users/a.yaml"), P("requests/users copy/a.yaml"))
            .Returns(Result<Unit>.Failure(ErrorCodes.Io, "Disk full."));

        var result = new DuplicateFolder(_repository, _localFiles, _current).Execute("requests/users");

        Assert.Equal(ErrorCodes.Io, result.Error?.Code);
        _repository.Received(1).DeleteFolder(Root, P("requests/users copy"));
        _repository.DidNotReceive().DeleteFolder(Root, P("requests/users"));
    }

    [Theory]
    [InlineData("", ErrorCodes.InvalidPath)]
    [InlineData("requests", ErrorCodes.InvalidPath)]
    [InlineData("environments", ErrorCodes.InvalidPath)]
    [InlineData("requests/missing", ErrorCodes.NotFound)]
    public void DuplicateFolder_RejectsInvalidPaths(string path, string code)
    {
        var result = new DuplicateFolder(_repository, _localFiles, _current).Execute(path);

        Assert.Equal(code, result.Error?.Code);
        _repository.DidNotReceiveWithAnyArgs().CreateFolder(default!, default!);
    }

    private static WorkspacePath P(string value) => WorkspacePath.Parse(value);

    [Fact]
    public async Task DuplicateRequest_TheCopyOfALocalOnlyRequestIsLocalOnly()
    {
        var path = P("requests/users/get-user.yaml");
        _repository.FileExists(Root, path).Returns(true);
        _repository.ReadRequestAsync(Root, path, Arg.Any<CancellationToken>())
            .Returns(new HttpRequestDefinition("Get user", RequestMethod.Get, "/users/1"));
        _localFiles.Copy(Root, Arg.Any<WorkspacePath>(), Arg.Any<WorkspacePath>()).Returns(Unit.Value);

        await new DuplicateRequest(_repository, _localFiles, _current).ExecuteAsync("requests/users/get-user.yaml");

        _localFiles.Received(1).Copy(Root, path, P("requests/users/get-user-copy.yaml"));
    }

    [Fact]
    public void DuplicateFolder_CopiesOfLocalOnlyRequestsAreLocalOnly()
    {
        _repository.DirectoryExists(Root, P("requests/users")).Returns(true);
        _repository.ReadFolderContents(Root, P("requests/users")).Returns(new FolderContents([], [], []));
        _localFiles.Copy(Root, Arg.Any<WorkspacePath>(), Arg.Any<WorkspacePath>()).Returns(Unit.Value);

        new DuplicateFolder(_repository, _localFiles, _current).Execute("requests/users");

        _localFiles.Received(1).Copy(Root, P("requests/users"), P("requests/users copy"));
    }
}
