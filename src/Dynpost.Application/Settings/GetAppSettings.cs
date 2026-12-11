using Dynpost.Application.Common;

namespace Dynpost.Application.Settings;

/// <summary>Reads the settings the UI shows.</summary>
public sealed class GetAppSettings(IAppSettingsStore store)
{
    public async Task<Result<AppSettingsDto>> ExecuteAsync(CancellationToken cancellationToken = default) =>
        AppSettingsDto.From(await store.LoadAsync(cancellationToken));

    /// <summary>The settings, read synchronously: for startup, before the window opens.</summary>
    public AppSettingsDto Execute() => AppSettingsDto.From(store.Load());
}
