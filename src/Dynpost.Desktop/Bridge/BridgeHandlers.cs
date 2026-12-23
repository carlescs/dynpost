using Dynpost.Application.Captures;
using Dynpost.Application.Common;
using Dynpost.Application.Certificates;
using Dynpost.Application.Cookies;
using Dynpost.Application.Environments;
using Dynpost.Application.Folders;
using Dynpost.Application.Git;
using Dynpost.Application.History;
using Dynpost.Application.Http;
using Dynpost.Application.Interchange;
using Dynpost.Application.OAuth2;
using Dynpost.Domain.Git;
using Dynpost.Application.Requests;
using Dynpost.Application.Secrets;
using Dynpost.Application.Runs;
using Dynpost.Application.Settings;
using Dynpost.Application.Sharing;
using Dynpost.Application.About;
using Dynpost.Application.Locale;
using Dynpost.Application.Mcp;
using Dynpost.Application.Updates;
using Dynpost.Application.Search;
using Dynpost.Application.Workspaces;
using Microsoft.Extensions.DependencyInjection;

namespace Dynpost.Desktop.Bridge;

/// <summary>Maps each bridge message type to the use case that handles it.</summary>
internal static class BridgeHandlers
{
    // In groups: CodeQL's data-flow analysis never ends on one chain of all these calls (some 145).
    public static BridgeRouter Create(IServiceProvider services, IFileDialogs dialogs, IAppWindow window)
    {
        var router = new BridgeRouter();
        RegisterWorkspace(router, services, dialogs);
        RegisterRequests(router, services, dialogs);
        RegisterRuns(router, services);
        RegisterRequestData(router, services);
        RegisterFoldersAndEnvironments(router, services);
        RegisterGit(router, services, dialogs);
        RegisterApp(router, services, window);
        return router;
    }

    /// <summary>Workspaces: opening, searching, importing and exporting.</summary>
    private static void RegisterWorkspace(BridgeRouter router, IServiceProvider services, IFileDialogs dialogs)
    {
        T Use<T>() where T : notnull => services.GetRequiredService<T>();

        router
            .Register(BridgeMessageTypes.WorkspacePick, ct => PickWorkspaceAsync(services, dialogs, ct))
            .Register<OpenWorkspacePayload, WorkspaceDto>(BridgeMessageTypes.WorkspaceOpen,
                (p, ct) => Use<OpenWorkspace>().ExecuteAsync(p.Path, ct))
            .Register(BridgeMessageTypes.WorkspacePickCloneFolder,
                async _ => Result<string?>.Success(await dialogs.PickFolderAsync("Choose where to clone the repository")))
            .Register<CloneWorkspacePayload, WorkspaceDto>(BridgeMessageTypes.WorkspaceClone,
                (p, ct) => Use<CloneRepository>().ExecuteAsync(new CloneRepositoryRequest(p.Url, p.ParentFolder, p.Name, p.SignIn), ct))
            .Register(BridgeMessageTypes.WorkspaceOpenLast,
                ct => Use<OpenLastWorkspace>().ExecuteAsync(ct))
            .Register(BridgeMessageTypes.WorkspaceRecent,
                ct => Use<GetRecentWorkspaces>().ExecuteAsync(ct))
            .Register<RemoveRecentWorkspacePayload, Unit?>(BridgeMessageTypes.WorkspaceRecentRemove,
                async (p, ct) => NoValue(await Use<RemoveRecentWorkspace>().ExecuteAsync(p.Path, ct)))
            .Register(BridgeMessageTypes.WorkspaceTree,
                ct => Use<GetWorkspaceTree>().ExecuteAsync(ct))
            .Register<QuickOpenPayload, IReadOnlyList<QuickOpenItemDto>>(BridgeMessageTypes.WorkspaceQuickOpen,
                (p, ct) => Use<QuickOpen>().ExecuteAsync(p.Query, ct))
            .Register<SearchWorkspacePayload, WorkspaceSearchDto>(BridgeMessageTypes.WorkspaceSearch,
                (p, ct) => Use<SearchWorkspace>().ExecuteAsync(p.Query, p.MatchCase, p.Fuzzy, ct))
            .Register(BridgeMessageTypes.WorkspaceReveal,
                _ => Task.FromResult(NoValue(Use<ShowWorkspaceFolder>().Execute())))
            .Register(BridgeMessageTypes.WorkspaceExportFormats,
                _ => Task.FromResult(Result<IReadOnlyList<ExportFormatDto>>.Success(Use<ExportWorkspace>().Formats())))
            .Register<ExportWorkspacePayload, ExportResultDto?>(BridgeMessageTypes.WorkspaceExport,
                (p, ct) => ExportAsync(services, dialogs, p, ct))
            .Register<ImportCollectionPayload, ImportResultDto?>(BridgeMessageTypes.WorkspaceImport,
                (p, ct) => ImportAsync(services, dialogs, p, ct));
    }

