using System.Text.RegularExpressions;
using Dynpost.Application.Common;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Workspaces;
using Dynpost.Infrastructure.Git;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using static Dynpost.Infrastructure.Workspaces.WorkspaceFiles;

namespace Dynpost.Infrastructure.Workspaces;

/// <summary>
/// Keeps a workspace's layout version as <c>layout</c> in its <c>dynpost.yaml</c>, and finds the
/// files of the old layout, where requests and run plans could be in any folder.
/// </summary>
public sealed partial class FileSystemWorkspaceLayoutStore : IWorkspaceLayoutStore
{
    private const string LayoutKey = "layout";

    private readonly Func<string, bool> _directoryExists;

    public FileSystemWorkspaceLayoutStore()
        : this(Directory.Exists)
    {
    }

    /// <param name="directoryExists">
    /// Whether a folder exists, which on a case-insensitive file system ignores the case of its
    /// name; tests replace it to stand in for one.
    /// </param>
    internal FileSystemWorkspaceLayoutStore(Func<string, bool> directoryExists) => _directoryExists = directoryExists;

    /// <summary>The top-level keys of a request file; a YAML file with only these keys is a request.</summary>
    private static readonly HashSet<string> RequestKeys = new(StringComparer.Ordinal)
    {
        "name", "method", "url", "params", "headers", "auth", "body", "capture", "description",
    };

    private static WorkspacePath WorkspaceFile { get; } = WorkspacePath.Root.Combine(WorkspaceLayout.WorkspaceFile);

