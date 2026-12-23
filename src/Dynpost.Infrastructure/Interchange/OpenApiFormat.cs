using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dynpost.Application.Interchange;
using Dynpost.Domain.Environments;
using Dynpost.Domain.Requests;

namespace Dynpost.Infrastructure.Interchange;

/// <summary>
/// API descriptions in OpenAPI 3.x or Swagger 2.0 (JSON or YAML). Each operation becomes a request
/// (in a folder per tag), with example values for its parameters and body; each server becomes an
/// environment defining <c>{{baseUrl}}</c>, plus the variables the security schemes need.
/// </summary>
internal static partial class OpenApiFormat
{
    public const string BaseUrl = "baseUrl";

    private static readonly string[] Methods = ["get", "put", "post", "delete", "options", "head", "patch", "trace"];

    /// <summary>Headers OpenAPI says to ignore as parameters; they come from the body, auth and response types.</summary>
    private static readonly HashSet<string> IgnoredHeaders = new(StringComparer.OrdinalIgnoreCase) { "Accept", "Content-Type", "Authorization" };

    public static bool IsOpenApi(JsonNode root) => root.Str("openapi")?.StartsWith('3') ?? false;

    public static bool IsSwagger(JsonNode root) => root.Str("swagger")?.StartsWith('2') ?? false;

    public static ParsedCollection Import(JsonNode root, string fallbackName)
    {
        var context = new Context(root, IsSwagger(root));
        var title = root.Obj("info").Str("title") is { Length: > 0 } infoTitle ? infoTitle : Path.GetFileNameWithoutExtension(fallbackName);

        // Folders follow the order of the description's tag list, then first use.
        var tagged = new Dictionary<string, List<HttpRequestDefinition>>(StringComparer.Ordinal);
        foreach (var tag in root.Arr("tags").Select(t => t.Str("name")).OfType<string>())
        {
            tagged.TryAdd(tag, []);
        }

        var untagged = new List<HttpRequestDefinition>();
        foreach (var (operation, request) in Operations(context))
        {
            if (operation.Arr("tags").Select(t => t.Text()).FirstOrDefault(t => !string.IsNullOrEmpty(t)) is { } tag)
            {
                if (!tagged.TryGetValue(tag, out var list))
                {
                    list = [];
                    tagged[tag] = list;
                }

                list.Add(request);
            }
            else
            {
                untagged.Add(request);
            }
        }

        var folders = tagged
            .Where(t => t.Value.Count > 0)
            .Select(t => new CollectionFolder(t.Key, [], t.Value))
            .ToList();
        var collection = new CollectionFolder(title, folders, untagged);

        var servers = Servers(context);
        var authVariables = context.AuthVariables.Select(name => new EnvironmentVariable(name, string.Empty, Secret: true)).ToList();
        var environments = servers
            .Select(server => new EnvironmentDefinition(
                servers.Count == 1 ? title : $"{title} ({server.Name})",
                [new EnvironmentVariable(BaseUrl, server.Url), .. authVariables]))
            .ToList();
        if (authVariables.Count > 0)
        {
            context.Warnings.Add($"Enter your credentials ({string.Join(", ", context.AuthVariables)}) as secret values in the imported environment.");
        }

        var format = context.Swagger ? "Swagger 2.0 description" : $"OpenAPI {root.Str("openapi")} description";
        return new ParsedCollection(format, new RequestCollection(collection, environments), context.Warnings);
    }

    /// <summary>The operations of every path, each with the request it becomes.</summary>
    private static IEnumerable<(JsonObject Operation, HttpRequestDefinition Request)> Operations(Context context)
    {
        foreach (var (path, item) in context.Root.Obj("paths") ?? [])
        {
            if (context.Resolve(item) is not JsonObject pathItem)
            {
                continue;
            }

            foreach (var methodName in Methods)
            {
                if (context.Resolve(pathItem.Get(methodName)) is not JsonObject operation)
                {
                    continue;
                }

                if (!RequestMethods.TryParse(methodName, out var method))
                {
                    context.Warnings.Add($"Skipped {methodName.ToUpperInvariant()} {path}: Dynpost doesn't support the {methodName.ToUpperInvariant()} method.");
                    continue;
                }

                yield return (operation, Operation(context, path, method, pathItem, operation));
            }
        }
    }

