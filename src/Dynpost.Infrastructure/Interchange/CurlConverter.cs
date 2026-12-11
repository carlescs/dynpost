using System.Globalization;
using System.Text;
using Dynpost.Application.Common;
using Dynpost.Application.Interchange;
using Dynpost.Domain.Requests;

namespace Dynpost.Infrastructure.Interchange;

/// <summary>
/// Reads and writes cURL commands. Reading understands POSIX shell quoting (single and double
/// quotes, <c>$'…'</c>, backslashes), Windows cmd (<c>^</c> escapes and line breaks) and PowerShell
/// (backtick line breaks, <c>curl.exe</c>), and the options that describe a request; output-only
/// options are ignored, and any other option is reported.
/// </summary>
public sealed class CurlConverter : ICurlConverter
{
    /// <summary>Options that take a value and only change what curl prints or where it writes.</summary>
    private static readonly HashSet<string> IgnoredWithValue = new(StringComparer.Ordinal)
    {
        "-o", "--output", "-w", "--write-out", "--connect-timeout", "--retry", "--retry-delay", "--retry-max-time",
        "-c", "--cookie-jar", "-D", "--dump-header", "--trace", "--trace-ascii", "--stderr", "--limit-rate",
    };

    /// <summary>Options without a value that only change what curl prints, or that Dynpost does anyway.</summary>
    private static readonly HashSet<string> IgnoredFlags = new(StringComparer.Ordinal)
    {
        "-s", "--silent", "-S", "--show-error", "-v", "--verbose", "-i", "--include", "--compressed", "-#",
        "--progress-bar", "-f", "--fail", "--fail-with-body", "-N", "--no-buffer", "-O", "--remote-name",
        "--globoff", "-g", "--no-progress-meter", "-q", "--disable", "--http1.1", "--basic", "--location-trusted",
    };

    /// <summary>Short options that take a value (the rest of a short-option group is that value).</summary>
    private const string ShortWithValue = "XHdFuAbemowcDKrUyYzEtT";

    public Result<ParsedCurl> Parse(string command)
    {
        List<string> words;
        try
        {
            words = Tokenize(command);
        }
        catch (FormatException ex)
        {
            return new Error(ErrorCodes.InvalidRequest, $"The cURL command can't be read: {ex.Message}");
        }

        if (words.Count == 0 || !IsCurl(words[0]))
        {
            return new Error(ErrorCodes.InvalidRequest, "Paste a command that starts with 'curl'.");
        }

        var options = ReadOptions(words);
        return options.IsSuccess ? options.Value.ToRequest() : options.Error!;
    }

    /// <summary>Applies the command's words after <c>curl</c>; an error when an option's value is missing or invalid.</summary>
    private static Result<CurlOptions> ReadOptions(List<string> words)
    {
        var options = new CurlOptions();
        for (var i = 1; i < words.Count; i++)
        {
            ExpandShortGroup(words, i);
            var word = words[i];
            string? inline = null;
            if (word.StartsWith("--", StringComparison.Ordinal) && word.IndexOf('=') is var eq and > 2)
            {
                inline = word[(eq + 1)..];
                word = word[..eq];
            }

            var values = new OptionValues(words, i, inline);
            try
            {
                options.Apply(word, values.Next);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                return new Error(ErrorCodes.InvalidRequest, $"'{word}' needs a valid value.");
            }

            i = values.Index;
        }

        return options;
    }

    /// <summary>
    /// Reads an option's value: the one written after <c>=</c>, else the next word (and
    /// <see cref="Index"/> moves past it).
    /// </summary>
    private sealed class OptionValues(List<string> words, int index, string? inline)
    {
        public int Index { get; private set; } = index;

        public string Next()
        {
            if (inline is not null)
            {
                return inline;
            }

            if (Index + 1 >= words.Count)
            {
                throw new FormatException($"'{words[Index]}' needs a value.");
            }

            return words[++Index];
        }
    }