    public async Task<Result<int>> ReadVersionAsync(string root, CancellationToken cancellationToken = default)
    {
        string? text;
        try
        {
            text = await ReadIfExistsAsync(FullPath(root, WorkspaceFile), cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not read '{WorkspaceLayout.WorkspaceFile}': {ex.Message}");
        }

        var match = text is null ? null : LayoutLine().Match(text);
        return match is { Success: true } && int.TryParse(match.Groups["version"].Value, out var version) ? version : 1;
    }

    public async Task<Result<Unit>> WriteVersionAsync(string root, int version, CancellationToken cancellationToken = default)
    {
        var line = $"{LayoutKey}: {version}";
        try
        {
            var fullPath = FullPath(root, WorkspaceFile);
            var text = (await ReadIfExistsAsync(fullPath, cancellationToken)) ?? string.Empty;
            // Match the file's line endings (git checks files out with CRLF on Windows), so the
            // change is one line.
            var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var separator = text.Length == 0 || text.EndsWith('\n') ? string.Empty : newline;
            var updated = LayoutLine().IsMatch(text)
                ? LayoutLine().Replace(text, line, 1)
                : text + separator + line + newline;
            await WriteIfChangedAsync(fullPath, updated, cancellationToken);
            return Unit.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not write '{WorkspaceLayout.WorkspaceFile}': {ex.Message}");
        }
    }

    public async Task<Result<Unit>> RenameLegacyFilesAsync(string root, CancellationToken cancellationToken = default)
    {
        try
        {
            var legacyFile = Path.Combine(root, WorkspaceLayout.LegacyWorkspaceFile);
            var file = Path.Combine(root, WorkspaceLayout.WorkspaceFile);
            if (File.Exists(legacyFile) && !File.Exists(file) && !Directory.Exists(file))
            {
                File.Move(legacyFile, file);
            }

            var legacyFolder = Path.Combine(root, WorkspaceLayout.LegacyLocalFolder);
            var folder = Path.Combine(root, WorkspaceLayout.LocalFolder);
            if (Directory.Exists(legacyFolder) && !Directory.Exists(folder) && !File.Exists(folder))
            {
                Directory.Move(legacyFolder, folder);
            }

            await GitIgnoreFile.RenameLegacyFolderAsync(root, cancellationToken);
            return Unit.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not rename the files of the app's former name: {ex.Message}");
        }
    }

    public Result<IReadOnlyList<MiscasedSystemFolder>> FindMiscasedSystemFolders(string root)
    {
        try
        {
            var names = new DirectoryInfo(root).EnumerateDirectories().Select(d => d.Name).ToList();
            var found = new List<MiscasedSystemFolder>();
            foreach (var expected in WorkspaceLayout.SystemFolders)
            {
                if (names.Contains(expected, StringComparer.Ordinal))
                {
                    continue;
                }

                var matches = names.Where(n => string.Equals(n, expected, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 1)
                {
                    found.Add(new MiscasedSystemFolder(matches[0], expected));
                }
            }

            return found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not look through the workspace folder: {ex.Message}");
        }
    }

    public Result<Unit> RenameRootFolder(string root, string from, string to)
    {
        var source = Path.Combine(root, from);
        var target = Path.Combine(root, to);
        // Through a temporary name: a rename that only changes case is the same path on a
        // case-insensitive file system.
        var temporary = Path.Combine(root, $"{from}.{Guid.NewGuid():N}");
        try
        {
            Directory.Move(source, temporary);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not rename '{from}' to '{to}': {ex.Message}");
        }

        try
        {
            Directory.Move(temporary, target);
            return Unit.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                Directory.Move(temporary, source);
            }
            catch (Exception restore) when (restore is IOException or UnauthorizedAccessException)
            {
                // Left under the temporary name; the error below says what failed.
            }

            return new Error(ErrorCodes.Io, $"Could not rename '{from}' to '{to}': {ex.Message}");
        }
    }

    public async Task<Result<LegacyLayoutScan>> ScanLegacyAsync(string root, CancellationToken cancellationToken = default)
    {
        var scanner = new LegacyScanner(root, _directoryExists, cancellationToken);
        try
        {
            await scanner.ScanAsync(WorkspacePath.Root, root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not look through the workspace folder: {ex.Message}");
        }

        return new LegacyLayoutScan(scanner.Requests, scanner.Plans, scanner.Empty);
    }

    /// <summary>Looks through a workspace for files and folders that are out of place in the current layout.</summary>
    private sealed class LegacyScanner(string root, Func<string, bool> directoryExists, CancellationToken cancellationToken)
    {
        public List<WorkspacePath> Requests { get; } = [];

        public List<WorkspacePath> Plans { get; } = [];

        public List<WorkspacePath> Empty { get; } = [];

        /// <summary>
        /// Returns whether the folder holds any file other than OS clutter, at any depth. The folder
        /// is read at its path on disk; the workspace path names it as the app does, which differs
        /// for an area folder spelled in another case (see AreaFolderName).
        /// </summary>
        public async Task<bool> ScanAsync(WorkspacePath folder, string fullPath)
        {
            var holdsFiles = false;
            var infos = new DirectoryInfo(fullPath).EnumerateFileSystemInfos().OrderBy(i => i.Name, StringComparer.Ordinal).ToList();
            foreach (var info in infos)
            {
                cancellationToken.ThrowIfCancellationRequested();
                holdsFiles |= await ScanEntryAsync(folder, info, infos);
            }

            return holdsFiles;
        }

        /// <summary>Records one entry of a folder; returns whether it is (or holds) a file that counts.</summary>
        private async Task<bool> ScanEntryAsync(WorkspacePath folder, FileSystemInfo info, List<FileSystemInfo> siblings)
        {
            if (!WorkspacePath.TryParse(info.Name, out var parsed) || parsed.Value != info.Name)
            {
                return true;
            }

            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }

            if (info is not DirectoryInfo)
            {
                return await ScanFileAsync(folder, folder.Combine(info.Name), info);
            }

            var path = folder.IsRoot && AreaFolderName(root, info.Name, siblings, directoryExists) is { } area
                ? WorkspacePath.Root.Combine(area)
                : folder.Combine(info.Name);
            if (info.Name.StartsWith('.')
                || (folder.IsRoot && string.Equals(info.Name, WorkspaceLayout.EnvironmentsFolder, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            var childHoldsFiles = await ScanAsync(path, info.FullName);
            if (!childHoldsFiles && !IsInArea(path))
            {
                Empty.Add(path);
            }

            return childHoldsFiles;
        }

        private async Task<bool> ScanFileAsync(WorkspacePath folder, WorkspacePath path, FileSystemInfo info)
        {
            if (WorkspaceLayout.IsRunPlanFileName(info.Name))
            {
                if (!WorkspaceLayout.IsRunPlanPath(path))
                {
                    Plans.Add(path);
                }
            }
            else if (string.Equals(info.Name, WorkspaceLayout.FolderDefaultsFile, StringComparison.OrdinalIgnoreCase))
            {
                if (!IsInArea(path.Parent, WorkspaceLayout.RequestsRoot))
                {
                    Requests.Add(path);
                }
            }
            else if (WorkspaceLayout.IsRequestFile(folder, info.Name)
                && !WorkspaceLayout.IsRequestPath(path)
                && await LooksLikeRequestAsync(info.FullName, cancellationToken))
            {
                Requests.Add(path);
            }

            return !WorkspaceLayout.IsClutterFile(info.Name);
        }
    }

    /// <summary>
    /// The area folder (<c>requests</c> or <c>plans</c>) a root folder named <paramref name="name"/>
    /// is, or <c>null</c>. On a case-insensitive file system (Windows, macOS) a folder spelled
    /// differently, such as <c>Requests</c>, is that area: the app opens it by the area's name, so
    /// its files are already in place and must not be moved into a nested <c>requests/Requests</c>.
    /// </summary>
    private static string? AreaFolderName(
        string root,
        string name,
        IReadOnlyList<FileSystemInfo> siblings,
        Func<string, bool> directoryExists)
    {
        foreach (var area in (string[])[WorkspaceLayout.RequestsFolder, WorkspaceLayout.PlansFolder])
        {
            if (string.Equals(name, area, StringComparison.Ordinal))
            {
                return area;
            }

            // The folder is the area only when the area's own name resolves to it: there is no
            // folder spelled exactly like the area, yet one by that name exists.
            if (string.Equals(name, area, StringComparison.OrdinalIgnoreCase)
                && !siblings.Any(s => string.Equals(s.Name, area, StringComparison.Ordinal))
                && directoryExists(Path.Combine(root, area)))
            {
                return area;
            }
        }

        return null;
    }

    private static bool IsInArea(WorkspacePath path) =>
        IsInArea(path, WorkspaceLayout.RequestsRoot) || IsInArea(path, WorkspaceLayout.PlansRoot);

    private static bool IsInArea(WorkspacePath path, WorkspacePath area) =>
        path == area || path.Value.StartsWith(area.Value + "/", StringComparison.Ordinal);

    /// <summary>
    /// Whether a YAML file is a Dynpost request: a mapping with a <c>method</c>, or with only the
    /// keys requests have. Other YAML files (CI or compose files, OpenAPI documents) are left alone.
    /// </summary>
    private static async Task<bool> LooksLikeRequestAsync(string fullPath, CancellationToken cancellationToken)
    {
        var text = await File.ReadAllTextAsync(fullPath, Utf8NoBom, cancellationToken);
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode { Children.Count: > 0 } mapping)
            {
                return false;
            }

            var keys = mapping.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value ?? string.Empty).ToList();
            return keys.Count == mapping.Children.Count && (keys.Contains("method") || keys.All(RequestKeys.Contains));
        }
        catch (YamlException)
        {
            return false;
        }
    }

    /// <summary>
    /// The <c>layout</c> line. A multiline <c>$</c> only matches before <c>\n</c>, so a CRLF line
    /// end (as git checks files out on Windows with <c>core.autocrlf</c>) is allowed for and left
    /// out of the match, which keeps it when the line is replaced.
    /// </summary>
    [GeneratedRegex(@"^layout:[ \t]*(?<version>\d+)[ \t]*(?=\r?$)", RegexOptions.Multiline)]
    private static partial Regex LayoutLine();
}
