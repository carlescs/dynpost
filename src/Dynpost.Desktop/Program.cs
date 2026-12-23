using Microsoft.Extensions.DependencyInjection;
using Dynpost.Application.Captures;
using Dynpost.Application.Certificates;
using Dynpost.Application.Cookies;
using Dynpost.Application.Environments;
using Dynpost.Application.Folders;
using Dynpost.Application.Git;
using Dynpost.Application.History;
using Dynpost.Application.Http;
using Dynpost.Application.Instances;
using Dynpost.Application.Interchange;
using Dynpost.Application.OAuth2;
using Dynpost.Application.Requests;
using Dynpost.Application.Runs;
using Dynpost.Application.Secrets;
using Dynpost.Application.Settings;
using Dynpost.Application.Sharing;
using Dynpost.Application.About;
using Dynpost.Application.Locale;
using Dynpost.Application.Mcp;
using Dynpost.Application.Updates;
using Dynpost.Application.Search;
using Dynpost.Application.Workspaces;
using Dynpost.Desktop.Bridge;
using Dynpost.Desktop.Hosting;
using Dynpost.Desktop.Mcp;
using Dynpost.Desktop.Window;
using Dynpost.Infrastructure.Certificates;
using Dynpost.Infrastructure.Cookies;
using Dynpost.Infrastructure.Environments;
using Dynpost.Infrastructure.Git;
using Dynpost.Infrastructure.History;
using Dynpost.Infrastructure.Http;
using Dynpost.Infrastructure.Instances;
using Dynpost.Infrastructure.Interchange;
using Dynpost.Infrastructure.OAuth2;
using Dynpost.Infrastructure.Runs;
using Dynpost.Infrastructure.Secrets;
using Dynpost.Infrastructure.Settings;
using Dynpost.Infrastructure.Sharing;
using Dynpost.Infrastructure.About;
using Dynpost.Infrastructure.Locale;
using Dynpost.Infrastructure.Updates;
using Dynpost.Infrastructure.Search;
using Dynpost.Infrastructure.Workspaces;
using Dynpost.Infrastructure.Yaml;
using Photino.NET;
using Velopack;

namespace Dynpost.Desktop;

internal static class Program
{
    /// <summary>The GitHub repository whose releases the app updates itself from.</summary>
    private const string ReleasesRepository = "https://github.com/carlescs/dynpost";

    [STAThread]
    private static void Main()
    {
        // Must run first: Velopack's installer and updater start the app with special arguments,
        // and vpk checks that Main calls this directly.
        VelopackApp.Build().Run();

        var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var indexPath = Path.Combine(wwwroot, "index.html");

        if (!File.Exists(indexPath))
        {
            throw new FileNotFoundException("Angular assets are missing. Run dotnet build first.", indexPath);
        }

        using var services = ConfigureServices();
        // Only one instance runs unless the user allows more: a second one shows the first's window.
        if (!services.GetRequiredService<ClaimInstance>().Execute())
        {
            return;
        }

        var assets = new BundledAssets(wwwroot);

        var window = new PhotinoWindow()
            .SetTitle("Dynpost")
            .SetUseOsDefaultSize(false)
            .SetSize(1024, 768)
            .Center()
            .RegisterCustomSchemeHandler(BundledAssets.Scheme, assets.Handle);

        // Windows title bars need an .ico; GTK loads a PNG reliably. macOS takes the
        // icon from the app bundle instead.
        var iconPath = Path.Combine(
            AppContext.BaseDirectory, "Assets", OperatingSystem.IsWindows() ? "dynpost.ico" : "dynpost.png");
        if (!OperatingSystem.IsMacOS() && File.Exists(iconPath))
        {
            window.SetIconFile(iconPath);
        }

        // The app's header is the title bar unless the user chose the system's (read once: the
        // frame can't change while the window is open).
        var settings = services.GetRequiredService<GetAppSettings>().Execute();
        var tray = services.GetRequiredService<WindowTray>();
        var appWindow = AppWindow.Create(window, settings.NativeTitleBar, tray);

        var bridge = new PhotinoBridge(window);
        var events = services.GetRequiredService<HostEvents>();
        // While the tray icon is on, the window can hide there and the app keeps running: sends,
        // load runs and the MCP server carry on. The tray's Quit asks the UI, which confirms first.
        tray.Attach(window, () => _ = events.QuitRequestedAsync());
        _ = services.GetRequiredService<StartSystemTray>().ExecuteAsync();
        bridge.Attach(BridgeHandlers.Create(services, bridge, appWindow), events);
        appWindow.OnStateChanged(state => _ = events.WindowStateChangedAsync(state));
        // Keep the source control view and the open files current as files and git state change,
        // whoever changes them.
        services.GetRequiredService<WatchWorkingTree>().Start(
            () => _ = events.GitChangedAsync(),
            paths => _ = events.FilesChangedAsync(paths));
        // Scheduled load runs start in the background; the UI shows each one, and the system tells
        // the user too while the window isn't in front. Clicking either shows the run's results.
        var notifications = services.GetRequiredService<SystemNotifications>();
        notifications.Attach(window);
        services.GetRequiredService<RunScheduler>().Start(notice =>
        {
            _ = events.RunScheduledAsync(notice);
            if (notice.State != "started")
            {
                notifications.Show(notice.Title, notice.Message, () =>
                {
                    if (notice.RunId is { } runId)
                    {
                        _ = events.RunOpenAsync(notice.Root, notice.Path, runId);
                    }
                });
            }
        });
        // Off unless the user turned it on; a failure to start is shown in its settings.
        _ = services.GetRequiredService<StartMcpServer>().ExecuteAsync();
        var instance = services.GetRequiredService<LockFileSingleInstance>();
        instance.Listen(tray.ShowWindow);

        window.Load(BundledAssets.StartUri).WaitForClose();
        // First, so the app can be started again while this process finishes.
        instance.Dispose();
        tray.Remove();
    }