    /// <summary>Requests, their responses and history.</summary>
    private static void RegisterRequests(BridgeRouter router, IServiceProvider services, IFileDialogs dialogs)
    {
        T Use<T>() where T : notnull => services.GetRequiredService<T>();

        router
            .Register<LoadRequestPayload, RequestDto>(BridgeMessageTypes.RequestLoad,
                (p, ct) => Use<LoadRequest>().ExecuteAsync(p.Path, ct))
            .Register(BridgeMessageTypes.RequestPickFile, _ => PickRequestFileAsync(services, dialogs))
            .Register<PickRequestFilesPayload, IReadOnlyList<PickedRequestFileDto>>(BridgeMessageTypes.RequestPickFiles,
                (p, _) => PickRequestFilesAsync(services, dialogs, p.Multiple))
            .Register<InspectRequestFilesPayload, IReadOnlyList<RequestFileInfoDto>>(BridgeMessageTypes.RequestInspectFiles,
                (p, _) => Task.FromResult(Result<IReadOnlyList<RequestFileInfoDto>>.Success(Use<InspectRequestFiles>().Execute(p.Paths ?? []))))
            .Register<CreateRequestPayload, SavedRequestDto>(BridgeMessageTypes.RequestCreate,
                (p, ct) => Use<CreateRequest>().ExecuteAsync(p.Folder, p.Request, ct))
            .Register<ViewRequestFilePayload, string>(BridgeMessageTypes.RequestViewFile,
                (p, ct) => Use<ViewRequestFile>().ExecuteAsync(p.Request, p.Path, ct))
            .Register<SaveRequestPayload, SavedRequestDto>(BridgeMessageTypes.RequestSave,
                (p, ct) => Use<SaveRequest>().ExecuteAsync(p.Path, p.Request, ct))
            .Register<DuplicateRequestPayload, SavedRequestDto>(BridgeMessageTypes.RequestDuplicate,
                (p, ct) => Use<DuplicateRequest>().ExecuteAsync(p.Path, ct))
            .Register<MoveRequestPayload, MovedRequestDto>(BridgeMessageTypes.RequestMove,
                (p, _) => Task.FromResult(Use<MoveRequest>().Execute(p.Path, p.Folder)))
            .Register<SendRequestPayload, ResponseDto>(BridgeMessageTypes.RequestSend,
                (p, ct) => Use<SendRequest>().ExecuteAsync(p.Id, p.Request, p.Path, p.Folder, ct))
            .Register<ParseCurlPayload, ParsedCurlDto>(BridgeMessageTypes.RequestParseCurl,
                (p, _) => Task.FromResult(Use<ParseCurl>().Execute(p.Command)))
            .Register<CopyAsCurlPayload, string>(BridgeMessageTypes.RequestCopyAsCurl,
                (p, ct) => Use<CopyAsCurl>().ExecuteAsync(
                    p.Request,
                    p.Path,
                    p.Folder,
                    p.Resolve,
                    p.IncludeSecrets,
                    p.Shell?.ToLowerInvariant() switch
                    {
                        "cmd" => CurlShell.Cmd,
                        "powershell" => CurlShell.PowerShell,
                        _ => CurlShell.Posix,
                    },
                    ct))
            .Register<HistoryPathPayload, IReadOnlyList<HistoryEntryDto>>(BridgeMessageTypes.HistoryList,
                (p, ct) => Use<ListResponseHistory>().ExecuteAsync(p.Path, ct))
            .Register<HistoryEntryPayload, HistoryEntryDetailsDto>(BridgeMessageTypes.HistoryGet,
                (p, ct) => Use<GetResponseHistoryEntry>().ExecuteAsync(p.Path, p.Id, ct))
            .Register<DeleteHistoryPayload, IReadOnlyList<HistoryEntryDto>>(BridgeMessageTypes.HistoryDelete,
                (p, ct) => Use<DeleteResponseHistory>().ExecuteAsync(p.Path, p.Id, ct))
            .Register<CancelRequestPayload, bool>(BridgeMessageTypes.RequestCancel,
                (p, _) => Task.FromResult(Result<bool>.Success(Use<CancelRequest>().Execute(p.Id))))
            .Register<SaveResponseBodyPayload, SavedFileDto?>(BridgeMessageTypes.ResponseSaveBody,
                (p, ct) => SaveResponseBodyAsync(services, dialogs, p.Id, ct));
    }

