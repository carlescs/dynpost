using System.Globalization;
using System.Text;
using Dynpost.Application.Common;
using Dynpost.Application.Git;
using Dynpost.Domain.Git;

namespace Dynpost.Infrastructure.Git;

/// <summary>
/// <see cref="IGitService"/> backed by the git command-line client, run in the workspace folder.
/// </summary>
public sealed class GitCliService : IGitService
{
    /// <summary>Keeps the workspace's local-only folder out of status and commits, even if it is not git-ignored.</summary>
    private const string ExcludeLocalFolder = ":(exclude).dynpost";

    /// <summary>How long to wait before each new try of a command that found the repository locked.</summary>
    private static readonly TimeSpan[] LockRetryDelays =
        [TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)];

    private readonly GitCommandRunner _runner;

    public GitCliService()
        : this("git")
    {
    }

    /// <param name="gitExecutable">The git executable to run: a name on the PATH or a full path.</param>
    public GitCliService(string gitExecutable)
    {
        _runner = new GitCommandRunner(gitExecutable);
    }

    public async Task<Result<GitStatus>> GetStatusAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var status = await RunAsync(
            workspacePath,
            ["--no-optional-locks", "status", "--porcelain=v2", "--branch", "-z", "--untracked-files=all", "--", ".", ExcludeLocalFolder],
            cancellationToken);
        if (status.IsFailure)
        {
            return status.Error!;
        }

        if (!status.Value.Succeeded)
        {
            return GitFailure.Classify("status", status.Value.StandardError);
        }

        var merging = await IsMergingAsync(workspacePath, cancellationToken);
        if (merging.IsFailure)
        {
            return merging.Error!;
        }

        var parsed = PorcelainStatusParser.Parse(status.Value.StandardOutput, prefix.Value, merging.Value);
        if (!merging.Value)
        {
            return parsed;
        }

        var mergeMessage = await ReadMergeMessageAsync(workspacePath, cancellationToken);
        if (mergeMessage.IsFailure)
        {
            return mergeMessage.Error!;
        }

        return parsed with { MergeMessage = mergeMessage.Value };
    }

    public async Task<Result<Unit>> CloneAsync(
        RemoteUrl url,
        string destination,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(destination);
        var parent = Path.GetDirectoryName(full);
        if (parent is null || !Directory.Exists(parent))
        {
            return GitErrors.WorkspaceNotFound(parent ?? full);
        }

        // "--" keeps the URL and folder from ever being read as options.
        var clone = await RunCheckedAsync(
            parent,
            "clone",
            GitCredentialOverride.Arguments(["clone", "--quiet", "--", url.Value, full], credentials),
            cancellationToken,
            GitCredentialOverride.Environment(credentials));
        if (clone.IsFailure)
        {
            return clone.Error!;
        }

        await ApproveAsync(full, credentials, cancellationToken);
        return Unit.Value;
    }

    public async Task<Result<Unit>> InitAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsSuccess)
        {
            return GitErrors.AlreadyARepository(workspacePath);
        }

        // Only a folder git positively reports as outside any repository is initialized; any other
        // failure (git missing, unsafe ownership...) is passed on rather than nesting a repository.
        if (prefix.Error!.Code != GitErrors.NotARepositoryCode)
        {
            return prefix.Error!;
        }

        var init = await RunCheckedAsync(workspacePath, "init", ["init", "--quiet"], cancellationToken);
        if (init.IsFailure)
        {
            return init.Error!;
        }

        try
        {
            await GitIgnoreFile.EnsureIgnoredAsync(workspacePath, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return GitErrors.CommandFailed("init", $"The repository was created, but .gitignore could not be updated: {ex.Message}");
        }

        return Unit.Value;
    }

    public async Task<Result<GitConflict>> GetConflictAsync(
        string workspacePath,
        string path,
        CancellationToken cancellationToken = default)
    {
        if (!IsSafeRelativePath(path))
        {
            return GitErrors.NotConflicted(path);
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var versions = new string?[3];
        for (var stage = 1; stage <= 3; stage++)
        {
            var version = await ReadStageAsync(workspacePath, path, stage, cancellationToken);
            if (version.IsFailure)
            {
                return version.Error!;
            }

            versions[stage - 1] = version.Value;
        }

        var working = await ReadWorkingFileAsync(workspacePath, path, "show", cancellationToken);
        if (working.IsFailure)
        {
            return working.Error!;
        }

        return new GitConflict(path, versions[0], versions[1], versions[2], working.Value);
    }

    public async Task<Result<Unit>> ResolveConflictAsync(
        string workspacePath,
        string path,
        ConflictResolution resolution,
        CancellationToken cancellationToken = default)
    {
        if (!IsSafeRelativePath(path))
        {
            return GitErrors.NotConflicted(path);
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var pathspec = ":(literal)" + path;
        if (resolution == ConflictResolution.Edited)
        {
            // Stages the file as it is now, or its deletion if the user deleted it.
            var added = await RunCheckedAsync(workspacePath, "add", ["add", "--all", "--", pathspec], cancellationToken);
            return Done(added);
        }

        var stage = resolution == ConflictResolution.Ours ? 2 : 3;
        var version = await ReadStageAsync(workspacePath, path, stage, cancellationToken);
        if (version.IsFailure)
        {
            return version.Error!;
        }

        if (version.Value is null)
        {
            // The chosen side deleted the file: resolving to it means deleting it.
            var removed = await RunCheckedAsync(workspacePath, "rm", ["rm", "--quiet", "--force", "--", pathspec], cancellationToken);
            return Done(removed);
        }

        var side = resolution == ConflictResolution.Ours ? "--ours" : "--theirs";
        var checkout = await RunCheckedAsync(workspacePath, "checkout", ["checkout", side, "--", pathspec], cancellationToken);
        if (checkout.IsFailure)
        {
            return checkout.Error!;
        }

        var add = await RunCheckedAsync(workspacePath, "add", ["add", "--", pathspec], cancellationToken);
        return Done(add);
    }

    public async Task<Result<Unit>> AbortMergeAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var abort = await RunCheckedAsync(workspacePath, "merge --abort", ["merge", "--abort"], cancellationToken);
        return Done(abort);
    }

    public async Task<Result<GitFileDiff>> GetFileDiffAsync(
        string workspacePath,
        GitChange change,
        CancellationToken cancellationToken = default)
    {
        if (!IsSafeRelativePath(change.Path) || (change.OriginalPath is { } from && !IsSafeRelativePath(from)))
        {
            return GitErrors.FileNotChanged(change.Path);
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // Both sides are read whatever the status says: a file removed from the index but kept on
        // disk is reported as deleted and untracked, yet exists in HEAD and in the working tree.
        // "./" makes the path relative to the working directory (the workspace) instead of the repository root.
        var committed = await RunAsync(workspacePath, ["show", $"HEAD:./{change.OriginalPath ?? change.Path}"], cancellationToken);
        if (committed.IsFailure)
        {
            return committed.Error!;
        }

        // Fails when there is no commit yet, or the file isn't in it.
        var original = committed.Value.Succeeded ? committed.Value.StandardOutput : null;

        var modified = await ReadWorkingFileAsync(workspacePath, change.Path, "diff", cancellationToken);
        if (modified.IsFailure)
        {
            return modified.Error!;
        }

        var binary = (original is not null && GitFileDiff.LooksBinary(original))
            || (modified.Value is not null && GitFileDiff.LooksBinary(modified.Value));

        return binary
            ? new GitFileDiff(change.Path, change.Status, change.OriginalPath, null, null, IsBinary: true)
            : new GitFileDiff(change.Path, change.Status, change.OriginalPath, original, modified.Value);
    }

    /// <summary>
    /// The working tree version of a file, for a diff or a conflict, or <c>null</c> when it doesn't
    /// exist. Links are never followed, so a link can't expose a file outside the workspace: a
    /// symbolic link reads as its target path, which is also what git stores for it, and a path
    /// through a linked folder is refused. <paramref name="command"/> names the operation in errors.
    /// </summary>
    private static async Task<Result<string?>> ReadWorkingFileAsync(
        string workspacePath,
        string path,
        string command,
        CancellationToken cancellationToken)
    {
        try
        {
            var current = workspacePath;
            var segments = path.Split('/');
            for (var i = 0; i < segments.Length; i++)
            {
                current = Path.Combine(current, segments[i]);
                var info = new FileInfo(current);
                if (!info.Exists && !Directory.Exists(current) && info.LinkTarget is null)
                {
                    return Result<string?>.Success(null);
                }

                if (info.LinkTarget is { } target)
                {
                    return i == segments.Length - 1
                        ? Result<string?>.Success(target)
                        : GitErrors.CommandFailed(command, $"'{path}' is inside a linked folder, so it is not read.");
                }
            }

            return File.Exists(current)
                ? Result<string?>.Success(await File.ReadAllTextAsync(current, cancellationToken))
                : Result<string?>.Success(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return GitErrors.CommandFailed(command, $"Could not read '{path}': {ex.Message}");
        }
    }

    public async Task<Result<IReadOnlyList<GitBranch>>> ListBranchesAsync(
        string workspacePath,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var remotes = await RunCheckedAsync(workspacePath, "remote", ["remote"], cancellationToken);
        if (remotes.IsFailure)
        {
            return remotes.Error!;
        }

        var refs = await RunCheckedAsync(
            workspacePath,
            "for-each-ref",
            [
                "for-each-ref",
                "--format=%(refname)%00%(objectname)%00%(upstream:short)%00%(HEAD)%00%(committerdate:iso-strict)%00%(symref)%00%(contents:subject)",
                "refs/heads",
                "refs/remotes",
            ],
            cancellationToken);
        if (refs.IsFailure)
        {
            return refs.Error!;
        }

        var remoteNames = remotes.Value.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return Result<IReadOnlyList<GitBranch>>.Success(ParseBranches(refs.Value.StandardOutput, remoteNames));
    }

    /// <summary>
    /// Parses the <c>git for-each-ref</c> output of <see cref="ListBranchesAsync"/>: one line per
    /// ref with NUL-separated fields. Symbolic refs (a remote's <c>HEAD</c>) are skipped.
    /// </summary>
    internal static IReadOnlyList<GitBranch> ParseBranches(string output, IReadOnlyList<string> remotes)
    {
        var local = new List<GitBranch>();
        var remote = new List<GitBranch>();
        foreach (var line in output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('\0');
            if (fields.Length < 7 || fields[5].Length > 0)
            {
                continue;
            }

            if (ParseBranch(fields, remotes) is not { } branch)
            {
                continue;
            }

            (branch.IsRemote ? remote : local).Add(branch);
        }

        return [.. local.OrderBy(b => b.Name, StringComparer.Ordinal), .. remote.OrderBy(b => b.Name, StringComparer.Ordinal)];
    }

    /// <summary>A branch from the fields of its ref; <c>null</c> for a ref that isn't a branch or whose remote is unknown.</summary>
    private static GitBranch? ParseBranch(string[] fields, IReadOnlyList<string> remotes)
    {
        const string Heads = "refs/heads/";
        const string Remotes = "refs/remotes/";
        DateTimeOffset? date = DateTimeOffset.TryParse(fields[4], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
        if (fields[0].StartsWith(Heads, StringComparison.Ordinal))
        {
            return new GitBranch(
                fields[0][Heads.Length..],
                null,
                fields[3] == "*",
                fields[2].Length > 0 ? fields[2] : null,
                fields[1],
                date,
                fields[6]);
        }

        if (!fields[0].StartsWith(Remotes, StringComparison.Ordinal))
        {
            return null;
        }

        var name = fields[0][Remotes.Length..];
        // Remote names can contain slashes: the longest remote the name starts with owns it.
        var owner = remotes
            .Where(r => name.StartsWith(r + "/", StringComparison.Ordinal))
            .MaxBy(r => r.Length)
            ?? (name.Contains('/') ? name[..name.IndexOf('/')] : null);
        return owner is null ? null : new GitBranch(name, owner, false, null, fields[1], date, fields[6]);
    }

    public async Task<Result<Unit>> SwitchBranchAsync(string workspacePath, string branch, CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // --no-guess: never create a branch from a remote one by accident.
        return await RunSwitchAsync(workspacePath, ["switch", "--no-guess", branch], cancellationToken);
    }

    public async Task<Result<Unit>> CreateBranchAsync(
        string workspacePath,
        BranchName name,
        bool switchTo,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        if (!switchTo)
        {
            return Done(await RunCheckedAsync(workspacePath, "branch", ["branch", "--no-track", name.Value], cancellationToken));
        }

        return await RunSwitchAsync(workspacePath, ["switch", "--no-track", "-c", name.Value], cancellationToken);
    }

    public async Task<Result<Unit>> CheckoutRemoteBranchAsync(
        string workspacePath,
        string remoteBranch,
        BranchName localName,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        return await RunSwitchAsync(
            workspacePath,
            ["switch", "--track", "-c", localName.Value, "refs/remotes/" + remoteBranch],
            cancellationToken);
    }

    public async Task<Result<Unit>> DeleteBranchAsync(
        string workspacePath,
        string branch,
        bool force,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var result = await RunAsync(workspacePath, ["branch", force ? "-D" : "-d", "--", branch], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        if (!result.Value.Succeeded)
        {
            var details = Details(result.Value);
            return details.Contains("not fully merged", StringComparison.OrdinalIgnoreCase)
                ? GitErrors.BranchNotMerged(branch)
                : GitFailure.Classify("branch", details);
        }

        return Unit.Value;
    }

    public async Task<Result<Unit>> DeleteRemoteBranchAsync(
        string workspacePath,
        GitBranch remoteBranch,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        if (remoteBranch.Remote is not { } remote)
        {
            return GitErrors.BranchNotFound(remoteBranch.Name);
        }

        // The branch's name on the remote comes from the remote's fetch refspecs, which may rename
        // it (+refs/heads/release:refs/remotes/origin/stable): never guess it from the local name.
        var refspecs = await RunAsync(workspacePath, ["config", "--get-all", $"remote.{remote}.fetch"], cancellationToken);
        if (refspecs.IsFailure)
        {
            return refspecs.Error!;
        }

        var lines = refspecs.Value.Succeeded ? refspecs.Value.StandardOutput.Split('\n') : [];
        if (MapTrackingRefToRemoteRef(lines, "refs/remotes/" + remoteBranch.Name) is not { } remoteRef)
        {
            return GitErrors.RemoteBranchUnmapped(remoteBranch.Name);
        }

        // A full ref, so a tag of the same name can't be deleted instead.
        var push = await RunAsync(
            workspacePath,
            GitCredentialOverride.Arguments(["push", "--porcelain", "--delete", "--", remote, remoteRef], credentials),
            cancellationToken,
            GitCredentialOverride.Environment(credentials));
        if (push.IsFailure)
        {
            return push.Error!;
        }

        var rejected = push.Value.StandardOutput.Split('\n').Where(line => line.StartsWith('!')).ToList();
        if (rejected.Count > 0 || !push.Value.Succeeded)
        {
            var details = Details(push.Value);
            if (details.Contains("remote ref does not exist", StringComparison.OrdinalIgnoreCase))
            {
                // The remote answered, so the sign-in worked.
                await ApproveAsync(workspacePath, credentials, cancellationToken);
                // Already deleted by someone else: drop the stale remote-tracking branch too.
                return Done(await RunCheckedAsync(
                    workspacePath,
                    "update-ref",
                    ["update-ref", "-d", "refs/remotes/" + remoteBranch.Name],
                    cancellationToken));
            }

            return GitFailure.Classify("push", rejected.Count > 0 ? string.Join('\n', rejected) + "\n" + details : details);
        }

        await ApproveAsync(workspacePath, credentials, cancellationToken);
        return Unit.Value;
    }

    /// <summary>
    /// Maps a remote-tracking ref (<c>refs/remotes/origin/x</c>) back to the remote branch it is
    /// fetched from, through the remote's fetch refspecs (<c>+refs/heads/*:refs/remotes/origin/*</c>).
    /// Returns <c>null</c> unless exactly one <c>refs/heads/</c> branch not excluded by a negative
    /// refspec maps to it.
    /// </summary>
    internal static string? MapTrackingRefToRemoteRef(IEnumerable<string> refspecs, string trackingRef)
    {
        var specs = refspecs.Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        var exclusions = specs.Where(s => s.StartsWith('^')).Select(s => s[1..]).ToList();
        string? match = null;
        foreach (var spec in specs.Where(s => !s.StartsWith('^')))
        {
            // A negative refspec means the candidate isn't fetched, so it isn't where the ref comes from.
            if (Candidate(spec, trackingRef) is not { } candidate || IsExcluded(candidate, exclusions))
            {
                continue;
            }

            if (match is not null && match != candidate)
            {
                return null;
            }

            match = candidate;
        }

        return match is not null && match.StartsWith("refs/heads/", StringComparison.Ordinal) ? match : null;
    }

    /// <summary>The source ref a fetch refspec maps <paramref name="trackingRef"/> from, or <c>null</c>.</summary>
    private static string? Candidate(string spec, string trackingRef)
    {
        var colon = spec.IndexOf(':');
        if (colon < 0)
        {
            return null;
        }

        var source = spec[..colon].TrimStart('+');
        var destination = spec[(colon + 1)..];
        if (!destination.Contains('*'))
        {
            return destination == trackingRef && !source.Contains('*') ? source : null;
        }

        return MatchGlob(destination, trackingRef) is { } part && source.Count(c => c == '*') == 1
            ? source.Replace("*", part)
            : null;
    }

    private static bool IsExcluded(string candidate, IReadOnlyList<string> exclusions) =>
        exclusions.Any(pattern => pattern.Contains('*') ? MatchGlob(pattern, candidate) is not null : pattern == candidate);

    /// <summary>What the single <c>*</c> of <paramref name="pattern"/> matches in <paramref name="value"/>, or <c>null</c>.</summary>
    private static string? MatchGlob(string pattern, string value)
    {
        var star = pattern.IndexOf('*');
        if (star < 0 || pattern.IndexOf('*', star + 1) >= 0)
        {
            return null;
        }

        var (head, tail) = (pattern[..star], pattern[(star + 1)..]);
        return value.Length >= head.Length + tail.Length
               && value.StartsWith(head, StringComparison.Ordinal)
               && value.EndsWith(tail, StringComparison.Ordinal)
            ? value[head.Length..(value.Length - tail.Length)]
            : null;
    }

    public async Task<Result<BranchMergeResult>> MergeBranchAsync(
        string workspacePath,
        GitBranch branch,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // Aborting a conflicted merge resets every tracked file of the repository, not only the
        // workspace's, so the merge needs the whole repository clean. Untracked files are safe:
        // git refuses to overwrite them, and an abort leaves them alone.
        var dirty = await RunCheckedAsync(
            workspacePath,
            "status",
            ["status", "--porcelain=v1", "-z", "--untracked-files=no", "--", ":/", $":(top,exclude){prefix.Value}.dynpost"],
            cancellationToken);
        if (dirty.IsFailure)
        {
            return dirty.Error!;
        }

        var dirtyPaths = ParsePorcelainPaths(dirty.Value.StandardOutput);
        if (dirtyPaths.Count > 0)
        {
            return GitErrors.UncommittedChangesBeforeMerge(dirtyPaths);
        }

        var headBefore = await GetHeadAsync(workspacePath, cancellationToken);
        if (headBefore.IsFailure)
        {
            return headBefore.Error!;
        }

        var target = await MergeTargetAsync(workspacePath, branch, cancellationToken);
        if (target.IsFailure)
        {
            return target.Error!;
        }

        // --commit and --no-squash override a branch.<name>.mergeOptions that would leave a clean
        // merge uncommitted (and so look like nothing happened).
        var merge = await RunAsync(
            workspacePath,
            ["merge", "--no-edit", "--commit", "--no-squash", "--", target.Value],
            cancellationToken);
        if (merge.IsFailure)
        {
            return merge.Error!;
        }

        if (!merge.Value.Succeeded)
        {
            return await MergeFailureAsync(workspacePath, prefix.Value, branch, merge.Value, cancellationToken);
        }

        var headAfter = await GetHeadAsync(workspacePath, cancellationToken);
        if (headAfter.IsFailure)
        {
            return headAfter.Error!;
        }

        return BranchMergeResult.Of(headAfter.Value == headBefore.Value ? MergeOutcome.UpToDate : MergeOutcome.Merged);
    }

    /// <summary>A failed merge: its conflicts outside the workspace when it conflicted, else the error.</summary>
    private async Task<Result<BranchMergeResult>> MergeFailureAsync(
        string workspacePath,
        string prefix,
        GitBranch branch,
        GitCommandResult merge,
        CancellationToken cancellationToken)
    {
        // Paths relative to the repository root, the whole repository.
        var conflicts = await RunAsync(workspacePath, ["diff", "--name-only", "--diff-filter=U", "-z"], cancellationToken);
        if (conflicts.IsFailure)
        {
            return conflicts.Error!;
        }

        if (conflicts.Value.Succeeded && conflicts.Value.StandardOutput.Length > 0)
        {
            var outside = conflicts.Value.StandardOutput
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(path => !path.StartsWith(prefix, StringComparison.Ordinal))
                .ToList();
            return new BranchMergeResult(MergeOutcome.Conflicted, outside);
        }

        var details = Details(merge);
        return details.Contains("refusing to merge unrelated histories", StringComparison.OrdinalIgnoreCase)
            ? GitErrors.UnrelatedBranchHistories(branch.Name)
            : GitFailure.Classify("merge", details);
    }

    /// <summary>
    /// How to name a branch to <c>git merge</c>. Its short name gives git's usual message
    /// ("Merge branch 'feature'"), but git resolves a short name to the first match among
    /// <c>.git/&lt;name&gt;</c> (such as <c>ORIG_HEAD</c>), tags, local and remote branches, so it is
    /// used only when it resolves to exactly this branch; otherwise the full ref is.
    /// </summary>
    private async Task<Result<string>> MergeTargetAsync(string workspacePath, GitBranch branch, CancellationToken cancellationToken)
    {
        var fullRef = (branch.IsRemote ? "refs/remotes/" : "refs/heads/") + branch.Name;
        var resolved = await RunAsync(workspacePath, ["rev-parse", "--symbolic-full-name", branch.Name], cancellationToken);
        if (resolved.IsFailure)
        {
            return resolved.Error!;
        }

        var unambiguous = resolved.Value.Succeeded
            && string.IsNullOrWhiteSpace(resolved.Value.StandardError)
            && resolved.Value.StandardOutput.Trim() == fullRef;
        return unambiguous ? branch.Name : fullRef;
    }

    /// <summary>The paths in <c>git status --porcelain=v1 -z</c> output (a rename's new path only).</summary>
    internal static IReadOnlyList<string> ParsePorcelainPaths(string output)
    {
        var entries = output.Split('\0');
        var paths = new List<string>();
        var next = 0;
        while (next < entries.Length)
        {
            var entry = entries[next];
            next++;
            if (entry.Length < 4)
            {
                continue;
            }

            paths.Add(entry[3..]);
            if (entry[0] is 'R' or 'C')
            {
                next++; // The original path follows as its own entry.
            }
        }

        return paths;
    }

    /// <summary>Runs a <c>git switch</c>, explaining refusals over uncommitted changes.</summary>
    private async Task<Result<Unit>> RunSwitchAsync(string workspacePath, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var result = await RunAsync(workspacePath, arguments, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        if (result.Value.Succeeded)
        {
            return Unit.Value;
        }

        var details = Details(result.Value);
        if (details.Contains("would be overwritten by checkout", StringComparison.OrdinalIgnoreCase)
            || details.Contains("would be overwritten by switch", StringComparison.OrdinalIgnoreCase)
            || details.Contains("untracked working tree files would be overwritten", StringComparison.OrdinalIgnoreCase))
        {
            return GitErrors.UncommittedChanges(GitFailure.OverwrittenPaths(details));
        }

        if (details.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            var created = arguments.ToList().IndexOf("-c");
            return GitErrors.BranchExists(created >= 0 && created + 1 < arguments.Count ? arguments[created + 1] : string.Empty);
        }

        return GitFailure.Classify("switch", details);
    }

    public async Task<Result<IReadOnlyList<GitStash>>> ListStashesAsync(
        string workspacePath,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // Entries are listed newest first, so a line's position is its index: no need to read
        // %gd, which a date option could turn into stash@{<date>}.
        var list = await RunCheckedAsync(
            workspacePath,
            "stash list",
            ["stash", "list", "--format=%H%x00%cI%x00%gs"],
            cancellationToken);
        return list.IsFailure
            ? list.Error!
            : Result<IReadOnlyList<GitStash>>.Success(ParseStashes(list.Value.StandardOutput));
    }

    /// <summary>Parses the <c>git stash list</c> output of <see cref="ListStashesAsync"/>: one entry per line.</summary>
    internal static IReadOnlyList<GitStash> ParseStashes(string output)
    {
        var lines = output.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        var stashes = new List<GitStash>();
        for (var index = 0; index < lines.Length; index++)
        {
            var fields = lines[index].Split('\0');
            if (fields.Length < 3)
            {
                continue;
            }

            DateTimeOffset? date = DateTimeOffset.TryParse(fields[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? parsed
                : null;
            var (branch, message) = ParseStashSubject(fields[2]);
            stashes.Add(new GitStash(index, fields[0], message, branch, date));
        }

        return stashes;
    }

    /// <summary>
    /// Splits a stash's reflog subject, <c>On main: message</c> (saved with a message) or
    /// <c>WIP on main: abc1234 Last commit</c>, into its branch and message. Branch names can't
    /// contain <c>:</c>, so the first <c>": "</c> ends the branch.
    /// </summary>
    internal static (string? Branch, string Message) ParseStashSubject(string subject)
    {
        var rest = StashSubjectRest(subject);
        var colon = rest?.IndexOf(": ", StringComparison.Ordinal) ?? -1;
        if (rest is null || colon < 0)
        {
            return (null, subject);
        }

        var branch = rest[..colon];
        return (branch == "(no branch)" ? null : branch, rest[(colon + 2)..]);
    }

    /// <summary>A stash subject without its <c>WIP on </c> or <c>On </c>; <c>null</c> when it has neither.</summary>
    private static string? StashSubjectRest(string subject)
    {
        if (subject.StartsWith("WIP on ", StringComparison.Ordinal))
        {
            return subject["WIP on ".Length..];
        }

        return subject.StartsWith("On ", StringComparison.Ordinal) ? subject["On ".Length..] : null;
    }

    public async Task<Result<Unit>> StashAsync(string workspacePath, string? message, CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        List<string> arguments = ["stash", "push", "--include-untracked"];
        if (message is not null)
        {
            arguments.AddRange(["--message", message]);
        }

        // Only the workspace's files: the pathspec is relative to the workspace folder.
        arguments.AddRange(["--", ".", ExcludeLocalFolder]);
        return Done(await RunCheckedAsync(workspacePath, "stash", arguments, cancellationToken));
    }

    public async Task<Result<StashApplyResult>> ApplyStashAsync(
        string workspacePath,
        GitStash stash,
        bool pop,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var verified = await VerifyStashAsync(workspacePath, stash, cancellationToken);
        if (verified.IsFailure)
        {
            return verified.Error!;
        }

        var command = pop ? "pop" : "apply";
        var applied = await RunAsync(workspacePath, ["stash", command, stash.Ref], cancellationToken);
        if (applied.IsFailure)
        {
            return applied.Error!;
        }

        if (applied.Value.Succeeded)
        {
            return StashApplyResult.Of(StashApplyOutcome.Applied);
        }

        // Paths relative to the repository root, the whole repository.
        var conflicts = await RunAsync(workspacePath, ["diff", "--name-only", "--diff-filter=U", "-z"], cancellationToken);
        if (conflicts.IsFailure)
        {
            return conflicts.Error!;
        }

        if (conflicts.Value.Succeeded && conflicts.Value.StandardOutput.Length > 0)
        {
            var outside = conflicts.Value.StandardOutput
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(path => !path.StartsWith(prefix.Value, StringComparison.Ordinal))
                .ToList();
            return new StashApplyResult(StashApplyOutcome.Conflicted, outside);
        }

        var details = Details(applied.Value);
        if (details.Contains("would be overwritten", StringComparison.OrdinalIgnoreCase))
        {
            return GitErrors.UncommittedChangesBeforeStashApply(GitFailure.OverwrittenPaths(details));
        }

        const string Exists = " already exists, no checkout";
        if (details.Contains(Exists, StringComparison.Ordinal))
        {
            var existing = details.ReplaceLineEndings("\n")
                .Split('\n')
                .Where(line => line.EndsWith(Exists, StringComparison.Ordinal))
                .Select(line => line[..^Exists.Length])
                .ToList();
            return GitErrors.UncommittedChangesBeforeStashApply(existing);
        }

        return GitFailure.Classify("stash " + command, details);
    }

    public async Task<Result<Unit>> DropStashAsync(string workspacePath, GitStash stash, CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var verified = await VerifyStashAsync(workspacePath, stash, cancellationToken);
        if (verified.IsFailure)
        {
            return verified.Error!;
        }

        return Done(await RunCheckedAsync(workspacePath, "stash drop", ["stash", "drop", "--quiet", stash.Ref], cancellationToken));
    }

    /// <summary>
    /// Makes sure the entry is still at its index, since git names entries by position: another
    /// git tool may have added or dropped one since the list was read.
    /// </summary>
    private async Task<Result<Unit>> VerifyStashAsync(string workspacePath, GitStash stash, CancellationToken cancellationToken)
    {
        var resolved = await RunAsync(
            workspacePath,
            ["rev-parse", "--quiet", "--verify", $"refs/{stash.Ref}^{{commit}}"],
            cancellationToken);
        if (resolved.IsFailure)
        {
            return resolved.Error!;
        }

        return resolved.Value.Succeeded
               && string.Equals(resolved.Value.StandardOutput.Trim(), stash.Id, StringComparison.OrdinalIgnoreCase)
            ? Unit.Value
            : GitErrors.StashNotFound();
    }

    public async Task<Result<IReadOnlyList<GitWorktree>>> ListWorktreesAsync(
        string workspacePath,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var top = await RunCheckedAsync(workspacePath, "rev-parse", ["rev-parse", "--show-toplevel"], cancellationToken);
        if (top.IsFailure)
        {
            return top.Error!;
        }

        var list = await RunCheckedAsync(workspacePath, "worktree list", ["worktree", "list", "--porcelain", "-z"], cancellationToken);
        return list.IsFailure
            ? list.Error!
            : Result<IReadOnlyList<GitWorktree>>.Success(
                ParseWorktrees(list.Value.StandardOutput, top.Value.StandardOutput.TrimEnd('\r', '\n'), prefix.Value));
    }

    /// <summary>
    /// Parses <c>git worktree list --porcelain -z</c>: one record per worktree, ended by an empty
    /// field, of NUL-ended <c>key value</c> fields (<c>worktree</c>, <c>HEAD</c>,
    /// <c>branch refs/heads/x</c> or <c>detached</c>, <c>bare</c>, <c>locked</c>, <c>prunable</c>).
    /// The first record is the main worktree.
    /// </summary>
    /// <param name="currentTop">The open workspace's worktree folder, as git reports it.</param>
    /// <param name="prefix">The workspace folder's path inside its worktree (<c>api/</c>), or empty.</param>
    internal static IReadOnlyList<GitWorktree> ParseWorktrees(string output, string currentTop, string prefix)
    {
        var worktrees = new List<GitWorktree>();
        var fields = new List<string>();
        var first = true;
        foreach (var field in output.Split('\0'))
        {
            if (field.Length > 0)
            {
                fields.Add(field);
                continue;
            }

            if (fields.Count == 0)
            {
                continue;
            }

            var record = fields;
            fields = [];
            if (ParseWorktree(record, first, currentTop, prefix) is { } worktree)
            {
                worktrees.Add(worktree);
            }

            first = false;
        }

        return worktrees;
    }

    /// <summary>A worktree from its record's fields; <c>null</c> for a bare repository or a record without a folder.</summary>
    private static GitWorktree? ParseWorktree(List<string> record, bool isMain, string currentTop, string prefix)
    {
        string? Value(string key) => WorktreeField(record, key);

        if (Value("worktree") is not { Length: > 0 } path || Value("bare") is not null)
        {
            return null;
        }

        var branch = Value("branch") is { } reference && reference.StartsWith("refs/heads/", StringComparison.Ordinal)
            ? reference["refs/heads/".Length..]
            : null;
        var workspaceFolder = prefix.Length == 0
            ? path
            : System.IO.Path.Combine(path, prefix.TrimEnd('/').Replace('/', System.IO.Path.DirectorySeparatorChar));
        return new GitWorktree(
            path,
            workspaceFolder,
            branch,
            Value("HEAD") ?? string.Empty,
            isMain,
            SamePath(path, currentTop),
            Value("locked") is not null,
            Value("prunable") is not null);
    }

    /// <summary>The value of a <c>key value</c> field (empty for a bare <c>key</c>), or <c>null</c> when the record lacks it.</summary>
    private static string? WorktreeField(List<string> record, string key)
    {
        if (record.FirstOrDefault(f => f == key || f.StartsWith(key + " ", StringComparison.Ordinal)) is not { } found)
        {
            return null;
        }

        return found.Length > key.Length ? found[(key.Length + 1)..] : string.Empty;
    }

    /// <summary>Compares two folders git reported, which may differ in separators or a trailing one.</summary>
    private static bool SamePath(string a, string b)
    {
        static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');
        return string.Equals(
            Normalize(a),
            Normalize(b),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    public async Task<Result<Unit>> AddWorktreeAsync(
        string workspacePath,
        string folder,
        string branch,
        bool createBranch,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // A local branch's short name checks it out (git looks for refs/heads/<name> first); its full
        // ref would detach HEAD instead. The use case only passes existing local branches.
        IReadOnlyList<string> arguments = createBranch
            ? ["worktree", "add", "-b", branch, "--", folder, "HEAD"]
            : ["worktree", "add", "--", folder, branch];
        var added = await RunAsync(workspacePath, arguments, cancellationToken);
        if (added.IsFailure)
        {
            return added.Error!;
        }

        if (added.Value.Succeeded)
        {
            return Unit.Value;
        }

        var details = Details(added.Value);
        if (details.Contains("' already exists", StringComparison.Ordinal) && !details.Contains("a branch named", StringComparison.OrdinalIgnoreCase))
        {
            return GitErrors.WorktreeFolderExists(folder);
        }

        if (details.Contains("a branch named", StringComparison.OrdinalIgnoreCase) && details.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            return GitErrors.BranchExists(branch);
        }

        return GitFailure.Classify("worktree add", details);
    }

    public async Task<Result<Unit>> RemoveWorktreeAsync(
        string workspacePath,
        GitWorktree worktree,
        bool force,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // One --force only: a locked worktree takes two, and stays.
        IReadOnlyList<string> arguments = force
            ? ["worktree", "remove", "--force", "--", worktree.Path]
            : ["worktree", "remove", "--", worktree.Path];
        var removed = await RunAsync(workspacePath, arguments, cancellationToken);
        if (removed.IsFailure)
        {
            return removed.Error!;
        }

        if (removed.Value.Succeeded)
        {
            return Unit.Value;
        }

        var details = Details(removed.Value);
        if (details.Contains("contains modified or untracked files", StringComparison.OrdinalIgnoreCase))
        {
            return GitErrors.WorktreeHasChanges(worktree.Path);
        }

        return details.Contains("locked working tree", StringComparison.OrdinalIgnoreCase)
            ? GitErrors.WorktreeLocked(worktree.Path)
            : GitFailure.Classify("worktree remove", details);
    }

    public async Task<Result<Unit>> PruneWorktreesAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        return Done(await RunCheckedAsync(workspacePath, "worktree prune", ["worktree", "prune"], cancellationToken));
    }

    public async Task<Result<IReadOnlyList<GitRemote>>> ListRemotesAsync(
        string workspacePath,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var result = await RunCheckedAsync(workspacePath, "remote", ["remote", "--verbose"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        return Result<IReadOnlyList<GitRemote>>.Success(ParseRemotes(result.Value.StandardOutput));
    }

    public Task<Result<Unit>> AddRemoteAsync(
        string workspacePath,
        RemoteName name,
        RemoteUrl url,
        CancellationToken cancellationToken = default) =>
        RunRemoteAsync(workspacePath, "remote add", ["remote", "add", "--", name.Value, url.Value], cancellationToken);

    public Task<Result<Unit>> RenameRemoteAsync(
        string workspacePath,
        string name,
        RemoteName newName,
        CancellationToken cancellationToken = default) =>
        RunRemoteAsync(workspacePath, "remote rename", ["remote", "rename", "--", name, newName.Value], cancellationToken);

    public Task<Result<Unit>> SetRemoteUrlAsync(
        string workspacePath,
        string name,
        RemoteUrl url,
        CancellationToken cancellationToken = default) =>
        RunRemoteAsync(workspacePath, "remote set-url", ["remote", "set-url", "--", name, url.Value], cancellationToken);

    public Task<Result<Unit>> RemoveRemoteAsync(
        string workspacePath,
        string name,
        CancellationToken cancellationToken = default) =>
        RunRemoteAsync(workspacePath, "remote remove", ["remote", "remove", "--", name], cancellationToken);

    private async Task<Result<Unit>> RunRemoteAsync(
        string workspacePath,
        string command,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // "--" keeps names and URLs from ever being read as options.
        return Done(await RunCheckedAsync(workspacePath, command, arguments, cancellationToken));
    }

    /// <summary>
    /// Parses <c>git remote --verbose</c>: a <c>name&lt;TAB&gt;url (fetch)</c> and a
    /// <c>name&lt;TAB&gt;url (push)</c> line per remote.
    /// </summary>
    internal static IReadOnlyList<GitRemote> ParseRemotes(string output)
    {
        var fetch = new Dictionary<string, string>(StringComparer.Ordinal);
        var push = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = line.IndexOf('\t');
            if (tab <= 0)
            {
                continue;
            }

            var name = line[..tab];
            var rest = line[(tab + 1)..];
            if (rest.EndsWith(" (fetch)", StringComparison.Ordinal))
            {
                fetch[name] = rest[..^" (fetch)".Length];
            }
            else if (rest.EndsWith(" (push)", StringComparison.Ordinal))
            {
                push[name] = rest[..^" (push)".Length];
            }
        }

        return fetch.Keys
            .Union(push.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(name =>
            {
                var fetchUrl = fetch.GetValueOrDefault(name) ?? push.GetValueOrDefault(name) ?? string.Empty;
                return new GitRemote(name, fetchUrl, push.GetValueOrDefault(name) ?? fetchUrl);
            })
            .ToList();
    }

    public async Task<Result<IReadOnlyList<GitCommitInfo>>> GetLogAsync(
        string workspacePath,
        int skip,
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var head = await GetHeadAsync(workspacePath, cancellationToken);
        if (head.IsFailure)
        {
            return head.Error!;
        }

        if (head.Value.Length == 0)
        {
            // A branch with no commits yet.
            return Result<IReadOnlyList<GitCommitInfo>>.Success([]);
        }

        var log = await RunCheckedAsync(
            workspacePath,
            "log",
            [
                "log",
                "--no-show-signature",
                "--no-color",
                $"--format={CommitLog.Format}{CommitLog.RecordSeparator}",
                $"--skip={Math.Max(0, skip)}",
                $"--max-count={Math.Max(0, maxCount)}",
                "HEAD",
                "--",
                ".",
                ExcludeLocalFolder,
            ],
            cancellationToken);
        if (log.IsFailure)
        {
            return log.Error!;
        }

        return Result<IReadOnlyList<GitCommitInfo>>.Success(CommitLog.ParseLog(log.Value.StandardOutput));
    }

    public async Task<Result<GitCommitDetails>> GetCommitAsync(
        string workspacePath,
        string commitId,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var id = await ResolveCommitAsync(workspacePath, commitId, cancellationToken);
        if (id.IsFailure)
        {
            return id.Error!;
        }

        var show = await RunCheckedAsync(
            workspacePath,
            "show",
            ["show", "--no-show-signature", "--no-color", "--no-patch", $"--format={CommitLog.Format}{CommitLog.FieldSeparator}%b", id.Value],
            cancellationToken);
        if (show.IsFailure)
        {
            return show.Error!;
        }

        var (commit, body) = CommitLog.ParseCommit(show.Value.StandardOutput);

        // Compared with the first parent, like most git tools show a merge. --relative limits the
        // diff to the workspace folder and makes its paths relative to it.
        List<string> diffArguments = ["diff-tree", "-r", "-z", "--no-commit-id", "--name-status", "-M", "--relative"];
        if (commit.FirstParentId is { } parent)
        {
            diffArguments.AddRange([parent, commit.Id]);
        }
        else
        {
            diffArguments.AddRange(["--root", commit.Id]);
        }

        var diff = await RunCheckedAsync(workspacePath, "diff-tree", diffArguments, cancellationToken);
        if (diff.IsFailure)
        {
            return diff.Error!;
        }

        var files = CommitLog.ParseNameStatus(diff.Value.StandardOutput)
            .Where(f => !IsLocalFolder(f.Path))
            .ToList();
        return new GitCommitDetails(commit, body, files);
    }

    public async Task<Result<string?>> ReadFileAtCommitAsync(
        string workspacePath,
        string commitId,
        string path,
        CancellationToken cancellationToken = default)
    {
        if (!IsSafeRelativePath(path) || IsLocalFolder(path))
        {
            return Result<string?>.Success(null);
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var id = await ResolveCommitAsync(workspacePath, commitId, cancellationToken);
        if (id.IsFailure)
        {
            return id.Error!;
        }

        // "./" makes the path relative to the working directory (the workspace) instead of the repository root.
        var result = await RunAsync(workspacePath, ["show", "--no-textconv", $"{id.Value}:./{path}"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        return Result<string?>.Success(result.Value.Succeeded ? result.Value.StandardOutput : null);
    }

    /// <summary>
    /// The full id of a commit given as a (possibly abbreviated) hexadecimal id. Anything else,
    /// including ref names and options, is reported as not found.
    /// </summary>
    private async Task<Result<string>> ResolveCommitAsync(string workspacePath, string commitId, CancellationToken cancellationToken)
    {
        if (commitId.Length is < 4 or > 64 || !commitId.All(char.IsAsciiHexDigit))
        {
            return GitErrors.CommitNotFound(commitId);
        }

        var result = await RunAsync(workspacePath, ["rev-parse", "--quiet", "--verify", commitId + "^{commit}"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        return result.Value.Succeeded
            ? result.Value.StandardOutput.Trim()
            : GitErrors.CommitNotFound(commitId);
    }

    private static bool IsLocalFolder(string path) =>
        path == ".dynpost" || path.StartsWith(".dynpost/", StringComparison.Ordinal);

    /// <summary>
    /// One version of a conflicted file from the index: stage 1 is the common ancestor, 2 the
    /// current branch, 3 the incoming branch. <c>null</c> when that side has no such file.
    /// </summary>
    private async Task<Result<string?>> ReadStageAsync(string workspacePath, string path, int stage, CancellationToken cancellationToken)
    {
        // "./" makes the path relative to the working directory (the workspace) instead of the repository root.
        var result = await RunAsync(workspacePath, ["show", $":{stage}:./{path}"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        return Result<string?>.Success(result.Value.Succeeded ? result.Value.StandardOutput : null);
    }

    /// <summary>git's proposed merge commit message, without its comment lines; <c>null</c> if there is none.</summary>
    private async Task<Result<string?>> ReadMergeMessageAsync(string workspacePath, CancellationToken cancellationToken)
    {
        var gitPath = await RunCheckedAsync(workspacePath, "rev-parse", ["rev-parse", "--git-path", "MERGE_MSG"], cancellationToken);
        if (gitPath.IsFailure)
        {
            return gitPath.Error!;
        }

        var file = Path.Combine(workspacePath, gitPath.Value.StandardOutput.TrimEnd('\r', '\n'));
        try
        {
            if (!File.Exists(file))
            {
                return Result<string?>.Success(null);
            }

            var lines = (await File.ReadAllLinesAsync(file, cancellationToken)).Where(line => !line.StartsWith('#'));
            var message = string.Join('\n', lines).Trim();
            return Result<string?>.Success(message.Length == 0 ? null : message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The message is only a suggestion; the merge can be committed without it.
            return Result<string?>.Success(null);
        }
    }

    private static Result<Unit> Done(Result<GitCommandResult> result) =>
        result.IsFailure ? Result<Unit>.Failure(result.Error!) : Result<Unit>.Success(Unit.Value);

    /// <summary>Stages the files of the pathspecs (none to stage when they only exclude the local folder).</summary>
    private async Task<Result<Unit>> AddAsync(string workspacePath, List<string> pathspecs, CancellationToken cancellationToken)
    {
        if (!pathspecs.Any(p => p != ExcludeLocalFolder))
        {
            return Unit.Value;
        }

        // git add refuses any pathspec that names an ignored path, the exclusion included, so it is
        // only passed when it is needed: when the folder is not git-ignored already.
        var ignored = await IsLocalFolderIgnoredAsync(workspacePath, cancellationToken);
        if (ignored.IsFailure)
        {
            return ignored.Error!;
        }

        var addPathspecs = ignored.Value ? pathspecs.Where(p => p != ExcludeLocalFolder).ToList() : pathspecs;
        var add = await RunCheckedAsync(workspacePath, "add", ["add", "--all", "--", .. addPathspecs], cancellationToken);
        return add.IsFailure ? add.Error! : Unit.Value;
    }

    /// <summary>What a commit that isn't a merge commits: the selected paths, or everything.</summary>
    private static List<string> SelectedPathspecs(IReadOnlyList<string>? paths, List<string> pathspecs) =>
        paths is null ? pathspecs : [.. paths.Select(p => ":(literal)" + p), ExcludeLocalFolder];

    /// <summary>Defense in depth: a workspace-relative path that can't leave the workspace.</summary>
    private static bool IsSafeRelativePath(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && !Path.IsPathRooted(path)
        && !path.Replace('\\', '/').Split('/').Any(segment => segment is "" or "." or "..");

    public async Task<Result<string>> CommitAsync(
        string workspacePath,
        CommitMessage message,
        IReadOnlyList<string>? paths,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var merging = await IsMergingAsync(workspacePath, cancellationToken);
        if (merging.IsFailure)
        {
            return merging.Error!;
        }

        if (merging.Value && paths is not null)
        {
            return GitErrors.PartialCommitDuringMerge();
        }

        // Local-only files that stopped being tracked are staged deletions of ignored files that
        // are still on disk. git add refuses to name them, so only their staged deletion is
        // committed (see CommitStagedAsync).
        var untracked = await GetUntrackedLocalFilesAsync(workspacePath, cancellationToken);
        if (untracked.IsFailure)
        {
            return untracked.Error!;
        }

        var removals = paths is null
            ? untracked.Value
            : untracked.Value.Where(p => paths.Contains(p, StringComparer.Ordinal)).ToList();

        // Literal pathspecs, so file names are never read as glob patterns.
        List<string> pathspecs = paths is null
            ? [".", ExcludeLocalFolder]
            : [.. paths.Where(p => !removals.Contains(p, StringComparer.Ordinal)).Select(p => ":(literal)" + p), ExcludeLocalFolder];

        var staged = await AddAsync(workspacePath, pathspecs, cancellationToken);
        if (staged.IsFailure)
        {
            return staged.Error!;
        }

        // A merge commit must include the whole index (where removals are already staged).
        // Otherwise only the selected paths are committed, leaving anything else the user staged
        // untouched. The removals are named too: their deletion is already staged.
        var committed = merging.Value
            ? (await RunCheckedAsync(workspacePath, "commit", ["commit", "--message", message.Value], cancellationToken)).Map(_ => Unit.Value)
            : await CommitStagedAsync(workspacePath, message, SelectedPathspecs(paths, pathspecs), cancellationToken);
        if (committed.IsFailure)
        {
            return committed.Error!;
        }

        var head = await RunCheckedAsync(workspacePath, "rev-parse", ["rev-parse", "HEAD"], cancellationToken);
        if (head.IsFailure)
        {
            return head.Error!;
        }

        return head.Value.StandardOutput.Trim();
    }

    public async Task<Result<string>> CommitIndexAsync(
        string workspacePath,
        CommitMessage message,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var merging = await IsMergingAsync(workspacePath, cancellationToken);
        if (merging.IsFailure)
        {
            return merging.Error!;
        }

        if (merging.Value)
        {
            // A merge commit records the whole index.
            return GitErrors.PartialCommitDuringMerge();
        }

        var committed = await CommitStagedAsync(workspacePath, message, [".", ExcludeLocalFolder], cancellationToken);
        if (committed.IsFailure)
        {
            return committed.Error!;
        }

        var head = await RunCheckedAsync(workspacePath, "rev-parse", ["rev-parse", "HEAD"], cancellationToken);
        if (head.IsFailure)
        {
            return head.Error!;
        }

        return head.Value.StandardOutput.Trim();
    }

    public async Task<Result<Unit>> StageAsync(
        string workspacePath,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        var invalid = InvalidWorkspacePath(paths);
        if (invalid is not null)
        {
            return invalid;
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // Literal pathspecs, so file names are never read as glob patterns.
        return await AddAsync(workspacePath, [.. paths.Select(p => ":(literal)" + p), ExcludeLocalFolder], cancellationToken);
    }

    public async Task<Result<Unit>> UnstageAsync(
        string workspacePath,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        var invalid = InvalidWorkspacePath(paths);
        if (invalid is not null)
        {
            return invalid;
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        if (paths.Count == 0)
        {
            return Unit.Value;
        }

        var head = await GetHeadAsync(workspacePath, cancellationToken);
        if (head.IsFailure)
        {
            return head.Error!;
        }

        var pathspecs = paths.Select(p => ":(literal)" + p).ToList();
        // Before the first commit there is no HEAD to reset to: the entries leave the index.
        return Done(head.Value.Length == 0
            ? await RunCheckedAsync(
                workspacePath,
                "rm",
                ["rm", "--cached", "--quiet", "-r", "--ignore-unmatch", "--", .. pathspecs],
                cancellationToken)
            : await RunCheckedAsync(
                workspacePath,
                "reset",
                ["reset", "--quiet", "HEAD", "--", .. pathspecs],
                cancellationToken));
    }

    /// <summary>The error for the first path that isn't a plain workspace file, or <c>null</c>.</summary>
    private static Error? InvalidWorkspacePath(IReadOnlyList<string> paths) =>
        paths.FirstOrDefault(p => !IsSafeRelativePath(p) || IsLocalFolder(p)) is { } path
            ? new Error(ErrorCodes.InvalidPath, $"'{path}' is not a workspace file.")
            : null;

    public async Task<Result<Unit>> StopTrackingAsync(string workspacePath, string path, CancellationToken cancellationToken = default)
    {
        if (!IsSafeRelativePath(path) || IsLocalFolder(path))
        {
            return new Error(ErrorCodes.InvalidPath, $"'{path}' is not a workspace file.");
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // --cached keeps the file on disk; --force drops staged content that differs from both
        // the file and HEAD, which only lived in the index.
        return Done(await RunCheckedAsync(
            workspacePath,
            "rm",
            ["rm", "--cached", "--force", "--quiet", "--ignore-unmatch", "--", ":(literal)" + path],
            cancellationToken));
    }

    public async Task<Result<bool>> MoveTrackedFolderAsync(
        string workspacePath,
        string from,
        string to,
        CancellationToken cancellationToken = default)
    {
        if (!IsSafeRelativePath(from) || IsLocalFolder(from) || !IsSafeRelativePath(to) || IsLocalFolder(to))
        {
            return new Error(ErrorCodes.InvalidPath, $"'{from}' is not a workspace folder.");
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!.Code == GitErrors.NotARepositoryCode ? false : prefix.Error!;
        }

        var tracked = await RunCheckedAsync(
            workspacePath,
            "ls-files",
            ["ls-files", "-z", "--", ":(literal)" + from],
            cancellationToken);
        if (tracked.IsFailure)
        {
            return tracked.Error!;
        }

        if (tracked.Value.StandardOutput.Length == 0)
        {
            return false;
        }

        // Through a temporary name: a rename that only changes case is the same path on a
        // case-insensitive file system, which git mv refuses or mishandles there.
        var temporary = $"{from}.{Guid.NewGuid():N}";
        var first = await RunCheckedAsync(workspacePath, "mv", ["mv", "--", from, temporary], cancellationToken);
        if (first.IsFailure)
        {
            return first.Error!;
        }

        var second = await RunCheckedAsync(workspacePath, "mv", ["mv", "--", temporary, to], cancellationToken);
        if (second.IsFailure)
        {
            await RunAsync(workspacePath, ["mv", "--", temporary, from], cancellationToken);
            return second.Error!;
        }

        return true;
    }

    public async Task<Result<Unit>> RestoreTrackingAsync(string workspacePath, string path, CancellationToken cancellationToken = default)
    {
        if (!IsSafeRelativePath(path) || IsLocalFolder(path))
        {
            return new Error(ErrorCodes.InvalidPath, $"'{path}' is not a workspace file.");
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var head = await GetHeadAsync(workspacePath, cancellationToken);
        if (head.IsFailure || head.Value.Length == 0)
        {
            // Nothing is committed yet, so there is no index entry to restore.
            return head.IsFailure ? head.Error! : Unit.Value;
        }

        return Done(await RunCheckedAsync(
            workspacePath,
            "reset",
            ["reset", "--quiet", "HEAD", "--", ":(literal)" + path],
            cancellationToken));
    }

    /// <summary>
    /// Workspace files whose deletion is staged although they are still on disk and git-ignored:
    /// local-only files that stopped being tracked (<see cref="StopTrackingAsync"/>).
    /// </summary>
    private async Task<Result<IReadOnlyList<string>>> GetUntrackedLocalFilesAsync(string workspacePath, CancellationToken cancellationToken)
    {
        var head = await GetHeadAsync(workspacePath, cancellationToken);
        if (head.IsFailure || head.Value.Length == 0)
        {
            return head.IsFailure ? head.Error! : Result<IReadOnlyList<string>>.Success([]);
        }

        var deleted = await RunCheckedAsync(
            workspacePath,
            "diff",
            ["diff", "--cached", "--name-only", "--no-renames", "--diff-filter=D", "-z", "--relative", "HEAD", "--", "."],
            cancellationToken);
        if (deleted.IsFailure)
        {
            return deleted.Error!;
        }

        var onDisk = deleted.Value.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !IsLocalFolder(p) && IsSafeRelativePath(p) && File.Exists(Path.Combine(workspacePath, p)))
            .ToList();
        if (onDisk.Count == 0)
        {
            return onDisk;
        }

        // The old name of a rename that only changes case finds the new file on a case-insensitive
        // file system; it is a rename, not a file that stopped being tracked.
        var indexed = await RunCheckedAsync(workspacePath, "ls-files", ["ls-files", "-z", "--", "."], cancellationToken);
        if (indexed.IsFailure)
        {
            return indexed.Error!;
        }

        var tracked = indexed.Value.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        onDisk.RemoveAll(tracked.Contains);
        if (onDisk.Count == 0)
        {
            return onDisk;
        }

        // One check per path: they are few, and the exit code needs no parsing of quoted names.
        var ignored = new List<string>();
        foreach (var path in onDisk)
        {
            // Exit code 0: ignored; 1: not ignored; anything else is an error.
            var check = await RunAsync(workspacePath, ["check-ignore", "--quiet", "--", path], cancellationToken);
            if (check.IsFailure)
            {
                return check.Error!;
            }

            switch (check.Value.ExitCode)
            {
                case 0:
                    ignored.Add(path);
                    break;
                case 1:
                    break;
                default:
                    return GitFailure.Classify("check-ignore", Details(check.Value));
            }
        }

        return ignored;
    }

    /// <summary>
    /// Commits what the index holds for <paramref name="pathspecs"/>, and nothing else the user
    /// staged, like <c>commit --only</c> does: through a temporary index that starts from HEAD and
    /// takes those paths' entries from the real index. Unlike <c>commit --only</c>, which reads the
    /// paths from the working tree again, this keeps what git staged that the working tree can't
    /// show: a rename that only changes case on a case-insensitive file system (where the old
    /// name still finds the file, so it would be kept and the commit would be empty), and the
    /// removal of a local-only file that is still on disk (which would be tracked again).
    /// </summary>
    private async Task<Result<Unit>> CommitStagedAsync(
        string workspacePath,
        CommitMessage message,
        IReadOnlyList<string> pathspecs,
        CancellationToken cancellationToken)
    {
        var head = await GetHeadAsync(workspacePath, cancellationToken);
        if (head.IsFailure)
        {
            return head.Error!;
        }

        // update-index --index-info lines, with paths relative to the repository root.
        string entries;
        if (head.Value.Length == 0)
        {
            // No commit yet: every staged entry is new. ls-files --stage prints a format
            // --index-info reads as it is.
            var staged = await RunCheckedAsync(
                workspacePath,
                "ls-files",
                ["ls-files", "--stage", "--full-name", "-z", "--", .. pathspecs],
                cancellationToken);
            if (staged.IsFailure)
            {
                return staged.Error!;
            }

            entries = staged.Value.StandardOutput;
        }
        else
        {
            var diff = await RunCheckedAsync(
                workspacePath,
                "diff-index",
                ["diff-index", "--cached", "--no-renames", "-z", "HEAD", "--", .. pathspecs],
                cancellationToken);
            if (diff.IsFailure)
            {
                return diff.Error!;
            }

            entries = StagedEntries(diff.Value.StandardOutput);
        }

        var indexFile = Path.Combine(Path.GetTempPath(), $"dynpost-index-{Guid.NewGuid():N}");
        var environment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = indexFile };
        try
        {
            if (head.Value.Length > 0)
            {
                var read = await RunCheckedAsync(workspacePath, "read-tree", ["read-tree", "HEAD"], cancellationToken, environment);
                if (read.IsFailure)
                {
                    return read.Error!;
                }
            }

            if (entries.Length > 0)
            {
                var update = await RunCheckedAsync(
                    workspacePath,
                    "update-index",
                    ["update-index", "-z", "--index-info"],
                    cancellationToken,
                    environment,
                    entries);
                if (update.IsFailure)
                {
                    return update.Error!;
                }
            }

            return Done(await RunCheckedAsync(workspacePath, "commit", ["commit", "--message", message.Value], cancellationToken, environment));
        }
        finally
        {
            try
            {
                File.Delete(indexFile);
                File.Delete(indexFile + ".lock");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A leftover temporary file is harmless.
            }
        }
    }

    /// <summary>
    /// Turns <c>git diff-index --cached -z</c> output (<c>:oldmode newmode oldsha newsha status</c>,
    /// then the path) into <c>update-index -z --index-info</c> lines giving each path its staged
    /// entry; a deleted path has mode 0, which removes it. Unmerged paths are left as in HEAD.
    /// </summary>
    internal static string StagedEntries(string diffIndexOutput)
    {
        var records = diffIndexOutput.Split('\0');
        var entries = new StringBuilder();
        for (var i = 0; i + 1 < records.Length; i += 2)
        {
            var fields = records[i].TrimStart(':').Split(' ');
            if (fields.Length < 5 || fields[4].StartsWith('U'))
            {
                continue;
            }

            entries.Append(fields[1]).Append(' ').Append(fields[3]).Append('\t').Append(records[i + 1]).Append('\0');
        }

        return entries.ToString();
    }

    public async Task<Result<Unit>> DiscardChangesAsync(
        string workspacePath,
        IReadOnlyList<GitChange> changes,
        CancellationToken cancellationToken = default)
    {
        var unsafePath = changes
            .SelectMany(c => c.OriginalPath is null ? [c.Path] : new[] { c.Path, c.OriginalPath })
            .FirstOrDefault(p => !IsSafeRelativePath(p));
        if (unsafePath is not null)
        {
            return GitErrors.FileNotChanged(unsafePath);
        }

        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        static string Literal(string path) => ":(literal)" + path;

        // A partly staged file keeps what is staged: only its working tree goes back to the index.
        var partlyStaged = changes.Where(c => c.Index == GitIndexState.PartlyStaged).ToList();
        var toIndex = await RunForPathsAsync(
            workspacePath,
            "restore",
            ["restore", "--worktree"],
            partlyStaged.Select(c => Literal(c.Path)).ToList(),
            cancellationToken);
        if (toIndex.IsFailure)
        {
            return toIndex;
        }

        changes = changes.Where(c => c.Index != GitIndexState.PartlyStaged).ToList();
        var untracked = changes.Where(c => c.Status == GitFileStatus.Untracked).Select(c => Literal(c.Path)).ToList();
        // New files are not in HEAD, so they are removed from the index and the disk instead of restored.
        var added = changes
            .Where(c => c.Status is GitFileStatus.Added or GitFileStatus.Renamed)
            .Select(c => Literal(c.Path))
            .ToList();
        var restored = changes
            .Where(c => c.Status is GitFileStatus.Modified or GitFileStatus.Deleted)
            .Select(c => Literal(c.Path))
            .Concat(changes.Where(c => c.Status == GitFileStatus.Renamed && c.OriginalPath is not null).Select(c => Literal(c.OriginalPath!)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var removed = await RunForPathsAsync(workspacePath, "rm", ["rm", "--quiet", "--force"], added, cancellationToken);
        if (removed.IsFailure)
        {
            return removed;
        }

        var restoredFiles = await RunForPathsAsync(
            workspacePath,
            "restore",
            ["restore", "--source=HEAD", "--staged", "--worktree"],
            restored,
            cancellationToken);
        if (restoredFiles.IsFailure)
        {
            return restoredFiles;
        }

        return await RunForPathsAsync(workspacePath, "clean", ["clean", "--force", "--quiet", "-d", "-x"], untracked, cancellationToken);
    }

    /// <summary>Runs a git command on the paths, unless there are none.</summary>
    private async Task<Result<Unit>> RunForPathsAsync(
        string workspacePath,
        string name,
        IReadOnlyList<string> command,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            return Unit.Value;
        }

        var run = await RunCheckedAsync(workspacePath, name, [.. command, "--", .. paths], cancellationToken);
        return run.IsFailure ? run.Error! : Unit.Value;
    }

    public async Task<Result<PullOutcome>> PullAsync(
        string workspacePath,
        bool allowUnrelatedHistories = false,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var headBefore = await GetHeadAsync(workspacePath, cancellationToken);
        if (headBefore.IsFailure)
        {
            return headBefore.Error!;
        }

        // Always merge: rebasing would rewrite the user's local commits. --prune drops
        // remote-tracking branches deleted on the remote, as a fetch does.
        List<string> arguments = ["pull", "--no-rebase", "--no-edit", "--prune"];
        if (allowUnrelatedHistories)
        {
            arguments.Add("--allow-unrelated-histories");
        }

        var pull = await RunAsync(
            workspacePath,
            GitCredentialOverride.Arguments(arguments, credentials),
            cancellationToken,
            GitCredentialOverride.Environment(credentials));
        if (pull.IsFailure)
        {
            return pull.Error!;
        }

        if (!pull.Value.Succeeded)
        {
            var conflicts = await RunAsync(
                workspacePath,
                ["diff", "--name-only", "--diff-filter=U", "-z"],
                cancellationToken);
            if (conflicts.IsFailure)
            {
                return conflicts.Error!;
            }

            if (conflicts.Value.Succeeded && conflicts.Value.StandardOutput.Length > 0)
            {
                await ApproveAsync(workspacePath, credentials, cancellationToken);
                return PullOutcome.Conflicted;
            }

            return GitFailure.Classify("pull", Details(pull.Value));
        }

        var headAfter = await GetHeadAsync(workspacePath, cancellationToken);
        if (headAfter.IsFailure)
        {
            return headAfter.Error!;
        }

        await ApproveAsync(workspacePath, credentials, cancellationToken);
        return headAfter.Value == headBefore.Value ? PullOutcome.UpToDate : PullOutcome.Updated;
    }

    public async Task<Result<Unit>> PushAsync(
        string workspacePath,
        bool setUpstream,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        List<string> arguments = ["push", "--porcelain"];
        if (setUpstream)
        {
            var remote = await GetDefaultRemoteAsync(workspacePath, cancellationToken);
            if (remote.IsFailure)
            {
                return remote.Error!;
            }

            arguments.AddRange(["--set-upstream", remote.Value, "HEAD"]);
        }
        else
        {
            var target = await GetPushTargetAsync(workspacePath, cancellationToken);
            if (target.IsFailure)
            {
                return target.Error!;
            }

            if (target.Value is var (remoteName, mergeRef))
            {
                arguments.AddRange([remoteName, "HEAD:" + mergeRef]);
            }
        }

        var push = await RunAsync(
            workspacePath,
            GitCredentialOverride.Arguments(arguments, credentials),
            cancellationToken,
            GitCredentialOverride.Environment(credentials));
        if (push.IsFailure)
        {
            return push.Error!;
        }

        // With --porcelain, each ref is reported on stdout; '!' marks a rejected ref.
        var rejected = push.Value.StandardOutput
            .Split('\n')
            .Where(line => line.StartsWith('!'))
            .ToList();
        if (rejected.Count > 0)
        {
            // The remote signed the user in and only refused the update (it has commits this clone
            // lacks): the credentials work, so save them for the fetch and pull that come next.
            await ApproveAsync(workspacePath, credentials, cancellationToken);
            return GitErrors.PushRejected(string.Join('\n', rejected));
        }

        if (!push.Value.Succeeded)
        {
            return GitFailure.Classify("push", Details(push.Value));
        }

        await ApproveAsync(workspacePath, credentials, cancellationToken);
        return Unit.Value;
    }

    /// <summary>
    /// Where a plain <c>git push</c> of a branch with an upstream should go: its upstream branch, even
    /// when it is named differently from the local one (which <c>push.default=simple</c> refuses) or
    /// was deleted on the remote. <c>null</c> leaves it to git: when the user configured a separate
    /// push remote, or the upstream is a local branch.
    /// </summary>
    private async Task<Result<(string Remote, string MergeRef)?>> GetPushTargetAsync(
        string workspacePath,
        CancellationToken cancellationToken)
    {
        var branch = await RunAsync(workspacePath, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken);
        if (branch.IsFailure)
        {
            return branch.Error!;
        }

        if (!branch.Value.Succeeded)
        {
            return Result<(string, string)?>.Success(null);
        }

        var name = branch.Value.StandardOutput.Trim();
        var remote = await ReadConfigAsync(workspacePath, $"branch.{name}.remote", cancellationToken);
        var merge = await ReadConfigAsync(workspacePath, $"branch.{name}.merge", cancellationToken);
        var pushRemote = await ReadConfigAsync(workspacePath, $"branch.{name}.pushRemote", cancellationToken);
        var pushDefault = await ReadConfigAsync(workspacePath, "remote.pushDefault", cancellationToken);
        foreach (var read in new[] { remote, merge, pushRemote, pushDefault })
        {
            if (read.IsFailure)
            {
                return read.Error!;
            }
        }

        if (remote.Value is not { Length: > 0 } remoteName
            || remoteName == "."
            || merge.Value is not { } mergeRef
            || !mergeRef.StartsWith("refs/heads/", StringComparison.Ordinal)
            || pushRemote.Value is not null
            || pushDefault.Value is not null)
        {
            return Result<(string, string)?>.Success(null);
        }

        return Result<(string, string)?>.Success((remoteName, mergeRef));
    }

    /// <summary>A git configuration value as git resolves it for the workspace, or <c>null</c> when it is not set.</summary>
    private async Task<Result<string?>> ReadConfigAsync(string workspacePath, string key, CancellationToken cancellationToken)
    {
        var result = await RunAsync(workspacePath, ["config", "--get", key], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        // Exit code 1 means the key is not set.
        if (result.Value.ExitCode == 1)
        {
            return Result<string?>.Success(null);
        }

        if (!result.Value.Succeeded)
        {
            return GitFailure.Classify("config", Details(result.Value));
        }

        var value = result.Value.StandardOutput.TrimEnd('\r', '\n');
        return Result<string?>.Success(value);
    }

    public async Task<Result<Unit>> FetchAsync(
        string workspacePath,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        // --prune drops remote-tracking branches deleted on the remote, so a deleted upstream shows up.
        var fetch = await RunCheckedAsync(
            workspacePath,
            "fetch",
            GitCredentialOverride.Arguments(["fetch", "--all", "--prune", "--quiet"], credentials),
            cancellationToken,
            GitCredentialOverride.Environment(credentials));
        if (fetch.IsFailure)
        {
            return fetch.Error!;
        }

        await ApproveAsync(workspacePath, credentials, cancellationToken);
        return Unit.Value;
    }

    public async Task<Result<bool>> TrackRemoteBranchAsync(
        string workspacePath,
        string branch,
        GitCredentials? credentials = null,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var remote = await GetDefaultRemoteAsync(workspacePath, cancellationToken);
        if (remote.IsFailure)
        {
            return remote.Error!;
        }

        var fetch = await RunCheckedAsync(
            workspacePath,
            "fetch",
            GitCredentialOverride.Arguments(["fetch", "--quiet", "--prune", "--", remote.Value], credentials),
            cancellationToken,
            GitCredentialOverride.Environment(credentials));
        if (fetch.IsFailure)
        {
            return fetch.Error!;
        }

        await ApproveAsync(workspacePath, credentials, cancellationToken);

        var exists = await RunAsync(
            workspacePath,
            ["rev-parse", "--quiet", "--verify", $"refs/remotes/{remote.Value}/{branch}^{{commit}}"],
            cancellationToken);
        if (exists.IsFailure)
        {
            return exists.Error!;
        }

        if (!exists.Value.Succeeded)
        {
            return false;
        }

        // Set directly rather than with "git branch --set-upstream-to", which needs the branch to
        // have a commit: a new, empty repository can start from the remote's branch.
        var setRemote = await RunCheckedAsync(workspacePath, "config", ["config", $"branch.{branch}.remote", remote.Value], cancellationToken);
        if (setRemote.IsFailure)
        {
            return setRemote.Error!;
        }

        var setMerge = await RunCheckedAsync(workspacePath, "config", ["config", $"branch.{branch}.merge", $"refs/heads/{branch}"], cancellationToken);
        if (setMerge.IsFailure)
        {
            return setMerge.Error!;
        }

        return true;
    }

    public async Task<Result<GitIdentitySettings>> GetIdentityAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        var name = await ReadConfigAsync(workspacePath, "user.name", cancellationToken);
        if (name.IsFailure)
        {
            return name.Error!;
        }

        var email = await ReadConfigAsync(workspacePath, "user.email", cancellationToken);
        if (email.IsFailure)
        {
            return email.Error!;
        }

        static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return new GitIdentitySettings(NonBlank(name.Value), NonBlank(email.Value));
    }

    public async Task<Result<Unit>> SetIdentityAsync(
        string workspacePath,
        GitIdentity identity,
        bool global,
        CancellationToken cancellationToken = default)
    {
        var prefix = await GetWorkspacePrefixAsync(workspacePath, cancellationToken);
        if (prefix.IsFailure)
        {
            return prefix.Error!;
        }

        string[] scope = global ? ["--global"] : ["--local"];
        var name = await RunCheckedAsync(workspacePath, "config", ["config", .. scope, "user.name", identity.Name], cancellationToken);
        if (name.IsFailure)
        {
            return name.Error!;
        }

        return Done(await RunCheckedAsync(workspacePath, "config", ["config", .. scope, "user.email", identity.Email], cancellationToken));
    }

    /// <summary>
    /// Checks that the workspace is inside a work tree and returns its path relative to the
    /// repository root, with a trailing <c>/</c> (empty at the root).
    /// </summary>
    private async Task<Result<string>> GetWorkspacePrefixAsync(string workspacePath, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(workspacePath))
        {
            return GitErrors.WorkspaceNotFound(workspacePath);
        }

        var result = await RunAsync(workspacePath, ["rev-parse", "--show-prefix"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        if (!result.Value.Succeeded)
        {
            var notARepository = result.Value.StandardError.Contains(
                "not a git repository",
                StringComparison.OrdinalIgnoreCase);
            return notARepository
                ? GitErrors.NotARepository(workspacePath)
                : GitFailure.Classify("rev-parse", result.Value.StandardError);
        }

        return result.Value.StandardOutput.TrimEnd('\r', '\n');
    }

    /// <summary>Whether git ignores the workspace's <c>.dynpost/</c> folder (its <c>.gitignore</c> entry is in place).</summary>
    private async Task<Result<bool>> IsLocalFolderIgnoredAsync(string workspacePath, CancellationToken cancellationToken)
    {
        // Exit code 0: ignored; 1: not ignored; anything else is an error.
        var result = await RunAsync(workspacePath, ["check-ignore", "--quiet", "--", ".dynpost"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        return result.Value.ExitCode switch
        {
            0 => true,
            1 => false,
            _ => GitFailure.Classify("check-ignore", Details(result.Value)),
        };
    }

    private async Task<Result<bool>> IsMergingAsync(string workspacePath, CancellationToken cancellationToken)
    {
        var result = await RunAsync(workspacePath, ["rev-parse", "--quiet", "--verify", "MERGE_HEAD"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        return result.Value.Succeeded;
    }

    /// <summary>The commit HEAD points to, or an empty string on a branch with no commits yet.</summary>
    private async Task<Result<string>> GetHeadAsync(string workspacePath, CancellationToken cancellationToken)
    {
        var result = await RunAsync(workspacePath, ["rev-parse", "--quiet", "--verify", "HEAD"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        return result.Value.Succeeded ? result.Value.StandardOutput.Trim() : string.Empty;
    }

    /// <summary>The remote to publish a new branch to: <c>origin</c>, or the only remote.</summary>
    private async Task<Result<string>> GetDefaultRemoteAsync(string workspacePath, CancellationToken cancellationToken)
    {
        var result = await RunCheckedAsync(workspacePath, "remote", ["remote"], cancellationToken);
        if (result.IsFailure)
        {
            return result.Error!;
        }

        var remotes = result.Value.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (remotes.Contains("origin", StringComparer.Ordinal))
        {
            return "origin";
        }

        return remotes.Length switch
        {
            1 => remotes[0],
            0 => GitErrors.NoRemote(),
            _ => GitErrors.AmbiguousRemote(),
        };
    }

    /// <summary>
    /// Best effort: offers credentials that just worked to the user's credential helpers
    /// (<c>git credential approve</c>), so later commands, in Dynpost or a terminal, sign in by
    /// themselves. Without a helper that saves logins, git keeps nothing.
    /// </summary>
    private async Task ApproveAsync(string workingDirectory, GitCredentials? credentials, CancellationToken cancellationToken)
    {
        if (credentials is null)
        {
            return;
        }

        try
        {
            await _runner.RunAsync(
                workingDirectory,
                ["credential", "approve"],
                cancellationToken,
                input: GitCredentialOverride.ApproveInput(credentials));
        }
        catch (GitNotFoundException)
        {
            // The command that just ran found git; nothing to save otherwise.
        }
    }

    private async Task<Result<GitCommandResult>> RunCheckedAsync(
        string workspacePath,
        string command,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null,
        string? input = null)
    {
        var result = await RunAsync(workspacePath, arguments, cancellationToken, environment, input);
        if (result.IsSuccess && !result.Value.Succeeded)
        {
            return GitFailure.Classify(command, Details(result.Value));
        }

        return result;
    }

    /// <summary>
    /// Runs git. A command that fails because another git process (an editor, an IDE's background
    /// refresh) holds a lock is tried again after a short wait: git takes its locks before changing
    /// anything, so trying again is safe.
    /// </summary>
    private async Task<Result<GitCommandResult>> RunAsync(
        string workspacePath,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null,
        string? input = null)
    {
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var result = await _runner.RunAsync(workspacePath, arguments, cancellationToken, environment, input);
                if (result.Succeeded || attempt >= LockRetryDelays.Length || !GitFailure.IsLocked(result.StandardError))
                {
                    return result;
                }

                await Task.Delay(LockRetryDelays[attempt], cancellationToken);
            }
        }
        catch (GitNotFoundException)
        {
            return GitErrors.GitNotInstalled();
        }
    }

    /// <summary>What git printed about a failure; some commands report on stdout rather than stderr.</summary>
    private static string Details(GitCommandResult result) =>
        string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
}