    private static ServiceProvider ConfigureServices() =>
        new ServiceCollection()
            .AddSingleton<CurrentWorkspace>()
            .AddSingleton<IWorkspaceRepository, FileSystemWorkspaceRepository>()
            .AddSingleton<IFuzzyMatcher, FuzzySearchNetMatcher>()
            .AddSingleton<IFolderDefaultsStore, YamlFolderDefaultsStore>()
            .AddSingleton<FolderInheritance>()
            .AddSingleton<IWorkspaceLayoutStore, FileSystemWorkspaceLayoutStore>()
            .AddSingleton<IEnvironmentStore, FileSystemEnvironmentStore>()
            .AddSingleton<YamlSecretStore>()
            .AddSingleton(_ => SystemKeychain.Create())
            .AddSingleton<KeychainSecretStore>()
            .AddSingleton<ISecretStore, SelectedSecretStore>()
            .AddSingleton<IDotEnvValues, DotEnvValues>()
            .AddTransient<GetSecretSettings>()
            .AddTransient<SetSecretSettings>()
            .AddSingleton<IWorkspaceVariablesStore, YamlWorkspaceVariablesStore>()
            .AddSingleton<IWorkspaceStateStore, YamlWorkspaceStateStore>()
            .AddSingleton<ICookieJarStore, JsonCookieJarStore>()
            .AddSingleton<IClientCertificateStore, JsonClientCertificateStore>()
            .AddSingleton<ICapturedValueStore, YamlCapturedValueStore>()
            .AddSingleton<IOAuth2TokenStore, JsonOAuth2TokenStore>()
            .AddSingleton<IAuthorizationBrowser, LoopbackAuthorizationBrowser>()
            .AddSingleton<OAuth2Tokens>()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IGitService, GitCliService>()
            .AddSingleton<IWorkingTreeWatcher, FileSystemWorkingTreeWatcher>()
            .AddSingleton<LowerCaseSystemFolders>()
            .AddSingleton<WatchWorkingTree>()
            .AddSingleton<ILocalOnlyFiles, GitIgnoreLocalOnlyFiles>()
            .AddSingleton<IRequestFileFormat, YamlRequestFileFormat>()
            .AddSingleton<IHttpSender, HttpClientSender>()
            .AddSingleton<InFlightRequests>()
            .AddSingleton<ResponseBodies>()
            .AddSingleton<IHistoryStore, JsonHistoryStore>()
            .AddSingleton<ResponseHistory>()
            .AddSingleton<IRunPlanStore, FileSystemRunPlanStore>()
            .AddSingleton<IRunPlanFormat, YamlRunPlanFormat>()
            .AddSingleton<IRunDataReader, CsvRunDataReader>()
            .AddSingleton<IRunBodyReader, FolderRunBodyReader>()
            .AddSingleton<IRunStore, JsonRunStore>()
            .AddSingleton<RunRegistry>()
            .AddSingleton<IRunScheduleStore, JsonRunScheduleStore>()
            .AddSingleton<StartScheduledRun>(provider =>
                (root, path, cancellationToken) => provider.GetRequiredService<StartRun>().ExecuteAsync(root, path, confirmLarge: true, cancellationToken))
            .AddSingleton<RunScheduler>()
            .AddTransient<GetRunSchedule>()
            .AddTransient<SetRunSchedule>()
            .AddTransient<PreviewRunSchedule>()
            .AddSingleton<IExternalFiles, LocalExternalFiles>()
            .AddSingleton<ICollectionImporter, CollectionImporter>()
            .AddSingleton<ICurlConverter, CurlConverter>()
            .AddSingleton<ICollectionExporter, PostmanCollectionExporter>()
            .AddSingleton<ICollectionExporter, InsomniaExporter>()
            .AddSingleton<ICollectionExporter, OpenApiExporter>()
            .AddSingleton<ICollectionExporter, HarExporter>()
            .AddSingleton<IAppSettingsStore>(new JsonAppSettingsStore(JsonAppSettingsStore.DefaultFilePath, JsonAppSettingsStore.LegacyDefaultFilePath))
            .AddSingleton(_ => new LockFileSingleInstance(
                Path.Combine(Path.GetDirectoryName(JsonAppSettingsStore.DefaultFilePath)!, "instance.lock")))
            .AddSingleton<ISingleInstance>(provider => provider.GetRequiredService<LockFileSingleInstance>())
            .AddTransient<ClaimInstance>()
            .AddSingleton<IAppUpdater>(new VelopackAppUpdater(ReleasesRepository))
            .AddSingleton<IAppInfo, AssemblyAppInfo>()
            .AddSingleton<IWebBrowser, SystemWebBrowser>()
            .AddSingleton<IRegionalSettings, SystemRegionalSettings>()
            .AddSingleton<IFileManager, SystemFileManager>()
            .AddSingleton<HostEvents>()
            .AddSingleton<IMcpServer, McpHttpServer>()
            .AddTransient<GetMcpStatus>()
            .AddTransient<SetMcpServer>()
            .AddTransient<RegenerateMcpToken>()
            .AddTransient<StartMcpServer>()
            .AddTransient<GetAboutInfo>()
            .AddTransient<OpenAboutLink>()
            .AddTransient<GetDateFormat>()
            .AddTransient<GetAppSettings>()
            .AddTransient<SetTheme>()
            .AddTransient<SetHistorySettings>()
            .AddTransient<SetActivityOrder>()
            .AddTransient<SetTitleBar>()
            .AddTransient<SetMultipleInstances>()
            .AddSingleton<WindowTray>()
            .AddSingleton<SystemNotifications>()
            .AddSingleton<ISystemTray>(provider => provider.GetRequiredService<WindowTray>())
            .AddTransient<SetTraySettings>()
            .AddTransient<StartSystemTray>()
            .AddTransient<ListResponseHistory>()
            .AddTransient<GetResponseHistoryEntry>()
            .AddTransient<DeleteResponseHistory>()
            .AddTransient<CheckForUpdate>()
            .AddTransient<RestartToUpdate>()
            .AddTransient<MigrateWorkspaceLayout>()
            .AddTransient<OpenWorkspace>()
            .AddTransient<OpenLastWorkspace>()
            .AddTransient<GetRecentWorkspaces>()
            .AddTransient<RemoveRecentWorkspace>()
            .AddTransient<GetWorkspaceTree>()
            .AddTransient<FindWorkspaceItem>()
            .AddTransient<QuickOpen>()
            .AddTransient<SearchWorkspace>()
            .AddTransient<ShowWorkspaceFolder>()
            .AddTransient<ExportWorkspace>()
            .AddTransient<ParseCurl>()
            .AddTransient<CopyAsCurl>()
            .AddTransient<ImportCollection>()
            .AddTransient<LoadRequest>()
            .AddTransient<ViewRequestFile>()
            .AddTransient<InspectRequestFiles>()
            .AddTransient<CreateRequest>()
            .AddTransient<SaveRequest>()
            .AddTransient<MoveRequest>()
            .AddTransient<DuplicateRequest>()
            .AddTransient<DeleteRequest>()
            .AddTransient<SetLocalOnly>()
            .AddTransient<ActiveEnvironment>()
            .AddTransient<SendRequest>()
            .AddTransient<SendRequestFile>()
            .AddTransient<CancelRequest>()
            .AddTransient<SaveResponseBody>()
            .AddTransient<ListClientCertificates>()
            .AddTransient<SaveClientCertificates>()
            .AddTransient<ListCookies>()
            .AddTransient<DeleteCookie>()
            .AddTransient<ClearCookies>()
            .AddTransient<ListCapturedValues>()
            .AddTransient<ClearCapturedValues>()
            .AddTransient<GetOAuth2Token>()
            .AddTransient<GetOAuth2TokenStatus>()
            .AddTransient<ClearOAuth2Token>()
            .AddTransient<CancelOAuth2SignIn>()
            .AddTransient<CreateFolder>()
            .AddTransient<RenameFolder>()
            .AddTransient<MoveFolder>()
            .AddTransient<DuplicateFolder>()
            .AddTransient<DeleteFolder>()
            .AddTransient<LoadFolderSettings>()
            .AddTransient<SaveFolderSettings>()
            .AddTransient<GetInheritedSettings>()
            .AddTransient<ListEnvironments>()
            .AddTransient<LoadEnvironment>()
            .AddTransient<LoadGlobalVariables>()
            .AddTransient<SaveGlobalVariables>()
            .AddTransient<CreateEnvironment>()
            .AddTransient<SaveEnvironment>()
            .AddTransient<CloneEnvironment>()
            .AddTransient<DeleteEnvironment>()
            .AddTransient<SelectEnvironment>()
            .AddTransient<ListRunPlans>()
            .AddTransient<OpenRunPlan>()
            .AddTransient<CreateRunPlan>()
            .AddTransient<SaveRunPlan>()
            .AddTransient<DeleteRunPlan>()
            .AddTransient<MoveRunPlan>()
            .AddTransient<ListRunFolders>()
            .AddTransient<RenameRunFolder>()
            .AddTransient<MoveRunFolder>()
            .AddTransient<DuplicateRunFolder>()
            .AddTransient<DeleteRunFolder>()
            .AddTransient<StartRun>()
            .AddTransient<CancelRun>()
            .AddTransient<GetRunProgress>()
            .AddTransient<WaitForRun>()
            .AddTransient<GetRunSamples>()
            .AddTransient<GetRunResponse>()
            .AddTransient<ListRuns>()
            .AddTransient<DeleteRun>()
            .AddTransient<ClearRuns>()
            .AddTransient<CompareRuns>()
            .AddTransient<GetGitStatus>()
            .AddTransient<InitRepository>()
            .AddTransient<CloneRepository>()
            .AddTransient<CommitChanges>()
            .AddTransient<DiscardChanges>()
            .AddTransient<StageChanges>()
            .AddTransient<UnstageChanges>()
            .AddTransient<PullChanges>()
            .AddTransient<PushChanges>()
            .AddTransient<FetchChanges>()
            .AddTransient<GetGitIdentity>()
            .AddTransient<SetGitIdentity>()
            .AddTransient<GetConflict>()
            .AddTransient<ResolveConflict>()
            .AddTransient<AbortMerge>()
            .AddTransient<GetGitHistory>()
            .AddTransient<GetCommit>()
            .AddTransient<GetCommitFile>()
            .AddTransient<GetFileDiff>()
            .AddTransient<ListBranches>()
            .AddTransient<SwitchBranch>()
            .AddTransient<CreateBranch>()
            .AddTransient<CheckoutRemoteBranch>()
            .AddTransient<DeleteBranch>()
            .AddTransient<DeleteRemoteBranch>()
            .AddTransient<MergeBranch>()
            .AddTransient<ListStashes>()
            .AddTransient<StashChanges>()
            .AddTransient<ApplyStash>()
            .AddTransient<DropStash>()
            .AddTransient<ListWorktrees>()
            .AddTransient<CreateWorktree>()
            .AddTransient<RemoveWorktree>()
            .AddTransient<ListRemotes>()
            .AddTransient<AddRemote>()
            .AddTransient<UpdateRemote>()
            .AddTransient<RemoveRemote>()
            .BuildServiceProvider();
}