    /// <summary>Run plans, load runs and their schedules.</summary>
    private static void RegisterRuns(BridgeRouter router, IServiceProvider services)
    {
        T Use<T>() where T : notnull => services.GetRequiredService<T>();

        router
            .Register(BridgeMessageTypes.RunPlanList,
                ct => Use<ListRunPlans>().ExecuteAsync(ct))
            .Register<RunPlanPathPayload, RunPlanDocumentDto>(BridgeMessageTypes.RunPlanOpen,
                (p, ct) => Use<OpenRunPlan>().ExecuteAsync(p.Path, ct))
            .Register<SaveRunPlanPayload, RunPlanDocumentDto>(BridgeMessageTypes.RunPlanSave,
                (p, ct) => Use<SaveRunPlan>().ExecuteAsync(p.Path, p.Yaml, ct))
            .Register<RunPlanPathPayload, Unit?>(BridgeMessageTypes.RunPlanDelete,
                async (p, ct) => NoValue(await Use<DeleteRunPlan>().ExecuteAsync(p.Path, ct)))
            .Register<MoveRunPlanPayload, MovedRunPlanDto>(BridgeMessageTypes.RunPlanMove,
                (p, ct) => Use<MoveRunPlan>().ExecuteAsync(p.Path, p.Folder, ct))
            .Register(BridgeMessageTypes.RunFolderList,
                ct => Use<ListRunFolders>().ExecuteAsync(ct))
            .Register<RenameFolderPayload, FolderDto>(BridgeMessageTypes.RunFolderRename,
                (p, ct) => Use<RenameRunFolder>().ExecuteAsync(p.Path, p.Name, ct))
            .Register<MoveFolderPayload, FolderDto>(BridgeMessageTypes.RunFolderMove,
                (p, ct) => Use<MoveRunFolder>().ExecuteAsync(p.Path, p.Parent, ct))
            .Register<DuplicateFolderPayload, FolderDto>(BridgeMessageTypes.RunFolderDuplicate,
                (p, _) => Task.FromResult(Use<DuplicateRunFolder>().Execute(p.Path)))
            .Register<DeleteFolderPayload, Unit?>(BridgeMessageTypes.RunFolderDelete,
                async (p, ct) => NoValue(await Use<DeleteRunFolder>().ExecuteAsync(p.Path, ct)))
            .Register<StartRunPayload, StartedRunDto>(BridgeMessageTypes.RunStart,
                (p, ct) => Use<StartRun>().ExecuteAsync(p.Path, p.ConfirmLarge, ct))
            .Register<RunIdPayload, Unit?>(BridgeMessageTypes.RunCancel,
                (p, ct) => Task.FromResult(NoValue(Use<CancelRun>().Execute(p.RunId))))
            .Register<RunIdPayload, RunResultDto>(BridgeMessageTypes.RunProgress,
                (p, ct) => Use<GetRunProgress>().ExecuteAsync(p.RunId, ct))
            .Register<RunSamplesPayload, RunSamplesPageDto>(BridgeMessageTypes.RunSamples,
                (p, ct) => Use<GetRunSamples>().ExecuteAsync(p.RunId, p.Offset, p.Limit, p.FailedOnly, ct))
            .Register<RunResponsePayload, RunResponseDto>(BridgeMessageTypes.RunResponse,
                (p, ct) => Use<GetRunResponse>().ExecuteAsync(p.RunId, p.File, ct))
            .Register<RunPlanPathPayload, IReadOnlyList<RunSummaryDto>>(BridgeMessageTypes.RunList,
                (p, ct) => Use<ListRuns>().ExecuteAsync(p.Path, ct))
            .Register<RunIdsPayload, Unit?>(BridgeMessageTypes.RunDelete,
                async (p, ct) => NoValue(await Use<DeleteRun>().ExecuteAsync(p.RunIds ?? [], ct)))
            .Register<RunPlanPathPayload, Unit?>(BridgeMessageTypes.RunClear,
                async (p, ct) => NoValue(await Use<ClearRuns>().ExecuteAsync(p.Path, ct)))
            .Register<CompareRunsPayload, RunComparisonDto>(BridgeMessageTypes.RunCompare,
                (p, ct) => Use<CompareRuns>().ExecuteAsync(p.BaselineRunId, p.RunId, ct))
            .Register<RunPlanPathPayload, RunScheduleDto?>(BridgeMessageTypes.RunScheduleGet,
                (p, ct) => Use<GetRunSchedule>().ExecuteAsync(p.Path, ct))
            .Register<SetRunSchedulePayload, RunScheduleDto?>(BridgeMessageTypes.RunScheduleSet,
                (p, ct) => Use<SetRunSchedule>().ExecuteAsync(p.Path, p.Schedule, ct))
            .Register<PreviewRunSchedulePayload, RunSchedulePreviewDto>(BridgeMessageTypes.RunSchedulePreview,
                (p, _) => Task.FromResult<Result<RunSchedulePreviewDto>>(Use<PreviewRunSchedule>().Execute(p.Schedule)));
    }

    /// <summary>What sending uses and keeps: cookies, certificates, captured values and OAuth 2 tokens.</summary>
    private static void RegisterRequestData(BridgeRouter router, IServiceProvider services)
    {
        T Use<T>() where T : notnull => services.GetRequiredService<T>();

        router
            .Register<CookieJarPayload, IReadOnlyList<CookieDto>>(BridgeMessageTypes.CookieList,
                (p, ct) => Use<ListCookies>().ExecuteAsync(p.Environment, ct))
            .Register<DeleteCookiePayload, IReadOnlyList<CookieDto>>(BridgeMessageTypes.CookieDelete,
                (p, ct) => Use<DeleteCookie>().ExecuteAsync(p.Environment, p.Name, p.Domain, p.Path, ct))
            .Register<CookieJarPayload, Unit?>(BridgeMessageTypes.CookieClear,
                async (p, ct) => NoValue(await Use<ClearCookies>().ExecuteAsync(p.Environment, ct)))
            .Register<CertificatesPayload, IReadOnlyList<ClientCertificateDto>>(BridgeMessageTypes.CertificateList,
                (p, ct) => Use<ListClientCertificates>().ExecuteAsync(p.Environment, ct))
            .Register<SaveCertificatesPayload, IReadOnlyList<ClientCertificateDto>>(BridgeMessageTypes.CertificateSave,
                (p, ct) => Use<SaveClientCertificates>().ExecuteAsync(p.Environment, p.Certificates ?? [], ct))
            .Register<CapturedValuesPayload, IReadOnlyList<CapturedValueDto>>(BridgeMessageTypes.CaptureList,
                (p, ct) => Use<ListCapturedValues>().ExecuteAsync(p.Environment, ct))
            .Register<ClearCapturedValuesPayload, IReadOnlyList<CapturedValueDto>>(BridgeMessageTypes.CaptureClear,
                (p, ct) => Use<ClearCapturedValues>().ExecuteAsync(p.Environment, p.Name, ct))
            .Register<OAuth2TokenPayload, OAuth2TokenDto>(BridgeMessageTypes.OAuth2TokenGet,
                (p, ct) => Use<GetOAuth2Token>().ExecuteAsync(p.Auth, ct))
            .Register<OAuth2TokenPayload, OAuth2TokenDto?>(BridgeMessageTypes.OAuth2TokenStatus,
                (p, ct) => Use<GetOAuth2TokenStatus>().ExecuteAsync(p.Auth, ct))
            .Register<OAuth2TokenPayload, Unit?>(BridgeMessageTypes.OAuth2TokenClear,
                async (p, ct) => NoValue(await Use<ClearOAuth2Token>().ExecuteAsync(p.Auth, ct)))
            .Register(BridgeMessageTypes.OAuth2SignInCancel,
                _ => Task.FromResult(Result<bool>.Success(Use<CancelOAuth2SignIn>().Execute())));
    }