    /// <summary>
    /// Expands a group of short options at <paramref name="index"/> (-sSL) into separate words,
    /// splitting off an attached value (-XPOST, -HAccept:x).
    /// </summary>
    private static void ExpandShortGroup(List<string> words, int index)
    {
        var word = words[index];
        if (word.Length <= 2 || word[0] != '-' || word[1] == '-')
        {
            return;
        }

        var group = word[1..];
        var expanded = new List<string>();
        for (var j = 0; j < group.Length; j++)
        {
            expanded.Add("-" + group[j]);
            if (ShortWithValue.Contains(group[j], StringComparison.Ordinal))
            {
                if (j + 1 < group.Length)
                {
                    expanded.Add(group[(j + 1)..]);
                }

                break;
            }
        }

        words.RemoveAt(index);
        words.InsertRange(index, expanded);
    }

    /// <summary>What a cURL command's options say about the request, collected while reading them.</summary>
    private sealed class CurlOptions
    {
        private readonly List<string> _warnings = [];
        private readonly List<(string Kind, string Value)> _data = [];
        private readonly List<FormField> _form = [];
        private List<KeyValueEntry> _headers = [];
        private string? _method;
        private string? _url;
        private string? _user;
        private bool _digest;
        private bool _get;
        private bool _head;
        private bool _json;
        private RequestSettings _settings = RequestSettings.Inherit;

        /// <summary>Applies one option (or the URL); <paramref name="arg"/> reads its value.</summary>
        public void Apply(string word, Func<string> arg)
        {
            switch (word)
            {
                case "-X" or "--request":
                    _method = arg().ToUpperInvariant();
                    break;
                case "-H" or "--header":
                    AddHeader(arg());
                    break;
                case "-d" or "--data" or "--data-ascii":
                    _data.Add(("data", arg()));
                    break;
                case "--data-raw":
                    _data.Add(("raw", arg()));
                    break;
                case "--data-binary":
                    _data.Add(("binary", arg()));
                    break;
                case "--data-urlencode":
                    _data.Add(("urlencode", arg()));
                    break;
                case "--json":
                    _data.Add(("raw", arg()));
                    _json = true;
                    break;
                case "-F" or "--form":
                    _form.Add(FormFieldOf(arg(), literal: false, _warnings));
                    break;
                case "--form-string":
                    _form.Add(FormFieldOf(arg(), literal: true, _warnings));
                    break;
                case "-u" or "--user":
                    _user = arg();
                    break;
                case "--digest":
                    _digest = true;
                    break;
                case "-G" or "--get":
                    _get = true;
                    break;
                case "-I" or "--head":
                    _head = true;
                    break;
                case "-k" or "--insecure":
                    _settings = _settings with { VerifyTls = false };
                    break;
                case "-L" or "--location":
                    // Dynpost follows redirects by default.
                    break;
                case "--max-redirs":
                    _settings = _settings with { MaxRedirects = int.Parse(arg(), CultureInfo.InvariantCulture) };
                    break;
                case "-m" or "--max-time":
                    _settings = _settings with { Timeout = TimeSpan.FromSeconds(double.Parse(arg(), CultureInfo.InvariantCulture)) };
                    break;
                case "--http2" or "--http2-prior-knowledge":
                    _settings = _settings with { HttpVersion = HttpVersionPreference.Http2 };
                    break;
                case "--url":
                    _url = arg();
                    break;
                case "-A" or "--user-agent":
                    _headers.Add(new KeyValueEntry("User-Agent", arg()));
                    break;
                case "-e" or "--referer":
                    _headers.Add(new KeyValueEntry("Referer", arg()));
                    break;
                case "-b" or "--cookie":
                    AddCookie(arg());
                    break;
                case "--oauth2-bearer":
                    _headers.Add(new KeyValueEntry("Authorization", $"Bearer {arg()}"));
                    break;
                default:
                    ApplyOther(word, arg);
                    break;
            }
        }

        /// <summary>Skips options Dynpost ignores or doesn't support; any other word is the URL.</summary>
        private void ApplyOther(string word, Func<string> arg)
        {
            if (IgnoredWithValue.Contains(word))
            {
                arg();
                return;
            }

            // An ignored flag only changes what curl prints, or Dynpost does it anyway.
            if (IgnoredFlags.Contains(word))
            {
                return;
            }

            if (word.StartsWith('-') && word.Length > 1)
            {
                _warnings.Add($"Skipped {word}: Dynpost doesn't support it.");
                return;
            }

            AddUrl(word);
        }

        private void AddHeader(string header)
        {
            var colon = header.IndexOf(':');
            if (colon > 0)
            {
                _headers.Add(new KeyValueEntry(header[..colon].Trim(), header[(colon + 1)..].Trim()));
            }
            else if (header.EndsWith(';'))
            {
                _headers.Add(new KeyValueEntry(header.TrimEnd(';').Trim(), string.Empty));
            }
        }

