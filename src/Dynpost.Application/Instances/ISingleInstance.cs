namespace Dynpost.Application.Instances;

/// <summary>Tells the copies of the app one user runs at the same time apart, and lets a new one reach the first.</summary>
public interface ISingleInstance
{
    /// <summary>
    /// Makes this process the user's running instance until it ends. Returns <c>false</c> when
    /// another process already is; where that can't be told, this process may run.
    /// </summary>
    bool TryClaim();

    /// <summary>
    /// Asks the running instance to show its window, waiting a moment for it to answer. Returns
    /// whether it did: one that is just starting or closing may not.
    /// </summary>
    bool ShowRunning();

    /// <summary>
    /// Calls <paramref name="showRequested"/> (on a background thread) whenever another process
    /// asks this one to show its window. Does nothing unless this process is the running instance.
    /// </summary>
    void Listen(Action showRequested);
}