    /// <summary>Collection folders, sharing, environments and global variables.</summary>
    private static void RegisterFoldersAndEnvironments(BridgeRouter router, IServiceProvider services)
    {
        T Use<T>() where T : notnull => services.GetRequiredService<T>();

        router
            .Register<CreateFolderPayload, FolderDto>(BridgeMessageTypes.FolderCreate,
                (p, _) => Task.FromResult(Use<CreateFolder>().Execute(p.Parent, p.Name)))
            .Register<RenameFolderPayload, FolderDto>(BridgeMessageTypes.FolderRename,
                (p, _) => Task.FromResult(Use<RenameFolder>().Execute(p.Path, p.Name)))
            .Register<MoveFolderPayload, FolderDto>(BridgeMessageTypes.FolderMove,
                (p, _) => Task.FromResult(Use<MoveFolder>().Execute(p.Path, p.Parent)))
            .Register<DuplicateFolderPayload, FolderDto>(BridgeMessageTypes.FolderDuplicate,
                (p, _) => Task.FromResult(Use<DuplicateFolder>().Execute(p.Path)))
            .Register<DeleteRequestPayload, Unit?>(BridgeMessageTypes.RequestDelete,
                (p, _) => Task.FromResult(NoValue(Use<DeleteRequest>().Execute(p.Path))))
            .Register<SetSharingPayload, SharingDto>(BridgeMessageTypes.SharingSet,
                (p, ct) => Use<SetLocalOnly>().ExecuteAsync(p.Path, p.LocalOnly, ct))
            .Register<DeleteFolderPayload, Unit?>(BridgeMessageTypes.FolderDelete,
                (p, _) => Task.FromResult(NoValue(Use<DeleteFolder>().Execute(p.Path))))
            .Register<FolderSettingsPathPayload, FolderSettingsDto>(BridgeMessageTypes.FolderSettingsLoad,
                (p, ct) => Use<LoadFolderSettings>().ExecuteAsync(p.Path, ct))
            .Register<SaveFolderSettingsPayload, FolderSettingsDto>(BridgeMessageTypes.FolderSettingsSave,
                (p, ct) => Use<SaveFolderSettings>().ExecuteAsync(p.Path, p.Settings, ct))
            .Register<FolderSettingsPathPayload, InheritedSettingsDto>(BridgeMessageTypes.FolderSettingsInherited,
                (p, ct) => Use<GetInheritedSettings>().ExecuteAsync(p.Path, ct))
            .Register(BridgeMessageTypes.EnvironmentList,
                ct => Use<ListEnvironments>().ExecuteAsync(ct))
            .Register<EnvironmentIdPayload, EnvironmentDto>(BridgeMessageTypes.EnvironmentLoad,
                (p, ct) => Use<LoadEnvironment>().ExecuteAsync(p.Id, ct))
            .Register(BridgeMessageTypes.GlobalsLoad,
                ct => Use<LoadGlobalVariables>().ExecuteAsync(ct))
            .Register<SaveGlobalsPayload, GlobalVariablesDto>(BridgeMessageTypes.GlobalsSave,
                (p, ct) => Use<SaveGlobalVariables>().ExecuteAsync(p.Globals, ct))
            .Register<CreateEnvironmentPayload, SavedEnvironmentDto>(BridgeMessageTypes.EnvironmentCreate,
                (p, ct) => Use<CreateEnvironment>().ExecuteAsync(p.Environment, ct))
            .Register<SaveEnvironmentPayload, SavedEnvironmentDto>(BridgeMessageTypes.EnvironmentSave,
                (p, ct) => Use<SaveEnvironment>().ExecuteAsync(p.Id, p.Environment, ct))
            .Register<EnvironmentIdPayload, SavedEnvironmentDto>(BridgeMessageTypes.EnvironmentClone,
                (p, ct) => Use<CloneEnvironment>().ExecuteAsync(p.Id, ct))
            .Register<EnvironmentIdPayload, Unit?>(BridgeMessageTypes.EnvironmentDelete,
                async (p, ct) => NoValue(await Use<DeleteEnvironment>().ExecuteAsync(p.Id, ct)))
            .Register<SelectEnvironmentPayload, Unit?>(BridgeMessageTypes.EnvironmentSelect,
                async (p, ct) => NoValue(await Use<SelectEnvironment>().ExecuteAsync(p.Id, ct)));
    }

