using Dynpost.Application.Common;
using Dynpost.Application.Environments;
using Dynpost.Application.Folders;
using Dynpost.Application.History;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Environments;
using Dynpost.Domain.Http;
using Dynpost.Domain.Requests;
using Dynpost.Domain.Workspaces;

namespace Dynpost.Application.Interchange;

/// <param name="Format">The id of an <see cref="ICollectionExporter"/>, e.g. <c>postman</c>.</param>
/// <param name="Destination">The full path of the file to write, chosen by the user.</param>
/// <param name="IncludeEnvironments">Whether to export the environments too (secret values never are).</param>
public sealed record ExportWorkspaceRequest(string Format, string Destination, bool IncludeEnvironments = true);

/// <summary>
/// Exports the open workspace's requests (and environments) to a file other apps can import.
/// Request files that can't be read are skipped and reported. Values of secret variables are never
/// exported: the variables are, with empty values. Each request is exported with the headers and
/// auth it inherits from its folders, as it is sent.
/// </summary>
public sealed class ExportWorkspace(
    IWorkspaceRepository repository,
    IEnvironmentStore environments,
    IExternalFiles files,
    IEnumerable<ICollectionExporter> exporters,
    CurrentWorkspace current,
    FolderInheritance inheritance,
    ActiveEnvironment? environment = null,
    IHistoryStore? history = null,
    TimeProvider? time = null)
{
    private const int MaxAttempts = 1000;

    /// <summary>The formats <see cref="ExecuteAsync"/> can write.</summary>
    public IReadOnlyList<ExportFormatDto> Formats() =>
        exporters.Select(exporter => new ExportFormatDto(exporter.Id, exporter.Name, exporter.Extension)).ToList();

    public async Task<Result<ExportResultDto>> ExecuteAsync(ExportWorkspaceRequest request, CancellationToken cancellationToken = default)
    {
        var root = current.RequireRoot();
        if (!root.IsSuccess)
        {
            return root.Error!;
        }

        var exporter = exporters.FirstOrDefault(e => string.Equals(e.Id, request.Format, StringComparison.OrdinalIgnoreCase));
        if (exporter is null)
        {
            return new Error(ErrorCodes.InvalidRequest, $"Unknown export format '{request.Format}'.");
        }

        if (string.IsNullOrWhiteSpace(request.Destination))
        {
            return new Error(ErrorCodes.InvalidPath, "Choose a file to export to.");
        }

        var warnings = new List<string>();
        var entries = await repository.ListAsync(root.Value, cancellationToken);
        if (!entries.IsSuccess)
        {
            return entries.Error!;
        }

        var name = WorkspaceTreeBuilder.WorkspaceName(root.Value);
        var foldersWithVariables = new List<WorkspacePath>();
        List<ExportedExchange>? exchanges = exporter.NeedsExchanges ? [] : null;
        var variables = exchanges is null ? Result<ActiveVariables>.Success(ActiveVariables.None) : await ExchangeVariablesAsync(cancellationToken);
        if (!variables.IsSuccess)
        {
            return variables.Error!;
        }

        var context = new FolderExportContext(
            root.Value,
            warnings,
            foldersWithVariables,
            exchanges is null ? null : (exchanges, variables.Value));
        var folder = await ToFolderAsync(context, name, WorkspaceLayout.RequestsRoot, entries.Value, cancellationToken);

        var exported = request.IncludeEnvironments
            ? await EnvironmentsAsync(root.Value, warnings, cancellationToken)
            : Result<List<EnvironmentDefinition>>.Success([]);
        if (!exported.IsSuccess)
        {
            return exported.Error!;
        }

        var output = exporter.Export(new RequestCollection(folder, exported.Value) { Exchanges = exchanges ?? [] });
        warnings.AddRange(output.Warnings);
        AddLeftOutWarnings(warnings, foldersWithVariables.Count, CountCapturing(folder));

        var destination = HasExtension(request.Destination) ? request.Destination : request.Destination + exporter.Extension;
        var written = await files.WriteTextAsync(destination, output.Content, cancellationToken);
        if (!written.IsSuccess)
        {
            return written.Error!;
        }

        var paths = await WriteCompanionsAsync(destination, output.Companions, warnings, cancellationToken);
        if (!paths.IsSuccess)
        {
            return paths.Error!;
        }

        return new ExportResultDto(destination, paths.Value, folder.RequestCount, exported.Value.Count, warnings);
    }

    /// <summary>The variables recorded exchanges are resolved with: the active environment's, if any.</summary>
    private async Task<Result<ActiveVariables>> ExchangeVariablesAsync(CancellationToken cancellationToken) =>
        environment is null ? ActiveVariables.None : await environment.LoadAsync(cancellationToken);

    /// <summary>The workspace's environments without secret values; those that can't be read are warned about.</summary>
    private async Task<Result<List<EnvironmentDefinition>>> EnvironmentsAsync(string root, List<string> warnings, CancellationToken cancellationToken)
    {
        var list = await environments.ListAsync(root, cancellationToken);
        if (!list.IsSuccess)
        {
            return list.Error!;
        }

        var exported = new List<EnvironmentDefinition>();
        foreach (var file in list.Value)
        {
            if (!file.Environment.IsSuccess)
            {
                warnings.Add($"Skipped the environment '{file.Id}': {file.Environment.Error!.Message}");
                continue;
            }

            // The store reads secret variables without values; make sure of it.
            exported.Add(file.Environment.Value with
            {
                Variables = file.Environment.Value.Variables
                    .Select(v => v.Secret ? v with { Value = string.Empty } : v)
                    .ToList(),
            });
        }

        return exported;
    }

    /// <summary>Warns about what the export leaves out: folder variables and response captures.</summary>
    private static void AddLeftOutWarnings(List<string> warnings, int foldersWithVariables, int capturing)
    {
        if (foldersWithVariables > 0)
        {
            warnings.Add(foldersWithVariables == 1
                ? "1 folder sets variables; folder variables are not exported, so its requests keep their {{references}}."
                : $"{foldersWithVariables} folders set variables; folder variables are not exported, so their requests keep their {{{{references}}}}.");
        }

        if (capturing > 0)
        {
            warnings.Add(capturing == 1
                ? "1 request captures response values; captures are not exported."
                : $"{capturing} requests capture response values; captures are not exported.");
        }
    }

    /// <summary>Writes the files that go with the export next to it; returns the paths of all written files.</summary>
    private async Task<Result<List<string>>> WriteCompanionsAsync(
        string destination,
        IReadOnlyList<ExportedFile> companions,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var paths = new List<string> { destination };
        var directory = Path.GetDirectoryName(destination) ?? string.Empty;
        foreach (var companion in companions)
        {
            var path = FreeFilePath(directory, companion.FileName, paths);
            if (path is null)
            {
                warnings.Add($"Could not find a free file name for '{companion.FileName}'.");
                continue;
            }

            var written = await files.WriteTextAsync(path, companion.Content, cancellationToken);
            if (!written.IsSuccess)
            {
                return written.Error!;
            }

            paths.Add(path);
        }

        return paths;
    }

    private static int CountCapturing(CollectionFolder folder) =>
        folder.Requests.Count(r => r.Captures.Count > 0) + folder.Folders.Sum(CountCapturing);

    private async Task<CollectionFolder> ToFolderAsync(
        FolderExportContext context,
        string name,
        WorkspacePath path,
        IReadOnlyList<WorkspaceEntry> entries,
        CancellationToken cancellationToken)
    {
        var inherited = await inheritance.ForFolderAsync(context.Root, path, cancellationToken);
        if (inherited.IsSuccess && inherited.Value.Variables.Any(variable => variable.Folder == path))
        {
            context.FoldersWithVariables.Add(path);
        }

        if (!inherited.IsSuccess)
        {
            context.Warnings.Add($"The requests in '{path}' were exported without their folder defaults: {inherited.Error!.Message}");
        }

        var defaults = inherited.IsSuccess ? inherited.Value : InheritedDefaults.None;
        var folders = new List<CollectionFolder>();
        var requests = new List<HttpRequestDefinition>();
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case FolderEntry folder:
                    folders.Add(await ToFolderAsync(context, folder.Path.FileName, folder.Path, folder.Children, cancellationToken));
                    break;
                case RequestFileEntry { Request.IsSuccess: true } file:
                    var applied = defaults.Apply(file.Request.Value);
                    requests.Add(applied);
                    if (context.Exchanges is { } recorded)
                    {
                        recorded.List.Add(await ExchangeAsync(context.Root, file.Path, applied, defaults, recorded.Variables, cancellationToken));
                    }

                    break;
                case RequestFileEntry file:
                    context.Warnings.Add($"Skipped '{file.Path}': {file.Request.Error!.Message}");
                    break;
            }
        }

        return new CollectionFolder(name, folders, requests);
    }

    private sealed record FolderExportContext(
        string Root,
        List<string> Warnings,
        List<WorkspacePath> FoldersWithVariables,
        (List<ExportedExchange> List, ActiveVariables Variables)? Exchanges);

    /// <summary>
    /// A request resolved as it is sent (secrets and credentials masked), with the latest response
    /// of its history.
    /// </summary>
    private async Task<ExportedExchange> ExchangeAsync(
        string root,
        WorkspacePath path,
        HttpRequestDefinition request,
        InheritedDefaults defaults,
        ActiveVariables environment,
        CancellationToken cancellationToken)
    {
        HistoryEntryDetailsDto? latest = null;
        if (history is not null)
        {
            var entries = await history.ListAsync(root, path, cancellationToken);
            if (entries.IsSuccess && entries.Value.Count > 0)
            {
                var loaded = await history.LoadAsync(root, path, entries.Value[0].Id, cancellationToken);
                latest = loaded.IsSuccess ? loaded.Value : null;
            }
        }

        var variables = FolderInheritance.WithVariables(defaults, environment);
        if (!variables.IsSuccess)
        {
            return new ExportedExchange(request.Name, path.Value, null, latest, variables.Error!.Message);
        }

        var values = DynamicVariables.With(variables.Value.Values, (time ?? TimeProvider.System).GetUtcNow(), Random.Shared);
        var prepared = RequestPreparation.Prepare(request, values, request.Auth is OAuth2Auth ? CopyAsCurl.AccessTokenPlaceholder : null, root);
        if (!prepared.IsValid)
        {
            return new ExportedExchange(
                request.Name,
                path.Value,
                null,
                latest,
                variables.Value.Explain(prepared.Errors, prepared.MissingVariables));
        }

        var command = CurlCommands.Masked(CurlCommands.Resolved(prepared.Request!), request.Auth, values, variables.Value.SecretValues ?? []);
        return new ExportedExchange(request.Name, path.Value, command, latest);
    }

    private static bool HasExtension(string path) => Path.GetExtension(path).Length > 1;

    /// <summary>
    /// A path for <paramref name="fileName"/> in <paramref name="directory"/> that doesn't exist and
    /// isn't one of <paramref name="taken"/>: <c>dev.postman_environment.json</c>, then
    /// <c>dev-2.postman_environment.json</c>, …
    /// </summary>
    private string? FreeFilePath(string directory, string fileName, IReadOnlyCollection<string> taken)
    {
        var dot = fileName.IndexOf('.', 1);
        var stem = dot < 0 ? fileName : fileName[..dot];
        var extension = dot < 0 ? string.Empty : fileName[dot..];
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var candidate = Path.Combine(directory, attempt == 1 ? fileName : $"{stem}-{attempt}{extension}");
            if (!files.Exists(candidate) && !taken.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }
}