    private static string OperationName(JsonObject operation, RequestMethod method, string path)
    {
        if (operation.Str("summary") is { Length: > 0 } summary)
        {
            return summary;
        }

        return operation.Str("operationId") is { Length: > 0 } operationId ? operationId : $"{method.ToName()} {path}";
    }

    /// <summary>The operation's parameters: its own override path-level ones with the same name and location.</summary>
    private static Dictionary<(string In, string Name), JsonNode> OperationParameters(Context context, JsonObject pathItem, JsonObject operation)
    {
        var parameters = new Dictionary<(string In, string Name), JsonNode>();
        foreach (var parameter in pathItem.Arr("parameters").Concat(operation.Arr("parameters")).Select(context.Resolve).OfType<JsonObject>())
        {
            if (parameter.Str("name") is { } parameterName && parameter.Str("in") is { } location)
            {
                parameters[(location, parameterName)] = parameter;
            }
        }

        return parameters;
    }

    /// <summary>
    /// The request URL for a path: a parameter that is a whole segment (/users/{id}) becomes a
    /// path variable (/users/:id); one inside a segment (/files/{name}.json) is filled in.
    /// </summary>
    private static string OperationUrl(string path, Dictionary<string, string> pathValues) =>
        "{{" + BaseUrl + "}}" + PathParameter().Replace(path, match =>
        {
            var parameterName = match.Groups["name"].Value;
            var wholeSegment = match.Index > 0 && path[match.Index - 1] == '/'
                && (match.Index + match.Length == path.Length || path[match.Index + match.Length] == '/');
            if (wholeSegment && PathParameters.IsValidName(parameterName))
            {
                return ":" + parameterName;
            }

            return pathValues.GetValueOrDefault(parameterName) is { Length: > 0 } value
                ? Uri.EscapeDataString(value)
                : "{{" + parameterName + "}}";
        });

    private static HttpRequestDefinition Operation(Context context, string path, RequestMethod method, JsonObject pathItem, JsonObject operation)
    {
        var name = OperationName(operation, method, path);
        var parameters = OperationParameters(context, pathItem, operation);
        var pathValues = parameters
            .Where(p => p.Key.In == "path")
            .ToDictionary(p => p.Key.Name, p => ExampleText(context, p.Value), StringComparer.Ordinal);
        // Path variables take their example as the value.
        var url = OperationUrl(path, pathValues);
        var pathParams = PathParameters.Sync(
            url,
            pathValues.Select(p => new KeyValueEntry(p.Key, p.Value)).ToList());

        var query = parameters
            .Where(p => p.Key.In == "query")
            .Select(p => new KeyValueEntry(p.Key.Name, ExampleText(context, p.Value), p.Value.Bool("required")))
            .ToList();
        var headers = parameters
            .Where(p => p.Key.In == "header" && !IgnoredHeaders.Contains(p.Key.Name))
            .Select(p => new KeyValueEntry(p.Key.Name, ExampleText(context, p.Value), p.Value.Bool("required")))
            .ToList();

        var (body, contentType) = context.Swagger
            ? SwaggerBody(context, operation, parameters)
            : OpenApiBody(context, context.Resolve(operation.Get("requestBody")) as JsonObject);
        if (contentType is not null && !InterchangeText.IsImpliedContentType(body.Type, contentType) && body.Type != BodyType.Form)
        {
            headers.Add(new KeyValueEntry("Content-Type", contentType));
        }

        var auth = Security(context, operation.Get("security") ?? context.Root.Get("security"));
        return new HttpRequestDefinition(name, method, url, query, headers, auth, body)
        {
            PathParams = pathParams,
            Description = operation.Str("description") ?? string.Empty,
        };
    }

    // ---- Bodies ----