    /// <summary>The git repository.</summary>
    private static void RegisterGit(BridgeRouter router, IServiceProvider services, IFileDialogs dialogs)
    {
        T Use<T>() where T : notnull => services.GetRequiredService<T>();

        router
            .Register(BridgeMessageTypes.GitStatus,
                async ct => (await Use<GetGitStatus>().ExecuteAsync(ct)).Map(GitStatusDto.From))
            .Register(BridgeMessageTypes.GitInit,
                async ct => (await Use<InitRepository>().ExecuteAsync(ct)).Map(GitStatusDto.From))
            .Register<GitCommitPayload, GitCommitDto>(BridgeMessageTypes.GitCommit,
                async (p, ct) => (await Use<CommitChanges>().ExecuteAsync(new CommitChangesRequest(p.Message, p.Paths), ct)).Map(GitCommitDto.From))
            .RegisterOptional<GitRemoteCommandPayload, GitPullDto>(BridgeMessageTypes.GitPull,
                async (p, ct) => (await Use<PullChanges>().ExecuteAsync(p?.SignIn, ct)).Map(GitPullDto.From))
            .RegisterOptional<GitRemoteCommandPayload, GitStatusDto>(BridgeMessageTypes.GitPush,
                async (p, ct) => (await Use<PushChanges>().ExecuteAsync(p?.SignIn, ct)).Map(GitStatusDto.From))
            .RegisterOptional<GitRemoteCommandPayload, GitStatusDto>(BridgeMessageTypes.GitFetch,
                async (p, ct) => (await Use<FetchChanges>().ExecuteAsync(p?.SignIn, ct)).Map(GitStatusDto.From))
            .Register(BridgeMessageTypes.GitIdentity,
                async ct => (await Use<GetGitIdentity>().ExecuteAsync(ct)).Map(GitIdentityDto.From))
            .Register<GitSetIdentityPayload, GitIdentityDto>(BridgeMessageTypes.GitSetIdentity,
                async (p, ct) => (await Use<SetGitIdentity>().ExecuteAsync(new SetGitIdentityRequest(p.Name, p.Email, p.Global), ct)).Map(GitIdentityDto.From))
            .Register<GitConflictPayload, GitConflictDto>(BridgeMessageTypes.GitConflict,
                async (p, ct) => (await Use<GetConflict>().ExecuteAsync(p.Path, ct)).Map(GitConflictDto.From))
            .Register<GitResolvePayload, GitStatusDto>(BridgeMessageTypes.GitResolve,
                (p, ct) => ResolveConflictAsync(services, p, ct))
            .Register<GitDiscardPayload, GitStatusDto>(BridgeMessageTypes.GitDiscard,
                async (p, ct) => (await Use<DiscardChanges>().ExecuteAsync(p.Paths ?? [], ct)).Map(GitStatusDto.From))
            .Register<GitStagePayload, GitStatusDto>(BridgeMessageTypes.GitStage,
                async (p, ct) => (await Use<StageChanges>().ExecuteAsync(p.Paths, ct)).Map(GitStatusDto.From))
            .Register<GitStagePayload, GitStatusDto>(BridgeMessageTypes.GitUnstage,
                async (p, ct) => (await Use<UnstageChanges>().ExecuteAsync(p.Paths, ct)).Map(GitStatusDto.From))
            .Register(BridgeMessageTypes.GitAbortMerge,
                async ct => (await Use<AbortMerge>().ExecuteAsync(ct)).Map(GitStatusDto.From))
            .Register<GitLogPayload, GitHistoryDto>(BridgeMessageTypes.GitLog,
                async (p, ct) => (await Use<GetGitHistory>().ExecuteAsync(new GetGitHistoryRequest(p.Skip, p.Limit), ct)).Map(GitHistoryDto.From))
            .Register<GitCommitIdPayload, GitCommitDetailsDto>(BridgeMessageTypes.GitShow,
                async (p, ct) => (await Use<GetCommit>().ExecuteAsync(p.CommitId, ct)).Map(GitCommitDetailsDto.From))
            .Register<GitCommitFilePayload, GitFileRevisionDto>(BridgeMessageTypes.GitCommitFile,
                async (p, ct) => (await Use<GetCommitFile>().ExecuteAsync(new GetCommitFileRequest(p.CommitId, p.Path), ct)))
            .Register<GitDiffPayload, GitFileDiffDto>(BridgeMessageTypes.GitDiff,
                (p, ct) => Use<GetFileDiff>().ExecuteAsync(p.Path, ct))
            .Register(BridgeMessageTypes.GitBranchList,
                async ct => (await Use<ListBranches>().ExecuteAsync(ct)).Map(GitBranchesDto.From))
            .Register<GitBranchNamePayload, GitBranchesDto>(BridgeMessageTypes.GitBranchSwitch,
                async (p, ct) => (await Use<SwitchBranch>().ExecuteAsync(p.Name, ct)).Map(GitBranchesDto.From))
            .Register<GitCreateBranchPayload, GitBranchesDto>(BridgeMessageTypes.GitBranchCreate,
                async (p, ct) => (await Use<CreateBranch>().ExecuteAsync(new CreateBranchRequest(p.Name, p.SwitchTo), ct)).Map(GitBranchesDto.From))
            .Register<GitBranchNamePayload, GitBranchesDto>(BridgeMessageTypes.GitBranchCheckout,
                async (p, ct) => (await Use<CheckoutRemoteBranch>().ExecuteAsync(p.Name, ct)).Map(GitBranchesDto.From))
            .Register<GitDeleteBranchPayload, GitBranchesDto>(BridgeMessageTypes.GitBranchDelete,
                async (p, ct) => (await Use<DeleteBranch>().ExecuteAsync(new DeleteBranchRequest(p.Name, p.Force), ct)).Map(GitBranchesDto.From))
            .Register<GitDeleteRemoteBranchPayload, GitBranchesDto>(BridgeMessageTypes.GitBranchDeleteRemote,
                async (p, ct) => (await Use<DeleteRemoteBranch>().ExecuteAsync(p.Name, p.SignIn, ct)).Map(GitBranchesDto.From))
            .Register<GitMergeBranchPayload, GitMergeDto>(BridgeMessageTypes.GitBranchMerge,
                async (p, ct) => (await Use<MergeBranch>().ExecuteAsync(new MergeBranchRequest(p.Name, p.Remote), ct)).Map(GitMergeDto.From))
            .Register(BridgeMessageTypes.GitStashList,
                async ct => (await Use<ListStashes>().ExecuteAsync(ct)).Map(GitStashesDto.From))
            .Register<GitStashPushPayload, GitStashesDto>(BridgeMessageTypes.GitStashPush,
                async (p, ct) => (await Use<StashChanges>().ExecuteAsync(new StashChangesRequest(p.Message), ct)).Map(GitStashesDto.From))
            .Register<GitStashApplyPayload, GitStashApplyDto>(BridgeMessageTypes.GitStashApply,
                async (p, ct) => (await Use<ApplyStash>().ExecuteAsync(new ApplyStashRequest(p.Id, p.Pop), ct)).Map(GitStashApplyDto.From))
            .Register<GitStashIdPayload, GitStashesDto>(BridgeMessageTypes.GitStashDrop,
                async (p, ct) => (await Use<DropStash>().ExecuteAsync(p.Id, ct)).Map(GitStashesDto.From))
            .Register(BridgeMessageTypes.GitWorktreeList,
                async ct => (await Use<ListWorktrees>().ExecuteAsync(ct)).Map(GitWorktreeDto.From))
            .Register(BridgeMessageTypes.GitWorktreePickFolder,
                async _ => Result<string?>.Success(await dialogs.PickFolderAsync("Choose where to create the worktree")))
            .Register<GitAddWorktreePayload, GitCreateWorktreeDto>(BridgeMessageTypes.GitWorktreeAdd,
                async (p, ct) => (await Use<CreateWorktree>().ExecuteAsync(
                    new CreateWorktreeRequest(p.ParentFolder, p.Name, p.Branch, p.CreateBranch), ct)).Map(GitCreateWorktreeDto.From))
            .Register<GitRemoveWorktreePayload, IReadOnlyList<GitWorktreeDto>>(BridgeMessageTypes.GitWorktreeRemove,
                async (p, ct) => (await Use<RemoveWorktree>().ExecuteAsync(new RemoveWorktreeRequest(p.Path, p.Force), ct)).Map(GitWorktreeDto.From))
            .Register(BridgeMessageTypes.GitRemoteList,
                async ct => (await Use<ListRemotes>().ExecuteAsync(ct)).Map(GitRemoteDto.From))
            .Register<GitAddRemotePayload, IReadOnlyList<GitRemoteDto>>(BridgeMessageTypes.GitRemoteAdd,
                async (p, ct) => (await Use<AddRemote>().ExecuteAsync(new AddRemoteRequest(p.Name, p.Url), ct)).Map(GitRemoteDto.From))
            .Register<GitUpdateRemotePayload, IReadOnlyList<GitRemoteDto>>(BridgeMessageTypes.GitRemoteUpdate,
                async (p, ct) => (await Use<UpdateRemote>().ExecuteAsync(new UpdateRemoteRequest(p.Name, p.NewName, p.Url), ct)).Map(GitRemoteDto.From))
            .Register<GitRemoteNamePayload, IReadOnlyList<GitRemoteDto>>(BridgeMessageTypes.GitRemoteRemove,
                async (p, ct) => (await Use<RemoveRemote>().ExecuteAsync(p.Name, ct)).Map(GitRemoteDto.From));
    }

