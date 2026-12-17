namespace Dynpost.Domain.Git;

/// <summary>A changed file, with its path relative to the workspace folder using <c>/</c> separators.</summary>
/// <param name="Path">The file's current path.</param>
/// <param name="Status">How the file changed.</param>
/// <param name="OriginalPath">For a rename inside the workspace, the path the file was renamed from.</param>
/// <param name="Index">How much of the change is staged in git's index.</param>
public sealed record GitChange(
    string Path,
    GitFileStatus Status,
    string? OriginalPath = null,
    GitIndexState Index = GitIndexState.Unstaged)
{
    /// <summary>Whether any of the change is staged.</summary>
    public bool IsStaged => Index != GitIndexState.Unstaged;

    /// <summary>Whether the working tree holds changes that are not staged.</summary>
    public bool HasUnstagedChanges => Index != GitIndexState.Staged;
}
