using Dynpost.Application.Settings;
using Dynpost.Infrastructure.Settings;
using Dynpost.Infrastructure.Tests.Git;

namespace Dynpost.Infrastructure.Tests.Settings;

public sealed class JsonAppSettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task MissingFile_LoadsTheDefaults()
    {
        var store = new JsonAppSettingsStore(_temp.Combine("settings.json"));

        Assert.Equal(AppSettings.Default, await store.LoadAsync());
    }

    [Fact]
    public async Task MissingFile_LoadsTheFormerNamesSettings_AndSavesToTheNewFile()
    {
        var file = _temp.Combine("Dynpost", "settings.json");
        var legacy = _temp.Combine("Missive", "settings.json");
        await new JsonAppSettingsStore(legacy).SaveAsync(new AppSettings("/work/a"));
        var store = new JsonAppSettingsStore(file, legacy);

        Assert.Equal(new AppSettings("/work/a"), await store.LoadAsync());

        await store.UpdateAsync(saved => saved with { LastWorkspacePath = "/work/b" });

        Assert.Equal(new AppSettings("/work/b"), await new JsonAppSettingsStore(file).LoadAsync());
        Assert.Equal(new AppSettings("/work/a"), await new JsonAppSettingsStore(legacy).LoadAsync());
    }

    [Fact]
    public async Task SavedSettings_RoundTripThroughAReadableFile()
    {
        var file = _temp.Combine("nested", "Dynpost", "settings.json");
        var store = new JsonAppSettingsStore(file);

        var save = await store.SaveAsync(new AppSettings(@"C:\work\my api"));

        Assert.True(save.IsSuccess, save.Error?.Message);
        Assert.Equal(new AppSettings(@"C:\work\my api"), await new JsonAppSettingsStore(file).LoadAsync());
        Assert.Equal("{\n  \"lastWorkspacePath\": \"C:\\\\work\\\\my api\"\n}\n", (await File.ReadAllTextAsync(file)).ReplaceLineEndings("\n"));
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public async Task RecentWorkspaces_RoundTrip()
    {
        var file = _temp.Combine("settings.json");

        await new JsonAppSettingsStore(file).SaveAsync(new AppSettings("/work/a", RecentWorkspaces: ["/work/a", "/work/b"]));

        var loaded = await new JsonAppSettingsStore(file).LoadAsync();
        Assert.Equal(["/work/a", "/work/b"], loaded.RecentWorkspaces);
    }

    [Fact]
    public async Task ActivityOrder_RoundTrips()
    {
        var file = _temp.Combine("settings.json");

        await new JsonAppSettingsStore(file).SaveAsync(new AppSettings(ActivityOrder: ["git", "explorer"]));

        var loaded = await new JsonAppSettingsStore(file).LoadAsync();
        Assert.Equal(["git", "explorer"], loaded.ActivityOrder);
    }

    [Fact]
    public async Task Load_ReadsTheSavedSettingsSynchronously()
    {
        var file = _temp.Combine("settings.json");
        await new JsonAppSettingsStore(file).SaveAsync(new AppSettings("/work/a", NativeTitleBar: true));

        Assert.Equal(new AppSettings("/work/a", NativeTitleBar: true), await new JsonAppSettingsStore(file).LoadAsync());
    }

    [Fact]
    public async Task Load_ReadsTheFormerNamesSettingsUntilTheNewFileExists()
    {
        var legacy = _temp.Combine("Missive", "settings.json");
        await new JsonAppSettingsStore(legacy).SaveAsync(new AppSettings("/work/a"));

        Assert.Equal(new AppSettings("/work/a"), await new JsonAppSettingsStore(_temp.Combine("Dynpost", "settings.json"), legacy).LoadAsync());
    }

    [Fact]
    public void Load_WithAMissingOrCorruptFile_LoadsTheDefaults()
    {
        var file = _temp.Combine("settings.json");
        Assert.Equal(AppSettings.Default, new JsonAppSettingsStore(file).Load());

        File.WriteAllText(file, "{ not json");
        Assert.Equal(AppSettings.Default, new JsonAppSettingsStore(file).Load());
    }

    [Fact]
    public async Task CorruptFile_LoadsTheDefaults()
    {
        var file = _temp.Combine("settings.json");
        await File.WriteAllTextAsync(file, "{ not json");

        Assert.Equal(AppSettings.Default, await new JsonAppSettingsStore(file).LoadAsync());
    }

    [Fact]
    public async Task ConcurrentUpdates_PreserveBothChanges()
    {
        var store = new JsonAppSettingsStore(_temp.Combine("settings.json"));

        var updates = await Task.WhenAll(
            store.UpdateAsync(settings => settings with { Theme = AppThemes.Dark }),
            store.UpdateAsync(settings => settings with { LastWorkspacePath = "/work/my-api" }));

        Assert.All(updates, result => Assert.True(result.IsSuccess, result.Error?.Message));
        Assert.Equal(new AppSettings("/work/my-api", AppThemes.Dark), await store.LoadAsync());
    }
}