    /// <summary>The app itself: settings, MCP server, updates and window.</summary>
    private static void RegisterApp(BridgeRouter router, IServiceProvider services, IAppWindow window)
    {
        T Use<T>() where T : notnull => services.GetRequiredService<T>();

        router
            .Register(BridgeMessageTypes.SettingsGet,
                ct => Use<GetAppSettings>().ExecuteAsync(ct))
            .Register<SetThemePayload, AppSettingsDto>(BridgeMessageTypes.SettingsSetTheme,
                (p, ct) => Use<SetTheme>().ExecuteAsync(p.Theme, ct))
            .Register(BridgeMessageTypes.SecretSettingsGet,
                ct => Use<GetSecretSettings>().ExecuteAsync(ct))
            .Register<SecretSettingsPayload, SecretSettingsDto>(BridgeMessageTypes.SecretSettingsSet,
                (p, ct) => Use<SetSecretSettings>().ExecuteAsync(p.Storage, p.UseDotEnv, ct))
            .Register<HistorySettingsDto, AppSettingsDto>(BridgeMessageTypes.SettingsSetHistory,
                (p, ct) => Use<SetHistorySettings>().ExecuteAsync(p, ct))
            .Register<SetActivityOrderPayload, AppSettingsDto>(BridgeMessageTypes.SettingsSetActivityOrder,
                (p, ct) => Use<SetActivityOrder>().ExecuteAsync(p.Order, ct))
            .Register<SetTitleBarPayload, AppSettingsDto>(BridgeMessageTypes.SettingsSetTitleBar,
                (p, ct) => Use<SetTitleBar>().ExecuteAsync(p.Native, ct))
            .Register<SetMultipleInstancesPayload, AppSettingsDto>(BridgeMessageTypes.SettingsSetMultipleInstances,
                (p, ct) => Use<SetMultipleInstances>().ExecuteAsync(p.Allowed, ct))
            .Register<TraySettings, AppSettingsDto>(BridgeMessageTypes.SettingsSetTray,
                (p, ct) => Use<SetTraySettings>().ExecuteAsync(p, ct))
            .Register(BridgeMessageTypes.McpStatus,
                ct => Use<GetMcpStatus>().ExecuteAsync(ct))
            .Register<SetMcpPayload, McpStatusDto>(BridgeMessageTypes.McpSet,
                (p, ct) => Use<SetMcpServer>().ExecuteAsync(p.Enabled, p.Port, ct))
            .Register(BridgeMessageTypes.McpRegenerateToken,
                ct => Use<RegenerateMcpToken>().ExecuteAsync(ct))
            .Register(BridgeMessageTypes.AboutGet,
                _ => Task.FromResult(Result<AboutDto>.Success(Use<GetAboutInfo>().Execute())))
            .Register<AboutOpenLinkPayload, Unit?>(BridgeMessageTypes.AboutOpenLink,
                (p, _) => Task.FromResult(NoValue(Use<OpenAboutLink>().Execute(p.Link))))
            .Register(BridgeMessageTypes.LocaleDateFormat,
                _ => Task.FromResult(Result<DateFormatDto>.Success(Use<GetDateFormat>().Execute())))
            .Register(BridgeMessageTypes.UpdateCheck,
                ct => Use<CheckForUpdate>().ExecuteAsync(ct))
            .Register(BridgeMessageTypes.UpdateRestart,
                _ => Task.FromResult(NoValue(Use<RestartToUpdate>().Execute())))
            .Register(BridgeMessageTypes.AppQuit,
                _ =>
                {
                    window.Close();
                    return Task.FromResult(Result<Unit?>.Success(null));
                })
            .Register(BridgeMessageTypes.WindowGet,
                _ => Task.FromResult(Result<WindowStateDto>.Success(window.GetState())))
            .Register(BridgeMessageTypes.WindowMinimize,
                _ => Task.FromResult(Done(window.Minimize)))
            .Register(BridgeMessageTypes.WindowHide,
                _ => Task.FromResult(Done(window.HideToTray)))
            .Register(BridgeMessageTypes.WindowToggleMaximize,
                _ => Task.FromResult(Done(window.ToggleMaximize)))
            .Register(BridgeMessageTypes.WindowStartDrag,
                _ => Task.FromResult(Done(window.StartDrag)))
            .Register<WindowResizePayload, Unit?>(BridgeMessageTypes.WindowStartResize,
                (p, _) => Task.FromResult(StartResize(window, p.Edge)));
    }

