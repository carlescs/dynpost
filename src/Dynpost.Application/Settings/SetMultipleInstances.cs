using Dynpost.Application.Common;

namespace Dynpost.Application.Settings;

/// <summary>
/// Remembers whether several instances of the app may run at the same time. Each start reads it,
/// so the change applies the next time the app is started.
/// </summary>
public sealed class SetMultipleInstances(IAppSettingsStore store)
{
    public async Task<Result<AppSettingsDto>> ExecuteAsync(bool allowed, CancellationToken cancellationToken = default)
    {
        // Stored only when set, so the default leaves no trace in the settings file.
        bool? stored = allowed ? true : null;
        var saved = await store.UpdateAsync(
            settings => (settings.MultipleInstances ?? false) == allowed
                ? settings
                : settings with { MultipleInstances = stored },
            cancellationToken);
        return saved.IsSuccess ? AppSettingsDto.From(saved.Value) : saved.Error!;
    }
}