        private void AddCookie(string cookie)
        {
            if (cookie.Contains('='))
            {
                _headers.Add(new KeyValueEntry("Cookie", cookie));
            }
            else
            {
                _warnings.Add($"Skipped --cookie {cookie}: Dynpost can't read cookies from a file.");
            }
        }

        private void AddUrl(string word)
        {
            if (_url is null)
            {
                _url = word;
            }
            else
            {
                _warnings.Add($"Skipped the extra URL {word}: a request has one URL.");
            }
        }

        /// <summary>The request the options describe.</summary>
        public Result<ParsedCurl> ToRequest()
        {
            if (string.IsNullOrWhiteSpace(_url))
            {
                return new Error(ErrorCodes.InvalidRequest, "The cURL command has no URL.");
            }

            var (baseUrl, query) = InterchangeText.SplitQuery(_url.Trim());
            if (_get && _data.Count > 0)
            {
                // -G sends the data as the query string.
                foreach (var (_, value) in _data)
                {
                    query.AddRange(UrlEncodedPairs(value).Select(f => new KeyValueEntry(f.Name, f.Value)));
                }

                _data.Clear();
            }

            var body = Body();
            if (_json)
            {
                _headers = AddUnlessSet(_headers, "Content-Type", "application/json");
                _headers = AddUnlessSet(_headers, "Accept", "application/json");
            }

            var auth = Auth();
            var methodName = _method ?? DefaultMethod(body);
            if (!RequestMethods.TryParse(methodName, out var requestMethod))
            {
                return new Error(ErrorCodes.InvalidRequest, $"Dynpost doesn't support the {methodName} method.");
            }

            var request = new HttpRequestDefinition(
                RequestName(requestMethod, baseUrl),
                requestMethod,
                baseUrl,
                query,
                InterchangeText.WithoutImpliedContentType(_headers, body.Type),
                auth,
                body)
            {
                Settings = _settings,
            };
            request = request with { PathParams = PathParameters.Sync(request.Url, []) };

            var errors = request.Validate();
            return errors.Count > 0
                ? new Error(ErrorCodes.InvalidRequest, string.Join(" ", errors))
                : new ParsedCurl(request, _warnings);
        }

        private string DefaultMethod(RequestBody body)
        {
            if (_head)
            {
                return "HEAD";
            }

            return body.Type != BodyType.None ? "POST" : "GET";
        }

        private RequestBody Body()
        {
            if (_form.Count > 0)
            {
                if (_data.Count > 0)
                {
                    _warnings.Add("Skipped the -d data: the command also sends a multipart (-F) body.");
                }

                return RequestBody.WithFields(BodyType.Form, _form);
            }

            if (_data.Count == 0)
            {
                return RequestBody.None;
            }

            var contentType = _headers.LastOrDefault(h => string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
            return DataBody(_data, contentType, _json, _warnings);
        }

        /// <summary>The auth -u sets, or that a plain Bearer or Basic header becomes (so the editor shows it).</summary>
        private RequestAuth Auth()
        {
            if (_user is not null)
            {
                var separator = _user.IndexOf(':');
                var name = separator < 0 ? _user : _user[..separator];
                var password = separator < 0 ? string.Empty : _user[(separator + 1)..];
                return _digest ? new DigestAuth(name, password) : new BasicAuth(name, password);
            }

            if (_headers.FirstOrDefault(h => string.Equals(h.Key, "Authorization", StringComparison.OrdinalIgnoreCase)) is not { } authorization)
            {
                return RequestAuth.Inherit;
            }

            var value = authorization.Value;
            RequestAuth? auth = null;
            if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                auth = new BearerAuth(value[7..].Trim());
            }
            else if (value.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) && DecodeBasic(value[6..].Trim()) is { } basic)
            {
                auth = new BasicAuth(basic.Name, basic.Password);
            }

            if (auth is null)
            {
                return RequestAuth.Inherit;
            }

