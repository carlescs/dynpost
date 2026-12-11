using Dynpost.Application.Common;

namespace Dynpost.Application.Settings;

/// <summary>Stores the per-user <see cref="AppSettings"/>.</summary>
public interface IAppSettingsStore
{
    /// <summary>Loads the settings; missing or unreadable settings load as <see cref="AppSettings.Default"/>.</summary>
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the settings synchronously, for the reads at startup that must happen before the
    /// window opens; like <see cref="LoadAsync"/>, missing or unreadable settings load as the defaults.
    /// </summary>
    AppSettings Load();

    Task<Result<Unit>> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);

    Task<Result<AppSettings>> UpdateAsync(
        Func<AppSettings, AppSettings> update,
        CancellationToken cancellationToken = default);
}