    private static async Task<Result<WorkspaceDto?>> PickWorkspaceAsync(IServiceProvider services, IFileDialogs dialogs, CancellationToken ct)
    {
        var folder = await dialogs.PickFolderAsync("Open workspace folder");
        if (folder is null)
        {
            return Result<WorkspaceDto?>.Success(null);
        }

        var opened = await services.GetRequiredService<OpenWorkspace>().ExecuteAsync(folder, ct);
        return opened.IsSuccess ? opened.Value : Result<WorkspaceDto?>.Failure(opened.Error!);
    }

    private static async Task<Result<ExportResultDto?>> ExportAsync(IServiceProvider services, IFileDialogs dialogs, ExportWorkspacePayload p, CancellationToken ct)
    {
        var exporter = services.GetRequiredService<ExportWorkspace>();
        var format = exporter.Formats().FirstOrDefault(f => string.Equals(f.Id, p.Format, StringComparison.OrdinalIgnoreCase));
        if (format is null)
        {
            return new Error(ErrorCodes.InvalidRequest, $"Unknown export format '{p.Format}'.");
        }

        var destination = await dialogs.PickSaveFileAsync($"Export as {format.Name}", [new FileFilter(format.Name, ["*.json"])]);
        if (destination is null)
        {
            return Result<ExportResultDto?>.Success(null);
        }

        var exported = await exporter.ExecuteAsync(new ExportWorkspaceRequest(format.Id, destination, p.IncludeEnvironments), ct);
        return exported.IsSuccess ? exported.Value : Result<ExportResultDto?>.Failure(exported.Error!);
    }

