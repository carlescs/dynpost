namespace Dynpost.Domain.Git;

/// <summary>How much of a file's change is staged in git's index, ready for the next commit.</summary>
public enum GitIndexState
{
    /// <summary>Nothing is staged: the change is only in the working tree (or the file is conflicted).</summary>
    Unstaged,

    /// <summary>The whole change is staged: the working tree matches the index.</summary>
    Staged,

    /// <summary>Part of the change is staged and the working tree has more changes since.</summary>
    PartlyStaged,
}
