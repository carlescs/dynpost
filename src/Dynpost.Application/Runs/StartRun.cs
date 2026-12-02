using System.Collections.Concurrent;
using System.Text;
using Dynpost.Application.Certificates;
using Dynpost.Application.Common;
using Dynpost.Application.Environments;
using Dynpost.Application.Folders;
using Dynpost.Application.Http;
using Dynpost.Application.OAuth2;
using Dynpost.Application.Workspaces;
using Dynpost.Domain.Http;
using Dynpost.Domain.Requests;
using Dynpost.Domain.Runs;
using Dynpost.Domain.Workspaces;

namespace Dynpost.Application.Runs;

public static class RunErrorCodes
{
    /// <summary>The run is large enough to need the user's confirmation first.</summary>
    public const string ConfirmationRequired = "confirmation_required";

    public const string RunNotFound = "run_not_found";

    /// <summary>The run didn't save the response asked for.</summary>
    public const string ResponseNotFound = "response_not_found";
}

/// <summary>Keeps track of the runs of this session: the one(s) executing and the recent finished ones.</summary>
public sealed class RunRegistry
{
    private const int KeepFinished = 10;

    private readonly ConcurrentDictionary<string, ActiveRun> _runs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Root, string PlanPath), byte> _reservations = new();

    public void Add(ActiveRun run)
    {
        _runs[run.RunId] = run;
        var finished = _runs.Values.Where(r => r.State != "running" && r.PersistenceComplete).OrderBy(r => r.Elapsed).ToList();
        foreach (var old in finished.Take(Math.Max(0, finished.Count - KeepFinished)))
        {
            _runs.TryRemove(old.RunId, out _);
        }
    }

    public ActiveRun? Find(string runId) => _runs.GetValueOrDefault(runId);

    /// <summary>Forgets a finished run, so it is read from the run store (or reported missing) from now on.</summary>
    public void Forget(string runId) => _runs.TryRemove(runId, out _);

    /// <summary>Forgets the finished runs of a plan.</summary>
    public void ForgetPlan(string root, string planPath)
    {
        foreach (var run in _runs.Values.Where(r => r.Root == root && r.PlanPath == planPath))
        {
            _runs.TryRemove(run.RunId, out _);
        }
    }

    /// <summary>Whether a run of the plan is starting, going on or still being saved.</summary>
    public bool IsBusy(string root, string planPath) =>
        _reservations.ContainsKey((root, planPath))
        || _runs.Values.Any(r => r.Root == root && r.PlanPath == planPath && (r.State == "running" || !r.PersistenceComplete));

    public IDisposable? TryReserve(string root, string planPath)
    {
        var key = (root, planPath);
        if (!_reservations.TryAdd(key, 0))
        {
            return null;
        }

        if (_runs.Values.Any(r => r.State == "running" && r.Root == root && r.PlanPath == planPath))
        {
            _reservations.TryRemove(key, out _);
            return null;
        }

        return new PlanReservation(this, key);
    }

    private void ReleaseReservation((string Root, string PlanPath) key) => _reservations.TryRemove(key, out _);

    private sealed class PlanReservation(RunRegistry registry, (string Root, string PlanPath) key) : IDisposable
    {
        private RunRegistry? _registry = registry;

        public void Dispose() => Interlocked.Exchange(ref _registry, null)?.ReleaseReservation(key);
    }
}