    private static async Task<Result<ImportResultDto?>> ImportAsync(IServiceProvider services, IFileDialogs dialogs, ImportCollectionPayload p, CancellationToken ct)
    {
        var source = await dialogs.PickFileAsync("Import requests", ImportFilters);
        if (source is null)
        {
            return Result<ImportResultDto?>.Success(null);
        }

        var imported = await services.GetRequiredService<ImportCollection>().ExecuteAsync(new ImportCollectionRequest(source, p.Folder), ct);
        return imported.IsSuccess ? imported.Value : Result<ImportResultDto?>.Failure(imported.Error!);
    }

    private static async Task<Result<PickedRequestFileDto?>> PickRequestFileAsync(IServiceProvider services, IFileDialogs dialogs)
    {
        var path = await dialogs.PickFileAsync("Select request body file", [new FileFilter("All files", ["*.*"])]);
        return Result<PickedRequestFileDto?>.Success(path is null ? null : services.GetRequiredService<InspectRequestFiles>().Picked([path])[0]);
    }

    private static async Task<Result<IReadOnlyList<PickedRequestFileDto>>> PickRequestFilesAsync(IServiceProvider services, IFileDialogs dialogs, bool multiple)
    {
        IReadOnlyList<string> paths;
        if (multiple)
        {
            paths = await dialogs.PickFilesAsync("Select files", [new FileFilter("All files", ["*.*"])]);
        }
        else
        {
            var path = await dialogs.PickFileAsync("Select file", [new FileFilter("All files", ["*.*"])]);
            paths = path is null ? [] : [path];
        }

        return Result<IReadOnlyList<PickedRequestFileDto>>.Success(services.GetRequiredService<InspectRequestFiles>().Picked(paths));
    }

    private static async Task<Result<SavedFileDto?>> SaveResponseBodyAsync(IServiceProvider services, IFileDialogs dialogs, string id, CancellationToken ct)
    {
        var saver = services.GetRequiredService<SaveResponseBody>();
        var fileName = saver.SuggestedFileName(id);
        if (!fileName.IsSuccess)
        {
            return fileName.Error!;
        }

        var destination = await dialogs.PickSaveFileAsync($"Save response as {fileName.Value}", SaveFilters(fileName.Value));
        if (destination is null)
        {
            return Result<SavedFileDto?>.Success(null);
        }

        var saved = await saver.ExecuteAsync(id, destination, ct);
        return saved.IsSuccess ? new SavedFileDto(saved.Value) : Result<SavedFileDto?>.Failure(saved.Error!);
    }

    private static async Task<Result<GitStatusDto>> ResolveConflictAsync(IServiceProvider services, GitResolvePayload p, CancellationToken ct)
    {
        if (ParseResolution(p.Resolution) is not { } resolution)
        {
            return new Error(BridgeErrorCodes.BadPayload, $"Unknown resolution '{p.Resolution}'; use ours, theirs or edited.");
        }

        var resolved = await services.GetRequiredService<ResolveConflict>().ExecuteAsync(new ResolveConflictRequest(p.Path, resolution), ct);
        return resolved.Map(GitStatusDto.From);
    }

    private static Result<Unit?> StartResize(IAppWindow window, string? edgeName) =>
        ParseEdge(edgeName) is { } edge
            ? Done(() => window.StartResize(edge))
            : Result<Unit?>.Failure(new Error(ErrorCodes.InvalidRequest, $"Unknown window edge '{edgeName}'."));

    /// <summary>The files the import dialog offers: Postman, Insomnia and HAR files are JSON; OpenAPI can be YAML; JMeter plans are XML.</summary>
    private static readonly IReadOnlyList<FileFilter> ImportFilters =
    [
        new("Collections, API descriptions and test plans", ["*.json", "*.har", "*.yaml", "*.yml", "*.jmx"]),
        new("All files", ["*"]),
    ];

    /// <summary>The save dialog's file types: the suggested name's extension first, then anything.</summary>
    private static IReadOnlyList<FileFilter> SaveFilters(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        var extension = dot > 0 && dot < fileName.Length - 1 ? fileName[(dot + 1)..] : null;
        return extension is null
            ? [new FileFilter("All files", ["*"])]
            : [new FileFilter($"{extension.ToUpperInvariant()} file", [$"*.{extension}"]), new FileFilter("All files", ["*"])];
    }

    private static ConflictResolution? ParseResolution(string? value) =>
        value switch
        {
            "ours" => ConflictResolution.Ours,
            "theirs" => ConflictResolution.Theirs,
            "edited" => ConflictResolution.Edited,
            _ => null,
        };

    /// <summary>Results without a value are sent as a <c>null</c> payload.</summary>
    private static Result<Unit?> Done(Action action)
    {
        action();
        return Result<Unit?>.Success(null);
    }

    /// <summary>The edge the UI names (<c>topLeft</c>, ...), or <see langword="null"/> for anything else.</summary>
    private static WindowEdge? ParseEdge(string? edge)
    {
        foreach (var value in Enum.GetValues<WindowEdge>())
        {
            if (string.Equals(value.ToString(), edge, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return null;
    }

    private static Result<Unit?> NoValue(Result<Unit> result) =>
        result.IsSuccess ? Result<Unit?>.Success(null) : Result<Unit?>.Failure(result.Error!);
}