    private static (RequestBody Body, string? ContentType) OpenApiBody(Context context, JsonObject? requestBody)
    {
        var content = requestBody.Obj("content");
        if (content is null || content.Count == 0)
        {
            return (RequestBody.None, null);
        }

        var (mediaType, media) = content.FirstOrDefault(c => InterchangeText.IsJson(c.Key));
        if (media is null)
        {
            (mediaType, media) = content.FirstOrDefault(c => c.Key.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase));
        }

        if (media is null)
        {
            (mediaType, media) = content.FirstOrDefault(c => c.Key.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase));
        }

        if (media is null)
        {
            (mediaType, media) = content.First();
        }

        var type = InterchangeText.BodyTypeFor(mediaType);
        var schema = media.Get("schema");
        var example = media.Get("example") ?? FirstExample(context, media.Obj("examples"));

        return type switch
        {
            BodyType.Json => (new RequestBody(BodyType.Json, InterchangeText.Write(example?.DeepClone() ?? Generate(context, schema, 0, []) ?? new JsonObject())), mediaType),
            BodyType.UrlEncoded => (InterchangeText.UrlEncodedBody(Fields(context, example, schema)), mediaType),
            BodyType.Form => (InterchangeText.FormBody(Fields(context, example, schema)), mediaType),
            _ => (new RequestBody(BodyType.Text, example.AnyText()), mediaType),
        };
    }

    private static (RequestBody Body, string? ContentType) SwaggerBody(
        Context context,
        JsonObject operation,
        Dictionary<(string In, string Name), JsonNode> parameters)
    {
        var consumes = operation.Arr("consumes").Concat(context.Root.Arr("consumes")).Select(c => c.Text()).OfType<string>().ToList();
        var bodyParameter = parameters.FirstOrDefault(p => p.Key.In == "body").Value;
        if (bodyParameter is not null)
        {
            var mediaType = consumes.FirstOrDefault(InterchangeText.IsJson) ?? consumes.FirstOrDefault() ?? "application/json";
            var schema = bodyParameter.Get("schema");
            var example = bodyParameter.Get("x-example") ?? Generate(context, schema, 0, []);
            return InterchangeText.IsJson(mediaType)
                ? (new RequestBody(BodyType.Json, InterchangeText.Write(example?.DeepClone() ?? new JsonObject())), mediaType)
                : (new RequestBody(BodyType.Text, example.AnyText()), mediaType);
        }

        var formFields = parameters.Where(p => p.Key.In == "formData").ToList();
        if (formFields.Count == 0)
        {
            return (RequestBody.None, null);
        }

        var multipart = consumes.Any(c => c.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            || formFields.Any(f => f.Value.Str("type") == "file");
        var fields = formFields
            .Where(f => f.Value.Str("type") != "file")
            .Select(f => KeyValuePair.Create(f.Key.Name, ExampleText(context, f.Value)))
            .ToList();
        return multipart
            ? (InterchangeText.FormBody(fields), "multipart/form-data")
            : (InterchangeText.UrlEncodedBody(fields), "application/x-www-form-urlencoded");
    }

    private static List<KeyValuePair<string, string>> Fields(Context context, JsonNode? example, JsonNode? schema)
    {
        if (example is JsonObject values)
        {
            return values.Select(v => KeyValuePair.Create(v.Key, v.Value.AnyText())).ToList();
        }

        var generated = Generate(context, schema, 0, []) as JsonObject;
        return generated?.Select(v => KeyValuePair.Create(v.Key, v.Value.AnyText())).ToList() ?? [];
    }

    private static JsonNode? FirstExample(Context context, JsonObject? examples) =>
        examples?.Select(e => context.Resolve(e.Value).Get("value")).FirstOrDefault(v => v is not null);

    /// <summary>A parameter's example value as text, or empty when it has none.</summary>
    private static string ExampleText(Context context, JsonNode parameter)
    {
        var schema = context.Resolve(parameter.Get("schema")) ?? parameter;
        var example = parameter.Get("example")
            ?? FirstExample(context, parameter.Obj("examples"))
            ?? parameter.Get("x-example")
            ?? schema.Get("example")
            ?? schema.Get("default")
            ?? schema.Arr("enum").FirstOrDefault();
        return example switch
        {
            JsonArray items => string.Join(',', items.Select(i => i.AnyText())),
            _ => example.AnyText(),
        };
    }

    /// <summary>An example value for a schema, built from its examples, defaults and types.</summary>
    private static JsonNode? Generate(Context context, JsonNode? node, int depth, HashSet<string> visiting)
    {
        if (node is not JsonObject || depth > 12)
        {
            return null;
        }

        var reference = node.Str("$ref");
        if (reference is not null && !visiting.Add(reference))
        {
            return null;
        }

        try
        {
            return context.Resolve(node) is JsonObject schema ? GenerateSchema(context, schema, depth, visiting) : null;
        }
        finally
        {
            if (reference is not null)
            {
                visiting.Remove(reference);
            }
        }
    }

    /// <summary>An example value for a resolved schema.</summary>
    private static JsonNode? GenerateSchema(Context context, JsonObject schema, int depth, HashSet<string> visiting)
    {
        if ((schema.Get("example") ?? schema.Get("default")) is { } given)
        {
            return given.DeepClone();
        }

        if (schema.Arr("examples").FirstOrDefault() is { } first)
        {
            return first.DeepClone();
        }

        if (schema.Get("allOf") is JsonArray allOf)
        {
            var merged = new JsonObject();
            foreach (var (key, value) in allOf.Select(p => Generate(context, p, depth + 1, visiting)).OfType<JsonObject>().SelectMany(part => part))
            {
                merged[key] = value?.DeepClone();
            }

            return merged;
        }

        if ((schema.Arr("oneOf").FirstOrDefault() ?? schema.Arr("anyOf").FirstOrDefault()) is { } option)
        {
            return Generate(context, option, depth + 1, visiting);
        }

        if (schema.Arr("enum").FirstOrDefault() is { } choice)
        {
            return choice.DeepClone();
        }

        return SchemaType(schema) switch
        {
            "object" => GenerateObject(context, schema, depth, visiting),
            "array" => Generate(context, schema.Get("items"), depth + 1, visiting) is { } item ? new JsonArray(item) : new JsonArray(),
            "integer" or "number" => JsonValue.Create(0),
            "boolean" => JsonValue.Create(false),
            "string" => JsonValue.Create(StringExample(schema.Str("format"))),
            _ => null,
        };
    }

    /// <summary>The schema's type: the first that isn't null, or object when it only lists properties.</summary>
    private static string? SchemaType(JsonObject schema)
    {
        var type = schema.Get("type") is JsonArray types
            ? types.Select(t => t.Text()).FirstOrDefault(t => t != "null")
            : schema.Str("type");
        return type is null && schema.Get("properties") is JsonObject ? "object" : type;
    }

    private static JsonObject GenerateObject(Context context, JsonObject schema, int depth, HashSet<string> visiting)
    {
        var result = new JsonObject();
        foreach (var (key, value) in schema.Obj("properties") ?? [])
        {
            if (!context.Resolve(value).Bool("readOnly"))
            {
                result[key] = Generate(context, value, depth + 1, visiting);
            }
        }

        return result;
    }

    private static string StringExample(string? format) => format switch
    {
        "date-time" => "2024-01-01T00:00:00Z",
        "date" => "2024-01-01",
        "email" => "user@example.com",
        "uuid" => "00000000-0000-0000-0000-000000000000",
        "uri" or "url" => "https://example.com",
        _ => "string",
    };

    // ---- Servers and security ----

    /// <summary>The servers, worked out (and warned about) once.</summary>
    private static List<(string Name, string Url)> Servers(Context context) =>
        context.KnownServers ??= context.Swagger ? SwaggerServers(context) : OpenApiServers(context);

    private static List<(string Name, string Url)> OpenApiServers(Context context)
    {
        var servers = new List<(string Name, string Url)>();
        foreach (var server in context.Root.Arr("servers"))
        {
            var url = ServerVariable().Replace(server.Str("url") ?? string.Empty, match =>
                server.Obj("variables").Obj(match.Groups["name"].Value).Str("default") ?? match.Value);
            if (url.StartsWith('/') || url.Length == 0)
            {
                context.Warnings.Add($"The server '{(url.Length == 0 ? "/" : url)}' is relative; its base URL was set to http://localhost{url}. Change it in the environment.");
                url = "http://localhost" + url;
            }

            servers.Add((server.Str("description") is { Length: > 0 } description ? description : url, url.TrimEnd('/')));
        }

        if (servers.Count == 0)
        {
            context.Warnings.Add("The description lists no server; the base URL was set to http://localhost. Change it in the environment.");
            servers.Add(("localhost", "http://localhost"));
        }

        return servers.DistinctBy(s => s.Url).ToList();
    }

    private static List<(string Name, string Url)> SwaggerServers(Context context)
    {
        var root = context.Root;
        var host = root.Str("host");
        if (host is null)
        {
            context.Warnings.Add("The description has no host; the base URL was set to http://localhost. Change it in the environment.");
            host = "localhost";
        }

        var schemes = root.Arr("schemes").Select(s => s.Text()).OfType<string>().ToList();
        var scheme = schemes.Contains("https") ? "https" : schemes.FirstOrDefault() ?? "https";
        var url = $"{scheme}://{host}{root.Str("basePath")}".TrimEnd('/');
        return [(host, url)];
    }

    /// <summary>
    /// OAuth 2.0 auth for a scheme with a client credentials or authorization code flow (preferred
    /// in that order), asking for the scopes the requirement lists; <c>null</c> when it has neither.
    /// The client id and secret become secret variables to fill in. A relative URL is a URI
    /// reference resolved against the server (<c>/oauth/token</c> against
    /// <c>https://api.test/v1</c> is <c>https://api.test/oauth/token</c>; <c>oauth/token</c> is
    /// <c>https://api.test/v1/oauth/token</c>), using the first server when they disagree.
    /// </summary>
    private static OAuth2Auth? OAuth2(Context context, JsonObject scheme, JsonNode? scopes)
    {
        if (context.Swagger)
        {
            return scheme.Str("flow") switch
            {
                "application" => OAuth2Flow(context, OAuth2Grant.ClientCredentials, scheme, scopes),
                "accessCode" => OAuth2Flow(context, OAuth2Grant.AuthorizationCode, scheme, scopes),
                _ => null,
            };
        }

        var flows = scheme.Obj("flows");
        if (flows.Obj("clientCredentials") is { } credentials)
        {
            return OAuth2Flow(context, OAuth2Grant.ClientCredentials, credentials, scopes);
        }

        return flows.Obj("authorizationCode") is { } code ? OAuth2Flow(context, OAuth2Grant.AuthorizationCode, code, scopes) : null;
    }

    private static OAuth2Auth OAuth2Flow(Context context, OAuth2Grant grant, JsonObject flow, JsonNode? scopes)
    {
        context.UseAuthVariable("clientId");
        context.UseAuthVariable("clientSecret");
        var scope = string.Join(' ', scopes is JsonArray list ? list.Select(s => s.Text()).OfType<string>() : []);
        return new OAuth2Auth(
            grant,
            OAuth2Url(context, flow.Str("tokenUrl")),
            "{{clientId}}",
            "{{clientSecret}}",
            grant == OAuth2Grant.AuthorizationCode ? OAuth2Url(context, flow.Str("authorizationUrl")) : string.Empty,
            Scope: scope);
    }

    private static string OAuth2Url(Context context, string? url)
    {
        if (string.IsNullOrEmpty(url) || url.Contains("://", StringComparison.Ordinal))
        {
            return url ?? string.Empty;
        }

        var resolved = Servers(context)
            .Select(server => Uri.TryCreate(new Uri(server.Url + "/"), url, out var uri) ? uri.AbsoluteUri : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (resolved.Count > 1)
        {
            context.Warnings.Add($"The OAuth 2.0 URL '{url}' means a different URL on each server; {resolved[0]} (on the first server) was used.");
        }

        return resolved.FirstOrDefault() ?? url;
    }

    /// <summary>The auth for the first security requirement Dynpost can use.</summary>
    private static RequestAuth Security(Context context, JsonNode? requirements)
    {
        var schemes = context.Swagger ? context.Root.Obj("securityDefinitions") : context.Root.Obj("components").Obj("securitySchemes");
        foreach (var requirement in requirements is JsonArray array ? array.OfType<JsonObject>() : [])
        {
            foreach (var (schemeName, _) in requirement)
            {
                if (context.Resolve(schemes.Get(schemeName)) is not JsonObject scheme)
                {
                    continue;
                }

                if (SchemeAuth(context, schemeName, scheme, requirement[schemeName]) is { } auth)
                {
                    return auth;
                }
            }
        }

        // No security at all: inherit what the folder it is imported into sets; an empty or unusable one sends none.
        return requirements is null ? RequestAuth.Inherit : RequestAuth.None;
    }

    /// <summary>The auth for a security scheme; <c>null</c> when Dynpost can't use it.</summary>
    private static RequestAuth? SchemeAuth(Context context, string schemeName, JsonObject scheme, JsonNode? scopes)
    {
        var type = scheme.Str("type");
        var httpScheme = type == "basic" ? "basic" : scheme.Str("scheme")?.ToLowerInvariant();
        switch (type)
        {
            case "basic" or "http" when httpScheme is "basic" or "digest":
                context.UseAuthVariable("username");
                context.UseAuthVariable("password");
                return httpScheme == "basic"
                    ? new BasicAuth("{{username}}", "{{password}}")
                    : new DigestAuth("{{username}}", "{{password}}");
            case "http" when httpScheme == "bearer":
                context.UseAuthVariable("token");
                return new BearerAuth("{{token}}");
            case "apiKey" when scheme.Str("in") is "header" or "query" && scheme.Str("name") is { } keyName:
                context.UseAuthVariable("apiKey");
                return new ApiKeyAuth(keyName, "{{apiKey}}", scheme.Str("in") == "query" ? ApiKeyLocation.Query : ApiKeyLocation.Header);
            case "oauth2" when OAuth2(context, scheme, scopes) is { } oauth:
                return oauth;
            case "oauth2" or "openIdConnect":
                context.UseAuthVariable("token");
                if (context.WarnedOAuth.Add(schemeName))
                {
                    context.Warnings.Add($"'{schemeName}' uses {type}; Dynpost sends the token you enter as {{{{token}}}} as a bearer token but can't obtain one.");
                }

                return new BearerAuth("{{token}}");
            default:
                return null;
        }
    }

    /// <summary>The description being read, with what the import has found so far.</summary>
    private sealed class Context(JsonNode root, bool swagger)
    {
        private const int MaxHops = 32;
        private readonly HashSet<string> _externalReferences = new(StringComparer.Ordinal);

        public JsonNode Root { get; } = root;

        public bool Swagger { get; } = swagger;

        public List<string> Warnings { get; } = [];

        /// <summary>Variables the security schemes use, in the order first used.</summary>
        public List<string> AuthVariables { get; } = [];

        public HashSet<string> WarnedOAuth { get; } = new(StringComparer.Ordinal);

        public List<(string Name, string Url)>? KnownServers { get; set; }

        public void UseAuthVariable(string name)
        {
            if (!AuthVariables.Contains(name))
            {
                AuthVariables.Add(name);
            }
        }

        /// <summary>Follows <c>$ref</c>s within the document; references to other files resolve to <c>null</c>.</summary>
        public JsonNode? Resolve(JsonNode? node)
        {
            for (var hop = 0; hop < MaxHops && node.Str("$ref") is { } reference; hop++)
            {
                if (!reference.StartsWith("#/", StringComparison.Ordinal))
                {
                    if (_externalReferences.Add(reference))
                    {
                        Warnings.Add($"Dynpost can't follow the reference '{reference}' to another file; that part was left out.");
                    }

                    return null;
                }

                node = Root;
                foreach (var segment in reference[2..].Split('/'))
                {
                    node = node.Get(Uri.UnescapeDataString(segment).Replace("~1", "/").Replace("~0", "~"));
                }
            }

            return node;
        }
    }

    [GeneratedRegex(@"\{(?<name>[^{}/]+)\}")]
    private static partial Regex PathParameter();

    [GeneratedRegex(@"\{(?<name>[^{}]+)\}")]
    private static partial Regex ServerVariable();
}
