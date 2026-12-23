using Dynpost.Application.Settings;

namespace Dynpost.Application.Instances;

/// <summary>
/// Decides at startup whether this process may run. Unless the user allows several instances, a
/// second one shows the window of the one already running and ends.
/// </summary>
public sealed class ClaimInstance(IAppSettingsStore store, ISingleInstance instance)
{
    /// <summary>How often a running instance that doesn't answer is tried before running anyway.</summary>
    public const int MaxAttempts = 10;

    /// <returns>Whether this process should open its window; otherwise it should end.</returns>
    public bool Execute()
    {
        // Claimed even when several may run, so turning that off applies to the next start.
        if (instance.TryClaim() || store.Load().MultipleInstances == true)
        {
            return true;
        }

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            if (instance.ShowRunning())
            {
                return false;
            }

            // It may have been closing.
            if (instance.TryClaim())
            {
                return true;
            }
        }

        // The other instance hangs or can't be reached: a second window beats none at all.
        return true;
    }
}
