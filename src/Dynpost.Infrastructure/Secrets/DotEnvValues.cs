using Dynpost.Application.Common;
using System.Text;
using Dynpost.Application.Secrets;
using Dynpost.Application.Settings;
using Dynpost.Domain.Workspaces;
using static Dynpost.Infrastructure.Workspaces.WorkspaceFiles;

namespace Dynpost.Infrastructure.Secrets;

/// <summary>
/// Reads the workspace's <c>.env</c> file when the user turned that on: <c>NAME=value</c> lines,
/// optionally after <c>export</c>, with <c>#</c> comments, <c>'single'</c> (as written) and
/// <c>"double"</c> quotes (with <c>\n</c>, <c>\t</c>, <c>\"</c> and <c>\\</c> escapes). A later line
/// wins over an earlier one with the same name.
/// </summary>
public sealed class DotEnvValues(IAppSettingsStore settings) : IDotEnvValues
{
    public const string FileName = ".env";

    public async Task<IReadOnlyDictionary<string, string>> ReadAsync(string root, CancellationToken cancellationToken = default)
    {
        if ((await settings.LoadAsync(cancellationToken)).Secrets is not { UseDotEnv: true })
        {
            return new Dictionary<string, string>();
        }

        try
        {
            var text = await ReadIfExistsAsync(FullPath(root, WorkspacePath.Root.Combine(FileName)), cancellationToken);
            return text is null ? new Dictionary<string, string>() : Parse(text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Dictionary<string, string>();
        }
    }

    public async Task<Result<bool>> CopyAsync(string fromRoot, string toRoot, CancellationToken cancellationToken = default)
    {
        var source = FullPath(fromRoot, WorkspacePath.Root.Combine(FileName));
        var destination = FullPath(toRoot, WorkspacePath.Root.Combine(FileName));
        try
        {
            if (!File.Exists(source) || File.Exists(destination))
            {
                return false;
            }

            File.Copy(source, destination);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not copy the {FileName} file: {ex.Message}");
        }
    }

    internal static Dictionary<string, string> Parse(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var next = 0;
        while (next < lines.Length)
        {
            var line = lines[next].Trim();
            next++;
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line[7..].TrimStart();
            }

            var equals = line.IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            var name = line[..equals].Trim();
            var raw = line[(equals + 1)..].TrimStart();
            var value = raw.StartsWith('"') ? DoubleQuotedValue(raw, lines, ref next) : UnquotedValue(raw);

            if (name.Length > 0 && !name.Any(char.IsWhiteSpace))
            {
                values[name] = value;
            }
        }

        return values;
    }

    /// <summary>A double-quoted value, which may go on over several lines (<paramref name="next"/> moves past them).</summary>
    private static string DoubleQuotedValue(string raw, string[] lines, ref int next)
    {
        var builder = new StringBuilder();
        var rest = raw[1..];
        while (!AppendDoubleQuoted(rest, builder) && next < lines.Length)
        {
            builder.Append('\n');
            rest = lines[next];
            next++;
        }

        return builder.ToString();
    }

    /// <summary>A single-quoted value, taken as written, or a plain one, up to a comment.</summary>
    private static string UnquotedValue(string raw)
    {
        if (raw.StartsWith('\''))
        {
            var end = raw.IndexOf('\'', 1);
            return end < 0 ? raw[1..] : raw[1..end];
        }

        var comment = raw.IndexOf(" #", StringComparison.Ordinal);
        return (comment < 0 ? raw : raw[..comment]).TrimEnd();
    }

    /// <summary>Appends a double-quoted value's text up to its closing quote; returns whether it was found.</summary>
    private static bool AppendDoubleQuoted(string text, StringBuilder builder)
    {
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '"')
            {
                return true;
            }

            if (c == '\\' && i + 1 < text.Length)
            {
                i++;
                builder.Append(text[i] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    var other => other,
                });
            }
            else
            {
                builder.Append(c);
            }

            i++;
        }

        return false;
    }
}
