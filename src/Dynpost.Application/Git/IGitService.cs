using Dynpost.Application.Common;
using Dynpost.Domain.Git;

namespace Dynpost.Application.Git;

/// <summary>
/// Git operations on the repository that contains a workspace folder. Implementations use the
/// user's own git configuration and credentials, never force-push or rewrite history, and never
/// resolve conflicts. Paths are relative to the workspace folder and use <c>/</c> separators.
/// Files under the workspace's <c>.dynpost/</c> folder are never reported or committed.
/// </summary>
public interface IGitService
{
    /// <summary>Reads the branch, upstream tracking and changed files of the workspace.</summary>
    Task<Result<GitStatus>> GetStatusAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new repository in the workspace folder (<c>git init</c>) and makes sure its
    /// <c>.gitignore</c> ignores <c>.dynpost/</c>. Fails if the folder is already inside a repository.
    /// </summary>
    Task<Result<Unit>> InitAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clones the repository at <paramref name="url"/> into <paramref name="destination"/>, a folder
    /// that must not exist yet or be empty; its parent folder must exist. Fails with
    /// <see cref="GitErrors.CloneDestinationExistsCode"/> when the destination is not empty.
    /// </summary>
    /// <param name="credentials">
    /// Credentials the user entered for the remote's host, used for this command only and offered
    /// to their credential helpers once it succeeds; null uses their git setup as is. The same holds
    /// for the other commands that contact a remote (pull, push, fetch, tracking a remote branch and
    /// deleting a branch on the remote).
    /// </param>
    Task<Result<Unit>> CloneAsync(
        RemoteUrl url,
        string destination,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stages and commits changes inside the workspace: the given <paramref name="paths"/>, or every
    /// change when <paramref name="paths"/> is <c>null</c>. Returns the new commit id.
    /// </summary>
    Task<Result<string>> CommitAsync(
        string workspacePath,
        CommitMessage message,
        IReadOnlyList<string>? paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Commits what is staged in the index for files inside the workspace, and nothing else: changes
    /// that are only in the working tree, and anything staged outside the workspace folder, stay as
    /// they are. Returns the new commit id.
    /// </summary>
    Task<Result<string>> CommitIndexAsync(
        string workspacePath,
        CommitMessage message,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stages the changes of the given workspace files in the index (<c>git add --all</c>): their
    /// current content, a new file, or a deletion.
    /// </summary>
    Task<Result<Unit>> StageAsync(
        string workspacePath,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the given workspace files out of the index, back to their last committed state (or
    /// out of it altogether before the first commit), leaving the files on disk as they are.
    /// </summary>
    Task<Result<Unit>> UnstageAsync(
        string workspacePath,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops tracking a workspace file without touching it on disk (<c>git rm --cached</c>), so the
    /// next commit removes it from the repository. A file git doesn't track is left as it is.
    /// </summary>
    Task<Result<Unit>> StopTrackingAsync(string workspacePath, string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Undoes <see cref="StopTrackingAsync"/> before it is committed: the file's index entry goes
    /// back to its last committed state (<c>git reset</c>). Nothing is staged otherwise.
    /// </summary>
    Task<Result<Unit>> RestoreTrackingAsync(string workspacePath, string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Renames a folder of the workspace with <c>git mv</c> when git tracks files in it, so the
    /// repository records the new name even on a case-insensitive file system, where a rename
    /// that only changes case is otherwise invisible to git. Files git doesn't track move with
    /// the folder. Returns <c>false</c>, moving nothing, when the workspace isn't in a repository
    /// or git tracks nothing in the folder.
    /// </summary>
    Task<Result<bool>> MoveTrackedFolderAsync(string workspacePath, string from, string to, CancellationToken cancellationToken = default);

    /// <summary>
    /// Throws away the given uncommitted changes: modified and deleted files go back to their last
    /// committed content, new files (staged or untracked) are deleted, and a rename is undone. A
    /// partly staged file only loses its unstaged changes: it goes back to what is staged.
    /// </summary>
    Task<Result<Unit>> DiscardChangesAsync(
        string workspacePath,
        IReadOnlyList<GitChange> changes,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pulls the current branch from its upstream with a merge (never a rebase). Conflicts are left
    /// in the working tree for the user and reported as <see cref="PullOutcome.Conflicted"/>.
    /// </summary>
    /// <param name="allowUnrelatedHistories">
    /// Merge even when the upstream shares no commit with the branch: for the first pull of a
    /// repository that was created locally and linked to an existing remote branch.
    /// </param>
    Task<Result<PullOutcome>> PullAsync(
        string workspacePath,
        bool allowUnrelatedHistories = false,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads the latest commits of every remote without changing the working tree, so the
    /// status's ahead/behind counts are current. Remote-tracking branches deleted on the remote are pruned.
    /// </summary>
    Task<Result<Unit>> FetchAsync(string workspacePath, GitCredentials? credentials = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches the workspace's remote (<c>origin</c>, or the only one) and, when it has a branch named
    /// <paramref name="branch"/>, makes it the branch's upstream. Returns whether it did.
    /// </summary>
    Task<Result<bool>> TrackRemoteBranchAsync(
        string workspacePath,
        string branch,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default);

    /// <summary>The commit identity git would use in the workspace; either part may be missing.</summary>
    Task<Result<GitIdentitySettings>> GetIdentityAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the commit identity, for every repository of the user (<paramref name="global"/>) or only
    /// the workspace's repository.
    /// </summary>
    Task<Result<Unit>> SetIdentityAsync(
        string workspacePath,
        GitIdentity identity,
        bool global,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pushes the current branch without force: to its upstream branch (re-creating it if it was
    /// deleted on the remote), unless the user configured a separate push remote. With
    /// <paramref name="setUpstream"/>, publishes the branch to the workspace's remote and makes it
    /// the upstream.
    /// </summary>
    Task<Result<Unit>> PushAsync(
        string workspacePath,
        bool setUpstream,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the base, current-branch and incoming versions of a conflicted file, and its working
    /// tree content.
    /// </summary>
    Task<Result<GitConflict>> GetConflictAsync(string workspacePath, string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves one conflicted file as the user chose: by taking one side's version (or its deletion),
    /// or by keeping the working tree file as edited. The file is then marked resolved (staged).
    /// </summary>
    Task<Result<Unit>> ResolveConflictAsync(
        string workspacePath,
        string path,
        ConflictResolution resolution,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Abandons the merge in progress and restores the branch to how it was before it
    /// (<c>git merge --abort</c>).
    /// </summary>
    Task<Result<Unit>> AbortMergeAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the commits reachable from HEAD that changed files inside the workspace folder, newest
    /// first, skipping the first <paramref name="skip"/> and returning at most
    /// <paramref name="maxCount"/>. A branch with no commits yet has an empty history.
    /// </summary>
    Task<Result<IReadOnlyList<GitCommitInfo>>> GetLogAsync(
        string workspacePath,
        int skip,
        int maxCount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads one commit, its full message and the workspace files it changed compared with its first
    /// parent. Fails with <see cref="GitErrors.CommitNotFoundCode"/> when there is no such commit.
    /// </summary>
    Task<Result<GitCommitDetails>> GetCommitAsync(
        string workspacePath,
        string commitId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a workspace file as it was in a commit; <c>null</c> when the file didn't exist there.
    /// </summary>
    Task<Result<string?>> ReadFileAtCommitAsync(
        string workspacePath,
        string commitId,
        string path,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the committed (<c>HEAD</c>) and working tree versions of one changed file, for
    /// showing its differences. Nothing is staged or changed.
    /// </summary>
    Task<Result<GitFileDiff>> GetFileDiffAsync(string workspacePath, GitChange change, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists the local branches and the remote-tracking branches (without the remotes' <c>HEAD</c>
    /// pointers), each sorted by name, local ones first.
    /// </summary>
    Task<Result<IReadOnlyList<GitBranch>>> ListBranchesAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks out an existing local branch (<c>git switch</c>, never forced). Fails with
    /// <see cref="GitErrors.UncommittedChangesCode"/> when uncommitted changes would be overwritten.
    /// </summary>
    Task<Result<Unit>> SwitchBranchAsync(string workspacePath, string branch, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a branch at the current commit, without an upstream, and with
    /// <paramref name="switchTo"/> checks it out (uncommitted changes come along).
    /// </summary>
    Task<Result<Unit>> CreateBranchAsync(string workspacePath, BranchName name, bool switchTo, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a local branch named <paramref name="localName"/> from a remote-tracking branch, set
    /// to track it, and checks it out.
    /// </summary>
    Task<Result<Unit>> CheckoutRemoteBranchAsync(
        string workspacePath,
        string remoteBranch,
        BranchName localName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a local branch. Without <paramref name="force"/> a branch with commits that aren't
    /// merged (into its upstream or the current branch) is kept, failing with
    /// <see cref="GitErrors.BranchNotMergedCode"/>. Never touches the remote.
    /// </summary>
    Task<Result<Unit>> DeleteBranchAsync(string workspacePath, string branch, bool force, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a branch on its remote (<c>git push --delete</c>, never forced), which also drops
    /// its remote-tracking branch. Local branches that tracked it are kept.
    /// </summary>
    /// <param name="remoteBranch">The remote-tracking branch, e.g. <c>origin/feature</c>.</param>
    Task<Result<Unit>> DeleteRemoteBranchAsync(
        string workspacePath,
        GitBranch remoteBranch,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Merges a local or remote-tracking branch into the current branch (<c>git merge --no-edit
    /// --commit</c>, fast-forwarding when possible unless the user's git configuration says
    /// otherwise; never a rebase or squash). The branch is named so that no other ref of the same
    /// name can be merged instead. Fails with <see cref="GitErrors.UncommittedChangesCode"/> when
    /// tracked files anywhere in the repository have uncommitted changes, since aborting the merge
    /// would lose them. Conflicts are left in the working tree for the user and reported as
    /// <see cref="MergeOutcome.Conflicted"/>.
    /// </summary>
    Task<Result<BranchMergeResult>> MergeBranchAsync(string workspacePath, GitBranch branch, CancellationToken cancellationToken = default);

    /// <summary>Lists the repository's stash entries, newest first.</summary>
    Task<Result<IReadOnlyList<GitStash>>> ListStashesAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the workspace's uncommitted changes aside in a new stash entry (<c>git stash push</c>),
    /// new untracked files included, leaving the workspace files as last committed. Files outside
    /// the workspace folder and its <c>.dynpost/</c> folder are left alone.
    /// </summary>
    /// <param name="message">The entry's message; <c>null</c> lets git write its own.</param>
    Task<Result<Unit>> StashAsync(string workspacePath, string? message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies a stash entry to the working tree (<c>git stash apply</c>), and with
    /// <paramref name="pop"/> drops it once applied. Fails with
    /// <see cref="GitErrors.StashNotFoundCode"/> when the entry is no longer at its index. Conflicts
    /// are left in the working tree for the user, and the entry is kept; they are reported as
    /// <see cref="StashApplyOutcome.Conflicted"/>.
    /// </summary>
    Task<Result<StashApplyResult>> ApplyStashAsync(
        string workspacePath,
        GitStash stash,
        bool pop,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a stash entry (<c>git stash drop</c>). Fails with
    /// <see cref="GitErrors.StashNotFoundCode"/> when it is no longer at its index.
    /// </summary>
    Task<Result<Unit>> DropStashAsync(string workspacePath, GitStash stash, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists the repository's worktrees, the main one first (a bare repository's own entry is left
    /// out), each with the workspace folder at the open workspace's place in it.
    /// </summary>
    Task<Result<IReadOnlyList<GitWorktree>>> ListWorktreesAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a linked worktree in <paramref name="folder"/>, a full path that must not exist yet,
    /// checking out a local branch (<c>git worktree add</c>), or with <paramref name="createBranch"/>
    /// a new branch at the current commit. Fails with <see cref="GitErrors.BranchInWorktreeCode"/>
    /// when the branch is checked out in another worktree, and with
    /// <see cref="GitErrors.WorktreeFolderExistsCode"/> when the folder exists.
    /// </summary>
    Task<Result<Unit>> AddWorktreeAsync(
        string workspacePath,
        string folder,
        string branch,
        bool createBranch,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a linked worktree and deletes its folder (<c>git worktree remove</c>); its branch is
    /// kept. Without <paramref name="force"/>, a worktree with uncommitted changes or new files is
    /// kept, failing with <see cref="GitErrors.WorktreeHasChangesCode"/>. Never removes a locked one.
    /// </summary>
    Task<Result<Unit>> RemoveWorktreeAsync(
        string workspacePath,
        GitWorktree worktree,
        bool force,
        CancellationToken cancellationToken = default);

    /// <summary>Forgets the worktrees whose folders were deleted (<c>git worktree prune</c>).</summary>
    Task<Result<Unit>> PruneWorktreesAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>Lists the repository's remotes, sorted by name.</summary>
    Task<Result<IReadOnlyList<GitRemote>>> ListRemotesAsync(string workspacePath, CancellationToken cancellationToken = default);

    /// <summary>Adds a remote (<c>git remote add</c>). Nothing is fetched.</summary>
    Task<Result<Unit>> AddRemoteAsync(string workspacePath, RemoteName name, RemoteUrl url, CancellationToken cancellationToken = default);

    /// <summary>Renames a remote, with its remote-tracking branches and upstream settings (<c>git remote rename</c>).</summary>
    Task<Result<Unit>> RenameRemoteAsync(string workspacePath, string name, RemoteName newName, CancellationToken cancellationToken = default);

    /// <summary>Changes the URL a remote fetches from and pushes to (<c>git remote set-url</c>).</summary>
    Task<Result<Unit>> SetRemoteUrlAsync(string workspacePath, string name, RemoteUrl url, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a remote with its remote-tracking branches (<c>git remote remove</c>). Branches that
    /// tracked it lose their upstream; no commits are lost.
    /// </summary>
    Task<Result<Unit>> RemoveRemoteAsync(string workspacePath, string name, CancellationToken cancellationToken = default);
}

/// <summary>The configured commit identity; a part is <c>null</c> when it is not set.</summary>
public sealed record GitIdentitySettings(string? Name, string? Email)
{
    public bool IsComplete => Name is not null && Email is not null;
}