/// <summary>
/// Starts a load run of a plan and returns at once; the run goes on in the background and is
/// followed with <see cref="GetRunProgress"/>. Each request is prepared and sent exactly like
/// <see cref="SendRequest"/> does (folder defaults, environment variables, auth, OAuth 2.0 tokens), with the CSV
/// row of the iteration laid over the environment's variables (which are laid over the folders') and, for requests with a body folder,
/// the body taken from the next file of that folder. A plan that lists environments sends each
/// iteration's requests with the environments its environment order picks; otherwise the
/// environment selected in the app is used. Runs don't use cookies: every
/// virtual user starts clean and nothing is written to the environment's cookie jar or captures.
/// Runs of more than <see cref="RunPlan.WarnThreads"/> threads need <paramref name="confirmLarge"/>.
/// </summary>
public sealed class StartRun(
    IRunPlanStore store,
    IRunPlanFormat format,
    IRunDataReader dataReader,
    IRunBodyReader bodyReader,
    IWorkspaceRepository repository,
    IHttpSender sender,
    ActiveEnvironment environment,
    OAuth2Tokens tokens,
    IRunStore runStore,
    RunRegistry registry,
    CurrentWorkspace current,
    TimeProvider time,
    FolderInheritance inheritance,
    IClientCertificateStore? certificates = null)
{
    public async Task<Result<StartedRunDto>> ExecuteAsync(string path, bool confirmLarge, CancellationToken cancellationToken = default)
    {
        var root = current.RequireRoot();
        return root.IsSuccess ? await ExecuteAsync(root.Value, path, confirmLarge, cancellationToken) : root.Error!;
    }

    /// <summary>
    /// Starts a run of a plan of the workspace at <paramref name="workspaceRoot"/>, open or not (a
    /// scheduled run), with that workspace's selected environment when the plan lists none.
    /// </summary>
    public async Task<Result<StartedRunDto>> ExecuteAsync(
        string workspaceRoot,
        string path,
        bool confirmLarge,
        CancellationToken cancellationToken = default)
    {
        Result<string> root = workspaceRoot;
        var planPath = RunPlanPaths.Parse(path);
        if (!planPath.IsSuccess)
        {
            return planPath.Error!;
        }

        using var reservation = registry.TryReserve(root.Value, planPath.Value.Value);
        if (reservation is null)
        {
            return new Error(ErrorCodes.AlreadyExists, "This plan is already running.");
        }

        var text = await store.ReadAsync(root.Value, planPath.Value, cancellationToken);
        if (!text.IsSuccess)
        {
            return text.Error!;
        }

        var parsed = format.Parse(text.Value);
        if (!parsed.IsSuccess)
        {
            return parsed.Error!;
        }

        var plan = parsed.Value;
        var problems = plan.Validate();
        if (problems.Count > 0)
        {
            return new Error(ErrorCodes.InvalidFile, string.Join(" ", problems));
        }

        // Disabled requests are not sent, so their files don't even need to exist.
        plan = plan.WithoutDisabledRequests();

        if (plan.Load.Threads > RunPlan.WarnThreads && !confirmLarge)
        {
            return new Error(
                RunErrorCodes.ConfirmationRequired,
                $"This run starts {plan.Load.Threads} threads, which is a lot for a desktop app.");
        }

        var definitions = new Dictionary<string, HttpRequestDefinition>(StringComparer.Ordinal);
        var inherited = new Dictionary<string, InheritedDefaults>(StringComparer.Ordinal);
        var broken = new List<string>();
        foreach (var request in plan.Requests.DistinctBy(r => r.Value))
        {
            if (!repository.FileExists(root.Value, request))
            {
                broken.Add($"'{request}' does not exist");
                continue;
            }

            var read = await repository.ReadRequestAsync(root.Value, request, cancellationToken);
            var defaults = InheritedDefaults.None;
            if (read.IsSuccess)
            {
                // Sent as from the editor: with the headers, auth and variables of the folders it is in.
                var found = await inheritance.ForFolderAsync(root.Value, request.Parent, cancellationToken);
                if (found.IsSuccess)
                {
                    defaults = found.Value;
                    read = defaults.Apply(read.Value);
                }
                else
                {
                    read = found.Error!;
                }
            }

            if (read.IsSuccess)
            {
                definitions[request.Value] = read.Value;
                inherited[request.Value] = defaults;
            }
            else
            {
                broken.Add(read.Error!.Message);
            }
        }

        if (broken.Count > 0)
        {
            return new Error(ErrorCodes.InvalidRequest, $"The plan refers to requests that can't be used: {string.Join("; ", broken)}.");
        }

        IReadOnlyList<IReadOnlyDictionary<string, string>> rows = [];
        if (plan.Data is { } data)
        {
            var read = await dataReader.ReadCsvAsync(root.Value, data.File, cancellationToken);
            if (!read.IsSuccess)
            {
                return read.Error!;
            }

            if (read.Value.Count == 0)
            {
                return new Error(ErrorCodes.InvalidFile, $"The data file '{data.File}' has no rows.");
            }

            rows = read.Value;
        }

        var bodies = new Dictionary<string, BodyFeed>(StringComparer.Ordinal);
        foreach (var (request, source) in plan.BodySources)
        {
            var type = definitions[request].Body.Type;
            if (RunBodies.Unsupported(type) is { } why)
            {
                return new Error(ErrorCodes.InvalidRequest, $"'{request}' {why}.");
            }

            var files = await bodyReader.ReadFolderAsync(root.Value, source.Folder, source.Pattern, RunBodies.UsesText(type), cancellationToken);
            if (!files.IsSuccess)
            {
                return files.Error!;
            }

            bodies[request] = new BodyFeed(files.Value, new DataCursor(files.Value.Count, source.Mode, source.OnEof, plan.Load.Threads));
        }

        // The plan's own environments, if it lists any, else the one selected in the app.
        var environments = new Dictionary<string, ActiveVariables>(StringComparer.Ordinal);
        foreach (var environmentPath in plan.EnvironmentList.DistinctBy(e => e.Value))
        {
            var loaded = await environment.LoadInAsync(root.Value, environmentPath.FileName, cancellationToken);
            if (!loaded.IsSuccess)
            {
                return loaded.Error!.Code == ErrorCodes.NotFound
                    ? new Error(ErrorCodes.InvalidFile, $"The plan's environment '{environmentPath}' does not exist.")
                    : loaded.Error!;
            }

            environments[environmentPath.Value] = loaded.Value;
        }

        var selected = ActiveVariables.None;
        if (environments.Count == 0)
        {
            var loaded = await environment.LoadInAsync(root.Value, cancellationToken);
            if (!loaded.IsSuccess)
            {
                return loaded.Error!;
            }

            selected = loaded.Value;
        }

        // Folder variables in a loop are reported before the run starts rather than on every sample.
        foreach (var defaults in inherited.Values.Distinct())
        {
            foreach (var variables in environments.Count == 0 ? [selected] : environments.Values.ToList())
            {
                var checkedVariables = FolderInheritance.WithVariables(defaults, variables);
                if (!checkedVariables.IsSuccess)
                {
                    return checkedVariables.Error!;
                }
            }
        }

        var startedAt = time.GetUtcNow();
        var runId = $"{startedAt:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var environmentNames = environments
            .Select(pair => KeyValuePair.Create(pair.Key, pair.Value.EnvironmentName ?? pair.Key))
            .ToList();
        var run = new ActiveRun(runId, root.Value, planPath.Value.Value, plan, startedAt, environmentNames);
        registry.Add(run);
        _ = Task.Run(() => ExecuteRunAsync(run, definitions, inherited, bodies, rows, environments, selected), CancellationToken.None);
        return new StartedRunDto(runId);
    }

    private async Task ExecuteRunAsync(
        ActiveRun run,
        Dictionary<string, HttpRequestDefinition> definitions,
        Dictionary<string, InheritedDefaults> inherited,
        Dictionary<string, BodyFeed> bodies,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
        IReadOnlyDictionary<string, ActiveVariables> environments,
        ActiveVariables selected)
    {
        var plan = run.Plan;
        var token = run.Cancellation.Token;
        var cursor = plan.Data is { } data ? new DataCursor(rows.Count, data.Mode, data.OnEof, plan.Load.Threads) : null;
        var limiter = plan.Load.MaxRps is { } rps ? new RateLimiter(rps) : null;
        var context = new ThreadContext(
            run, definitions, inherited, bodies, rows, environments, selected, cursor, limiter, new RequestPicker(plan), new EnvironmentPicker(plan));

        try
        {
            var threads = Enumerable.Range(0, plan.Load.Threads).Select(t => Task.Run(() => RunThreadAsync(context, t), CancellationToken.None));
            await Task.WhenAll(threads);
            run.Finish(token.IsCancellationRequested ? "cancelled" : "completed");
        }
        catch (Exception ex)
        {
            run.Finish("failed", ex.Message);
        }

        // The partial results of a cancelled run are kept too.
        try
        {
            var saved = await runStore.SaveAsync(run.Root, run.ToDto(), CancellationToken.None);
            if (saved.IsSuccess)
            {
                saved = await runStore.SaveSamplesAsync(run.Root, run.RunId, run.Log(), CancellationToken.None);
            }

            run.CompletePersistence(saved.IsSuccess ? null : $"Run results could not be saved: {saved.Error!.Message}");
        }
        catch (Exception ex)
        {
            run.CompletePersistence($"Run results could not be saved: {ex.Message}");
        }
    }

    /// <summary>The files of a request's body folder and the cursor that hands them out.</summary>
    private sealed record BodyFeed(IReadOnlyList<RunBodyFile> Files, DataCursor Cursor);

    private sealed record ThreadContext(
        ActiveRun Run,
        Dictionary<string, HttpRequestDefinition> Definitions,
        Dictionary<string, InheritedDefaults> Inherited,
        Dictionary<string, BodyFeed> Bodies,
        IReadOnlyList<IReadOnlyDictionary<string, string>> Rows,
        IReadOnlyDictionary<string, ActiveVariables> Environments,
        ActiveVariables Selected,
        DataCursor? Cursor,
        RateLimiter? Limiter,
        RequestPicker Picker,
        EnvironmentPicker EnvironmentPicker)
    {
        /// <summary>
        /// Each environment an iteration sends its requests with, in order: its path (<c>null</c>
        /// for the selected environment) and its variables.
        /// </summary>
        public IReadOnlyList<(string? Path, ActiveVariables Variables)> EnvironmentsFor(int thread, int iteration, Random random) =>
            Environments.Count == 0
                ? [(null, Selected)]
                : EnvironmentPicker.ForIteration(thread, iteration, random).Select(path => ((string?)path.Value, Environments[path.Value])).ToList();
    }

    private async Task RunThreadAsync(ThreadContext context, int thread)
    {
        var run = context.Run;
        var load = run.Plan.Load;
        var token = run.Cancellation.Token;
        var random = new Random(thread * 7919);
        run.ThreadStarted();
        try
        {
            var delay = RunScheduling.StartDelay(thread, load.Threads, load.RampUp);
            if (delay > TimeSpan.Zero && !await WaitWithinRunAsync(run, delay, token))
            {
                return;
            }

            var first = true;
            for (var iteration = 0; load.Iterations is null || iteration < load.Iterations; iteration++)
            {
                if (TimeUp(run))
                {
                    break;
                }

                IReadOnlyDictionary<string, string>? row = null;
                if (context.Cursor is { } cursor)
                {
                    if (cursor.Next(thread) is not { } index)
                    {
                        break;
                    }

                    row = context.Rows[index];
                }

                // Each environment of the iteration sends the iteration's requests, in turn.
                var requests = context.Picker.ForIteration(thread, iteration, random);
                foreach (var (environmentPath, variables) in context.EnvironmentsFor(thread, iteration, random))
                {
                    var values = row is null
                        ? variables.Values
                        : variables.Values.Concat(row).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);

                    foreach (var request in requests)
                    {
                        if (!first)
                        {
                            var think = RunScheduling.ThinkTime(load, random);
                            if (think > TimeSpan.Zero && !await WaitWithinRunAsync(run, think, token))
                            {
                                return;
                            }
                        }

                        first = false;
                        if (TimeUp(run))
                        {
                            return;
                        }

                        if (context.Limiter is { } limiter)
                        {
                            var wait = limiter.Reserve(run.Now.Ticks);
                            if (wait > TimeSpan.Zero && !await WaitWithinRunAsync(run, wait, token))
                            {
                                return;
                            }
                        }

                        if (TimeUp(run))
                        {
                            return;
                        }

                        RunBodyFile? bodyFile = null;
                        if (context.Bodies.TryGetValue(request.Value, out var feed))
                        {
                            // A body folder that runs out with 'onEof: stop' ends the thread, like CSV data.
                            if (feed.Cursor.Next(thread) is not { } index)
                            {
                                return;
                            }

                            bodyFile = feed.Files[index];
                        }

                        await SampleAsync(context, environmentPath, variables, request, thread, iteration, values, row, bodyFile);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            run.ThreadEnded();
        }
    }

    private static bool TimeUp(ActiveRun run) =>
        run.Cancellation.IsCancellationRequested || (run.Plan.Load.Duration is { } duration && run.Now >= duration);

    private static async Task<bool> WaitWithinRunAsync(ActiveRun run, TimeSpan delay, CancellationToken token)
    {
        var remaining = run.Plan.Load.Duration is { } duration ? duration - run.Now : (TimeSpan?)null;
        if (remaining is { } timeLeft)
        {
            if (timeLeft <= TimeSpan.Zero)
            {
                return false;
            }

            if (delay >= timeLeft)
            {
                await Task.Delay(timeLeft, token);
                return false;
            }
        }

        await Task.Delay(delay, token);
        return !TimeUp(run);
    }

    private async Task SampleAsync(
        ThreadContext context,
        string? environmentPath,
        ActiveVariables variables,
        WorkspacePath path,
        int thread,
        int iteration,
        IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, string>? row,
        RunBodyFile? bodyFile)
    {
        var run = context.Run;
        var token = run.Cancellation.Token;
        var definition = context.Definitions[path.Value];
        // The folders' variables are defaults: the environment's and the CSV row's win over them.
        // The workspace globals are less specific than a folder's variables; a CSV value isn't.
        var overridable = row is null ? variables.Globals : variables.Globals.Where(name => !row.ContainsKey(name)).ToHashSet(StringComparer.Ordinal);
        values = context.Inherited[path.Value].ResolveVariables(values, overridable).Values;
        // Built-in variables ({{$uuid}}, …) get fresh values for every request sent.
        values = DynamicVariables.With(values, time.GetUtcNow(), Random.Shared);
        if (bodyFile is not null)
        {
            definition = definition with { Body = RunBodies.Replace(definition.Body, bodyFile) };
        }

        var bodyPath = bodyFile?.Path.Value;
        var method = definition.Body.Type == BodyType.Graphql ? "POST" : definition.Method.ToName();
        var at = run.Now;

        var environmentName = context.Environments.Count == 0 ? null : variables.EnvironmentName;

        SampleDto Failure(string reason, double latency = 0, int? status = null, string? url = null, string? preview = null) =>
            new(path.Value, thread, iteration, (long)at.TotalMilliseconds, Math.Round(latency, 1), status, reason, method, url, row, preview, bodyPath, Environment: environmentName);

        var oauth = definition.Auth as OAuth2Auth;
        var prepared = RequestPreparation.Prepare(definition, values, oauth is null ? null : "token", run.Root);
        if (!prepared.IsValid)
        {
            run.Add(path, Failure(variables.Explain(prepared.Errors, prepared.MissingVariables)), 0, 0, environmentPath);
            return;
        }

        var outgoing = prepared.Request!;
        if (oauth is not null)
        {
            var resolution = OAuth2Flow.Resolve(oauth, values);
            if (!resolution.IsValid)
            {
                run.Add(path, Failure(variables.Explain(resolution.Errors, resolution.MissingVariables)), 0, 0, environmentPath);
                return;
            }

            var accessToken = await tokens.GetAsync(resolution.Settings!, run.Root, variables.EnvironmentId, token);
            if (!accessToken.IsSuccess)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                run.Add(path, Failure(accessToken.Error!.Message), 0, 0, environmentPath);
                return;
            }

            outgoing = RequestPreparation.Prepare(definition, values, accessToken.Value.AccessToken, run.Root).Request!;
        }

        if (certificates is not null)
        {
            var certificate = await ClientCertificates.ForAsync(certificates, run.Root, variables.EnvironmentId, outgoing.Url, token);
            if (!certificate.IsSuccess)
            {
                run.Add(path, Failure(certificate.Error!.Message), 0, 0, environmentPath);
                return;
            }

            outgoing = outgoing with { ClientCertificate = certificate.Value };
        }

        IReadOnlyCollection<string> sensitiveParams = definition.Auth is ApiKeyAuth { In: ApiKeyLocation.Query } apiKey
            ? [VariableTemplate.Resolve(apiKey.Key, values, new SortedSet<string>(StringComparer.Ordinal)).Trim()]
            : [];
        var url = SecretMasking.MaskUrl(outgoing.Url, sensitiveParams, variables.SecretValues ?? []);
        var sent = outgoing.Body is TextBody text ? Encoding.UTF8.GetByteCount(text.Content) : 0;
        if (TimeUp(run))
        {
            return;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Result<HttpResponseData> response;
        try
        {
            response = await sender.SendAsync(outgoing, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }

        var latency = watch.Elapsed.TotalMilliseconds;
        if (!response.IsSuccess)
        {
            run.Add(path, Failure(response.Error!.Message, latency, url: url), sent, 0, environmentPath);
            return;
        }

        var data = response.Value;
        var assertions = run.Plan.AssertionsFor(path);
        var contentType = data.Headers.FirstOrDefault(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).Value;
        var (mediaType, charset) = ResponseBodyDecoder.ParseContentType(contentType);
        string? body = null;
        if (assertions.Any(a => a.BodyContains is not null || a.BodyNotContains is not null))
        {
            body = ResponseBodyDecoder.Decode(data.Body, mediaType, charset).Body;
        }
        var reason = FailureReason(assertions, data, body, latency);
        // Only samples that are kept (in the log, or as failures) get a preview of their response.
        var kept = reason is not null || run.LogHasRoom;
        // A PDF's bytes make no sense as text; it can be opened from its saved file instead.
        var pdf = mediaType == RunResponseFiles.PdfMediaType;
        string? file = null;
        if (kept && run.Plan.SaveResponses && data.Body.Length > 0)
        {
            var name = RunResponseFiles.Name(run.NextResponseNumber(), mediaType);
            var saved = await runStore.SaveResponseAsync(run.Root, run.RunId, name, data.Body, CancellationToken.None);
            file = saved.IsSuccess ? name : null;
        }
        var sample = new SampleDto(
            path.Value,
            thread,
            iteration,
            (long)at.TotalMilliseconds,
            Math.Round(latency, 1),
            data.StatusCode,
            reason,
            method,
            url,
            row,
            kept && !pdf ? ActiveRun.Preview(data.Body) : null,
            bodyPath,
            mediaType,
            file,
            environmentName);
        run.Add(path, sample, data.BytesSent > 0 ? data.BytesSent : sent, data.Body.LongLength, environmentPath);
    }

    /// <summary>
    /// Why a response counts as an error: a failed assertion, or, when the request has no status
    /// assertion, a status outside 2xx. <c>null</c> when it is fine.
    /// </summary>
    internal static string? FailureReason(IReadOnlyList<RunAssertion> assertions, HttpResponseData response, string? body, double latencyMs)
    {
        var statusChecked = assertions.Any(a => a.Status.Count > 0);
        if (!statusChecked && response.StatusCode is < 200 or >= 300)
        {
            return $"HTTP {response.StatusCode}";
        }

        foreach (var assertion in assertions)
        {
            if (assertion.Status.Count > 0 && !assertion.Status.Any(p => RunText.StatusMatches(p, response.StatusCode)))
            {
                return $"Expected status {string.Join(" or ", assertion.Status)}, got {response.StatusCode}";
            }

            if (assertion.MaxTime is { } max && latencyMs > max.TotalMilliseconds)
            {
                return $"Took {latencyMs:0}ms, more than {RunText.FormatDuration(max)}";
            }

            if (assertion.BodyContains is { } contains && body is not null && !body.Contains(contains, StringComparison.Ordinal))
            {
                return $"Body doesn't contain '{contains}'";
            }

            if (assertion.BodyNotContains is { } notContains && body is not null && body.Contains(notContains, StringComparison.Ordinal))
            {
                return $"Body contains '{notContains}'";
            }
        }

        return null;
    }
}