            _headers.Remove(authorization);
            return auth;
        }
    }

    public string Write(CurlCommand command, CurlShell shell)
    {
        var parts = new List<string> { shell == CurlShell.PowerShell ? "curl.exe" : "curl" };
        var bodyImpliesPost = command.Body is not null;
        if (!(command.Method == "GET" && !bodyImpliesPost) && !(command.Method == "POST" && bodyImpliesPost))
        {
            parts.Add($"-X {command.Method}");
        }

        parts.Add(Quote(command.Url, shell));
        foreach (var (name, value) in command.Headers)
        {
            parts.Add($"-H {Quote($"{name}: {value}", shell)}");
        }

        if (command.User is { } user)
        {
            if (command.Digest)
            {
                parts.Add("--digest");
            }

            parts.Add($"-u {Quote($"{user.Name}:{user.Password}", shell)}");
        }

        AddBody(parts, command.Body, shell);

        if (command.FollowRedirects)
        {
            parts.Add("-L");
        }

        if (command.Insecure)
        {
            parts.Add("-k");
        }

        if (command.Http2)
        {
            parts.Add("--http2");
        }

        if (command.MaxTime is { } maxTime && maxTime > TimeSpan.Zero)
        {
            parts.Add($"--max-time {maxTime.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)}");
        }

        var continuation = shell switch
        {
            CurlShell.Cmd => " ^\n  ",
            CurlShell.PowerShell => " `\n  ",
            _ => " \\\n  ",
        };
        return string.Join(continuation, parts);
    }

    private static void AddBody(List<string> parts, CurlBody? body, CurlShell shell)
    {
        switch (body)
        {
            case CurlTextBody text:
                parts.Add($"--data-raw {Quote(text.Text, shell)}");
                break;
            case CurlFileBody file:
                parts.Add($"--data-binary {Quote("@" + file.Path, shell)}");
                break;
            case CurlUrlEncodedBody fields:
                parts.AddRange(fields.Fields.Select(field => field.Encode
                    ? $"--data-urlencode {Quote($"{field.Name}={field.Value}", shell)}"
                    : $"--data-raw {Quote($"{field.Name}={field.Value}", shell)}"));
                break;
            case CurlFormBody fields:
                parts.AddRange(fields.Fields.Select(field => FormOption(field, shell)));
                break;
            case null:
                break;
        }
    }

    /// <summary>The -F (or --form-string) option that sends a multipart field.</summary>
    private static string FormOption(FormField field, CurlShell shell)
    {
        var spec = new StringBuilder(field.Name).Append('=');
        if (field.IsFile)
        {
            spec.Append('@').Append(field.Value);
            AppendOption(spec, "type", field.ContentType);
            AppendOption(spec, "filename", field.FileName);
            return $"-F {Quote(spec.ToString(), shell)}";
        }

        // --form-string sends the value as written, even when it starts with @ or <.
        spec.Append(field.Value);
        if (field.ContentType.Length == 0)
        {
            return $"--form-string {Quote(spec.ToString(), shell)}";
        }

        AppendOption(spec, "type", field.ContentType);
        return $"-F {Quote(spec.ToString(), shell)}";
    }

    private static void AppendOption(StringBuilder spec, string name, string value)
    {
        if (value.Length > 0)
        {
            spec.Append(';').Append(name).Append('=').Append(value);
        }
    }

    /// <summary>Quotes a word for <paramref name="shell"/> so it reaches curl exactly as given.</summary>
    internal static string Quote(string value, CurlShell shell)
    {
        switch (shell)
        {
            case CurlShell.Cmd:
                // Inside double quotes cmd leaves ^ and & alone; curl.exe reads \" as a quote. cmd
                // can't continue a quoted word on the next line, so line breaks become spaces (fine
                // for JSON), and a %name% that names an environment variable is still expanded by cmd.
                var escaped = value.Replace("\"", "\\\"").Replace("\r", string.Empty).Replace('\n', ' ');
                return $"\"{escaped}\"";
            case CurlShell.PowerShell:
                return $"'{value.Replace("'", "''")}'";
            default:
                return value.Length > 0 && value.All(c => char.IsAsciiLetterOrDigit(c) || "-_./:=@,+%".Contains(c))
                    ? value
                    : $"'{value.Replace("'", "'\\''")}'";
        }
    }

    private static bool IsCurl(string word)
    {
        var name = word.Replace('\\', '/').Split('/')[^1].ToLowerInvariant();
        return name is "curl" or "curl.exe";
    }

    private static RequestBody DataBody(List<(string Kind, string Value)> data, string? contentType, bool json, List<string> warnings)
    {
        if (data.Count == 1 && data[0].Kind is "data" or "binary" && data[0].Value.StartsWith('@'))
        {
            return FileBody(data[0].Kind, data[0].Value[1..], warnings);
        }

        var mediaType = InterchangeText.MediaType(contentType);
        var urlEncoded = !json && data.Any(d => d.Kind == "urlencode")
            || (!json && (mediaType.Length == 0 || mediaType == "application/x-www-form-urlencoded") && data.All(d => LooksUrlEncoded(d.Value)));
        if (urlEncoded)
        {
            return RequestBody.WithFields(BodyType.UrlEncoded, data.SelectMany(d => UrlEncodedFields(d.Kind, d.Value)).ToList());
        }

        // Several -d are joined with '&', as curl does.
        var text = string.Join('&', data.Select(d => d.Value));
        var type = json || InterchangeText.IsJson(mediaType) ? BodyType.Json : BodyType.Text;
        return new RequestBody(type, text);
    }

    /// <summary>The body -d @file or --data-binary @file sends.</summary>
    private static RequestBody FileBody(string kind, string path, List<string> warnings)
    {
        if (path == "-")
        {
            warnings.Add("Skipped the body read from standard input (@-).");
            return RequestBody.None;
        }

        if (kind == "data")
        {
            warnings.Add($"The body is sent from {path} as is; curl's -d @file would also drop its line breaks.");
        }

        return new RequestBody(BodyType.Binary, path);
    }

    /// <summary>The fields of one -d or --data-urlencode value.</summary>
    private static IEnumerable<FormField> UrlEncodedFields(string kind, string value)
    {
        if (kind != "urlencode")
        {
            return UrlEncodedPairs(value);
        }

        var separator = value.IndexOf('=');
        return separator < 0
            ? [new FormField(string.Empty, value, Encode: true)]
            : [new FormField(value[..separator], value[(separator + 1)..], Encode: true)];
    }

    private static bool LooksUrlEncoded(string value) =>
        value.Length > 0
        && value.Split('&').All(pair => pair.Length > 0 && pair.Split('=')[0].All(c => !char.IsWhiteSpace(c) && c is not ('{' or '[' or '"' or '<')));

    private static IEnumerable<FormField> UrlEncodedPairs(string value) =>
        value.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(pair =>
        {
            var separator = pair.IndexOf('=');
            return separator < 0 ? new FormField(pair, string.Empty) : new FormField(pair[..separator], pair[(separator + 1)..]);
        });

    private static FormField FormFieldOf(string spec, bool literal, List<string> warnings)
    {
        var separator = spec.IndexOf('=');
        var name = separator < 0 ? spec : spec[..separator];
        var rest = separator < 0 ? string.Empty : spec[(separator + 1)..];
        if (literal)
        {
            return new FormField(name, rest);
        }

        var options = rest.Split(';');
        var value = options[0];
        string Option(string key) =>
            options.Skip(1).Select(o => o.Trim()).FirstOrDefault(o => o.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))?[(key.Length + 1)..].Trim('"') ?? string.Empty;

        if (value.StartsWith('@'))
        {
            return FormField.File(name, value[1..], Option("type"), Option("filename"));
        }

        if (value.StartsWith('<'))
        {
            warnings.Add($"The form field '{name}' reads its text from {value[1..]}; it is sent as that file instead.");
            return FormField.File(name, value[1..], Option("type"));
        }

        return new FormField(name, value, ContentType: Option("type"));
    }

    private static (string Name, string Password)? DecodeBasic(string encoded)
    {
        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            var separator = text.IndexOf(':');
            return separator < 0 ? null : (text[..separator], text[(separator + 1)..]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static List<KeyValueEntry> AddUnlessSet(List<KeyValueEntry> headers, string name, string value) =>
        headers.Any(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase))
            ? headers
            : [.. headers, new KeyValueEntry(name, value)];

    private static string RequestName(RequestMethod method, string url)
    {
        var withoutScheme = url.Contains("://", StringComparison.Ordinal) ? url[(url.IndexOf("://", StringComparison.Ordinal) + 3)..] : url;
        var slash = withoutScheme.IndexOf('/');
        var path = slash < 0 ? "/" : withoutScheme[slash..];
        var name = $"{method.ToName()} {path}";
        return name.Length > 80 ? name[..80] : name;
    }

    /// <summary>Reads the cmd character (or quoted text) at <paramref name="i"/> into the word; true: the word goes on.</summary>
    private static bool ReadCmd(string text, ref int i, StringBuilder current)
    {
        var c = text[i];
        if (c == '^' && i + 1 < text.Length)
        {
            current.Append(text[++i]);
        }
        else if (c == '"')
        {
            i++;
            while (i < text.Length && text[i] != '"')
            {
                if (IsCmdEscape(text, i))
                {
                    i++;
                }

                current.Append(text[i]);
                i++;
            }

            if (i >= text.Length)
            {
                throw new FormatException("a double quote isn't closed.");
            }
        }
        else
        {
            current.Append(c);
        }

        return true;
    }

    /// <summary>Whether the character at <paramref name="i"/> in a cmd quote escapes the next one (\" or ^x).</summary>
    private static bool IsCmdEscape(string text, int i) =>
        i + 1 < text.Length && (text[i] == '^' || (text[i] == '\\' && text[i + 1] == '"'));

    /// <summary>
    /// Reads the POSIX shell character (or quoted text) at <paramref name="i"/> into the word;
    /// false when it was a line continuation before the word started.
    /// </summary>
    private static bool ReadPosix(string text, ref int i, StringBuilder current)
    {
        var c = text[i];
        switch (c)
        {
            case '\\' when i + 1 < text.Length:
                i++;
                if (text[i] != '\n')
                {
                    current.Append(text[i]);
                    return true;
                }

                return current.Length > 0;
            case '\'':
                var end = text.IndexOf('\'', i + 1);
                if (end < 0)
                {
                    throw new FormatException("a single quote isn't closed.");
                }

                current.Append(text, i + 1, end - i - 1);
                i = end;
                return true;
            case '$' when i + 1 < text.Length && text[i + 1] == '\'':
                i = ReadAnsiQuoted(text, i + 2, current);
                return true;
            case '"':
                i = ReadDoubleQuoted(text, i + 1, current);
                return true;
            default:
                current.Append(c);
                return true;
        }
    }

    /// <summary>Reads a <c>$'…'</c> quote's text from <paramref name="i"/>; returns the closing quote's index.</summary>
    private static int ReadAnsiQuoted(string text, int i, StringBuilder current)
    {
        while (i < text.Length && text[i] != '\'')
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                current.Append(text[i] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    '0' => '\0',
                    var other => other,
                });
            }
            else
            {
                current.Append(text[i]);
            }

            i++;
        }

        if (i >= text.Length)
        {
            throw new FormatException("a $'…' quote isn't closed.");
        }

        return i;
    }

    /// <summary>Reads a POSIX double quote's text from <paramref name="i"/>; returns the closing quote's index.</summary>
    private static int ReadDoubleQuoted(string text, int i, StringBuilder current)
    {
        while (i < text.Length && text[i] != '"')
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] is '"' or '\\' or '$' or '`' or '\n')
            {
                i++;
                if (text[i] == '\n')
                {
                    i++;
                    continue;
                }
            }

            current.Append(text[i]);
            i++;
        }

        if (i >= text.Length)
        {
            throw new FormatException("a double quote isn't closed.");
        }

        return i;
    }

    /// <summary>
    /// Splits a command into words like a shell would: POSIX quotes and escapes, or (when the
    /// command uses <c>^</c> line breaks or escapes) Windows cmd's, with line continuations of
    /// every kind removed.
    /// </summary>
    internal static List<string> Tokenize(string command)
    {
        var text = command.Replace("\r\n", "\n").Trim();
        var cmd = text.Contains("^\n", StringComparison.Ordinal) || text.Contains("^\"", StringComparison.Ordinal);
        text = text.Replace("`\n", " ");
        if (cmd)
        {
            text = text.Replace("^\n", " ");
        }

        var words = new List<string>();
        var current = new StringBuilder();
        var inWord = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                if (inWord)
                {
                    words.Add(current.ToString());
                    current.Clear();
                    inWord = false;
                }

                continue;
            }

            inWord = cmd ? ReadCmd(text, ref i, current) : ReadPosix(text, ref i, current);
        }

        if (inWord)
        {
            words.Add(current.ToString());
        }

        return words;
    }
}
