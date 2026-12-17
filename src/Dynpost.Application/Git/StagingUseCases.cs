using Dynpost.Application.Common;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Git;

namespace Dynpost.Application.Git;

/// <summary>
/// Stages changes in git's index, ready for the next commit: the given files, or every change
/// that isn't fully staged yet when none are given.
/// </summary>
public sealed class StageChanges(IGitService git, CurrentWorkspace workspace)
{
    public Task<Result<GitStatus>> ExecuteAsync(
        IReadOnlyList<string>? paths,
        CancellationToken cancellationToken = default) =>
        Staging.RunAsync(
            git,
            workspace,
            paths,
            change => change.HasUnstagedChanges,
            (root, selected, ct) => git.StageAsync(root, selected, ct),
            cancellationToken);
}

/// <summary>
/// Takes changes out of git's index, keeping them in the working tree: the given files, or every
/// staged change when none are given.
/// </summary>
public sealed class UnstageChanges(IGitService git, CurrentWorkspace workspace)
{
    public Task<Result<GitStatus>> ExecuteAsync(
        IReadOnlyList<string>? paths,
        CancellationToken cancellationToken = default) =>
        Staging.RunAsync(
            git,
            workspace,
            paths,
            change => change.IsStaged,
            (root, selected, ct) => git.UnstageAsync(root, selected, ct),
            cancellationToken);
}

/// <summary>What staging and unstaging share: checking the paths against the current changes.</summary>
internal static class Staging
{
    public static async Task<Result<GitStatus>> RunAsync(
        IGitService git,
        CurrentWorkspace workspace,
        IReadOnlyList<string>? paths,
        Func<GitChange, bool> applies,
        Func<string, IReadOnlyList<string>, CancellationToken, Task<Result<Unit>>> change,
        CancellationToken cancellationToken)
    {
        var root = workspace.RequireRoot();
        if (root.IsFailure)
        {
            return root.Error!;
        }

        var before = await git.GetStatusAsync(root.Value, cancellationToken);
        if (before.IsFailure)
        {
            return before.Error!;
        }

        var status = before.Value;
        if (status.IsMerging)
        {
            return GitErrors.StagingDuringMerge();
        }

        // Only files git reports as changed can be staged, so a path can't point elsewhere.
        var changes = status.Changes
            .GroupBy(c => c.Path, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        List<GitChange> selected;
        if (paths is null || paths.Count == 0)
        {
            selected = status.Changes.Where(c => c.Status != GitFileStatus.Conflicted && applies(c)).ToList();
        }
        else
        {
            var distinct = paths.Distinct(StringComparer.Ordinal).ToList();
            var unchanged = distinct.Where(p => !changes.ContainsKey(p)).ToList();
            if (unchanged.Count > 0)
            {
                return GitErrors.PathsNotChanged(unchanged);
            }

            selected = distinct.Select(p => changes[p]).ToList();
            // A conflicted file is marked resolved from the conflict view, which checks its markers.
            var conflicted = selected.Where(c => c.Status == GitFileStatus.Conflicted).ToList();
            if (conflicted.Count > 0)
            {
                return GitErrors.UnresolvedConflicts(conflicted);
            }

            selected = selected.Where(applies).ToList();
        }

        if (selected.Count == 0)
        {
            return GitErrors.NothingToStage();
        }

        // A rename's original path goes with it, so its deletion is never staged or left on its own.
        var targets = selected
            .SelectMany(c => c.OriginalPath is null ? [c.Path] : new[] { c.Path, c.OriginalPath })
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var changed = await change(root.Value, targets, cancellationToken);
        if (changed.IsFailure)
        {
            return changed.Error!;
        }

        return await git.GetStatusAsync(root.Value, cancellationToken);
    }
}
