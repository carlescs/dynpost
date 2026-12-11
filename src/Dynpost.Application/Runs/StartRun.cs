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

        var read = await ReadPlanAsync(root.Value, planPath.Value, confirmLarge, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error!;
        }

        var plan = read.Value;
        var requests = await ReadRequestsAsync(root.Value, plan, cancellationToken);
        if (!requests.IsSuccess)
        {
            return requests.Error!;
        }

        var (definitions, inherited) = requests.Value;
        var rows = await ReadRowsAsync(root.Value, plan, cancellationToken);
        if (!rows.IsSuccess)
        {
            return rows.Error!;
        }

        var bodies = await ReadBodiesAsync(root.Value, plan, definitions, cancellationToken);
        if (!bodies.IsSuccess)
        {
            return bodies.Error!;
        }

        var loaded = await LoadEnvironmentsAsync(root.Value, plan, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        var (environments, selected) = loaded.Value;
        if (CheckFolderVariables(inherited, environments, selected) is { } folderError)
        {
            return folderError;
        }

        var startedAt = time.GetUtcNow();
        var runId = $"{startedAt:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var environmentNames = environments
            .Select(pair => KeyValuePair.Create(pair.Key, pair.Value.EnvironmentName ?? pair.Key))
            .ToList();
        var run = new ActiveRun(runId, root.Value, planPath.Value.Value, plan, startedAt, environmentNames);
        registry.Add(run);
        _ = Task.Run(() => ExecuteRunAsync(run, definitions, inherited, bodies.Value, rows.Value, environments, selected), CancellationToken.None);
        return new StartedRunDto(runId);
    }

    /// <summary>The plan at <paramref name="path"/>, valid and without its disabled requests.</summary>
    private async Task<Result<RunPlan>> ReadPlanAsync(string root, WorkspacePath path, bool confirmLarge, CancellationToken cancellationToken)
    {
        var text = await store.ReadAsync(root, path, cancellationToken);
        if (!text.IsSuccess)
        {
            return text.Error!;
        }

        var parsed = format.Parse(text.Value);
        if (!parsed.IsSuccess)
        {
            return parsed.Error!;
        }

        var problems = parsed.Value.Validate();
        if (problems.Count > 0)
        {
            return new Error(ErrorCodes.InvalidFile, string.Join(" ", problems));
        }

        // Disabled requests are not sent, so their files don't even need to exist.
        var plan = parsed.Value.WithoutDisabledRequests();
        if (plan.Load.Threads > RunPlan.WarnThreads && !confirmLarge)
        {
            return new Error(
                RunErrorCodes.ConfirmationRequired,
                $"This run starts {plan.Load.Threads} threads, which is a lot for a desktop app.");
        }

        return plan;
    }

    /// <summary>The plan's requests, by path, with what they inherit from their folders.</summary>
    private async Task<Result<(Dictionary<string, HttpRequestDefinition> Definitions, Dictionary<string, InheritedDefaults> Inherited)>> ReadRequestsAsync(
        string root,
        RunPlan plan,
        CancellationToken cancellationToken)
    {
        var definitions = new Dictionary<string, HttpRequestDefinition>(StringComparer.Ordinal);
        var inherited = new Dictionary<string, InheritedDefaults>(StringComparer.Ordinal);
        var broken = new List<string>();
        foreach (var request in plan.Requests.DistinctBy(r => r.Value))
        {
            var read = await ReadRequestAsync(root, request, cancellationToken);
            if (read.IsSuccess)
            {
                (definitions[request.Value], inherited[request.Value]) = read.Value;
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

        return (definitions, inherited);
    }

    /// <summary>
    /// A request of the plan as it is sent from the editor: with the headers, auth and variables of
    /// the folders it is in.
    /// </summary>
    private async Task<Result<(HttpRequestDefinition Definition, InheritedDefaults Defaults)>> ReadRequestAsync(
        string root,
        WorkspacePath request,
        CancellationToken cancellationToken)
    {
        if (!repository.FileExists(root, request))
        {
            return new Error(ErrorCodes.NotFound, $"'{request}' does not exist");
        }

        var read = await repository.ReadRequestAsync(root, request, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error!;
        }

        var found = await inheritance.ForFolderAsync(root, request.Parent, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error!;
        }

        return (found.Value.Apply(read.Value), found.Value);
    }

    /// <summary>The rows of the plan's data file; none without one.</summary>
    private async Task<Result<IReadOnlyList<IReadOnlyDictionary<string, string>>>> ReadRowsAsync(string root, RunPlan plan, CancellationToken cancellationToken)
    {
        if (plan.Data is not { } data)
        {
            return Result<IReadOnlyList<IReadOnlyDictionary<string, string>>>.Success([]);
        }

        var read = await dataReader.ReadCsvAsync(root, data.File, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error!;
        }

        if (read.Value.Count == 0)
        {
            return new Error(ErrorCodes.InvalidFile, $"The data file '{data.File}' has no rows.");
        }

        return read;
    }

    /// <summary>The files of the requests whose bodies come from a folder, by request path.</summary>
    private async Task<Result<Dictionary<string, BodyFeed>>> ReadBodiesAsync(
        string root,
        RunPlan plan,
        Dictionary<string, HttpRequestDefinition> definitions,
        CancellationToken cancellationToken)
    {
        var bodies = new Dictionary<string, BodyFeed>(StringComparer.Ordinal);
        foreach (var (request, source) in plan.BodySources)
        {
            var type = definitions[request].Body.Type;
            if (RunBodies.Unsupported(type) is { } why)
            {
                return new Error(ErrorCodes.InvalidRequest, $"'{request}' {why}.");
            }

            var files = await bodyReader.ReadFolderAsync(root, source.Folder, source.Pattern, RunBodies.UsesText(type), cancellationToken);
            if (!files.IsSuccess)
            {
                return files.Error!;
            }

            bodies[request] = new BodyFeed(files.Value, new DataCursor(files.Value.Count, source.Mode, source.OnEof, plan.Load.Threads));
        }

        return bodies;
    }

    /// <summary>The plan's own environments, if it lists any, else the one selected in the app.</summary>
    private async Task<Result<(Dictionary<string, ActiveVariables> Environments, ActiveVariables Selected)>> LoadEnvironmentsAsync(
        string root,
        RunPlan plan,
        CancellationToken cancellationToken)
    {
        var environments = new Dictionary<string, ActiveVariables>(StringComparer.Ordinal);
        foreach (var environmentPath in plan.EnvironmentList.DistinctBy(e => e.Value))
        {
            var loaded = await environment.LoadInAsync(root, environmentPath.FileName, cancellationToken);
            if (!loaded.IsSuccess)
            {
                return loaded.Error!.Code == ErrorCodes.NotFound
                    ? new Error(ErrorCodes.InvalidFile, $"The plan's environment '{environmentPath}' does not exist.")
                    : loaded.Error!;
            }

            environments[environmentPath.Value] = loaded.Value;
        }

        if (environments.Count > 0)
        {
            return (environments, ActiveVariables.None);
        }

        var selected = await environment.LoadInAsync(root, cancellationToken);
        return selected.IsSuccess ? (environments, selected.Value) : selected.Error!;
    }

    /// <summary>Folder variables in a loop, reported before the run starts rather than on every sample.</summary>
    private static Error? CheckFolderVariables(
        Dictionary<string, InheritedDefaults> inherited,
        Dictionary<string, ActiveVariables> environments,
        ActiveVariables selected)
    {
        IReadOnlyList<ActiveVariables> all = environments.Count == 0 ? [selected] : environments.Values.ToList();
        var checks = inherited.Values.Distinct()
            .SelectMany(defaults => all.Select(variables => FolderInheritance.WithVariables(defaults, variables)));
        foreach (var checkedVariables in checks)
        {
            if (!checkedVariables.IsSuccess)
            {
                return checkedVariables.Error;
            }
        }

        return null;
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
        var random = new Random(thread * 7919);
        run.ThreadStarted();
        try
        {
            var delay = RunScheduling.StartDelay(thread, load.Threads, load.RampUp);
            if (delay > TimeSpan.Zero && !await WaitWithinRunAsync(run, delay, run.Cancellation.Token))
            {
                return;
            }

            var pacing = new ThreadPacing(thread, random);
            for (var iteration = 0; load.Iterations is null || iteration < load.Iterations; iteration++)
            {
                if (!await RunIterationAsync(context, pacing, iteration))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The run was stopped: the thread just ends.
        }
        finally
        {
            run.ThreadEnded();
        }
    }

    /// <summary>A thread's number, its random numbers, and whether it has sent a request yet (none waits before the first).</summary>
    private sealed class ThreadPacing(int thread, Random random)
    {
        public int Thread { get; } = thread;

        public Random Random { get; } = random;

        public bool Started { get; set; }
    }

    /// <summary>Sends one iteration's requests with each of its environments; false when the thread is done.</summary>
    private async Task<bool> RunIterationAsync(ThreadContext context, ThreadPacing pacing, int iteration)
    {
        if (TimeUp(context.Run))
        {
            return false;
        }

        IReadOnlyDictionary<string, string>? row = null;
        if (context.Cursor is { } cursor)
        {
            if (cursor.Next(pacing.Thread) is not { } index)
            {
                return false;
            }

            row = context.Rows[index];
        }

        // Each environment of the iteration sends the iteration's requests, in turn.
        var requests = context.Picker.ForIteration(pacing.Thread, iteration, pacing.Random);
        foreach (var (environmentPath, variables) in context.EnvironmentsFor(pacing.Thread, iteration, pacing.Random))
        {
            var values = row is null
                ? variables.Values
                : variables.Values.Concat(row).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
            foreach (var request in requests)
            {
                var sample = new SampleSlot(request, pacing.Thread, iteration, environmentPath, variables, values, row);
                if (!await SendNextAsync(context, pacing, sample))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>One request to send: where it is in the run, and the variables it is sent with.</summary>
    private sealed record SampleSlot(
        WorkspacePath Path,
        int Thread,
        int Iteration,
        string? EnvironmentPath,
        ActiveVariables Variables,
        IReadOnlyDictionary<string, string> Values,
        IReadOnlyDictionary<string, string>? Row);

    /// <summary>
    /// Waits for the think time and the rate limit, then sends the request; false when the thread
    /// is done (the run's time is up, or a body folder ran out).
    /// </summary>
    private async Task<bool> SendNextAsync(ThreadContext context, ThreadPacing pacing, SampleSlot slot)
    {
        var run = context.Run;
        var token = run.Cancellation.Token;
        if (pacing.Started)
        {
            var think = RunScheduling.ThinkTime(run.Plan.Load, pacing.Random);
            if (think > TimeSpan.Zero && !await WaitWithinRunAsync(run, think, token))
            {
                return false;
            }
        }

        pacing.Started = true;
        if (TimeUp(run))
        {
            return false;
        }

        if (context.Limiter is { } limiter)
        {
            var wait = limiter.Reserve(run.Now.Ticks);
            if (wait > TimeSpan.Zero && !await WaitWithinRunAsync(run, wait, token))
            {
                return false;
            }
        }

        if (TimeUp(run))
        {
            return false;
        }

        RunBodyFile? bodyFile = null;
        if (context.Bodies.TryGetValue(slot.Path.Value, out var feed))
        {
            // A body folder that runs out with 'onEof: stop' ends the thread, like CSV data.
            if (feed.Cursor.Next(pacing.Thread) is not { } index)
            {
                return false;
            }

            bodyFile = feed.Files[index];
        }

        await SampleAsync(context, slot, bodyFile);
        return true;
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

    private async Task SampleAsync(ThreadContext context, SampleSlot slot, RunBodyFile? bodyFile)
    {
        var run = context.Run;
        var token = run.Cancellation.Token;
        var (path, _, _, environmentPath, variables, values, row) = slot;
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

        var site = new SampleSite(
            slot,
            run.Now,
            definition.Body.Type == BodyType.Graphql ? "POST" : definition.Method.ToName(),
            bodyFile?.Path.Value,
            context.Environments.Count == 0 ? null : variables.EnvironmentName);

        var (outgoing, failure) = await OutgoingAsync(run, definition, variables, values);
        if (outgoing is null)
        {
            // No failure: the run was stopped while a token was obtained.
            if (failure is not null)
            {
                run.Add(path, site.Failure(failure), 0, 0, environmentPath);
            }

            return;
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
            run.Add(path, site.Failure(response.Error!.Message, latency, url: url), sent, 0, environmentPath);
            return;
        }

        await RecordAsync(run, site, response.Value, latency, url, sent);
    }

    /// <summary>Where and how a sample was sent, which every sample of it reports.</summary>
    private sealed record SampleSite(SampleSlot Slot, TimeSpan At, string Method, string? BodyPath, string? EnvironmentName)
    {
        public SampleDto Failure(string reason, double latency = 0, int? status = null, string? url = null, string? preview = null) =>
            new(Slot.Path.Value, Slot.Thread, Slot.Iteration, (long)At.TotalMilliseconds, Math.Round(latency, 1), status, reason, Method, url, Slot.Row, preview, BodyPath, Environment: EnvironmentName);
    }

    /// <summary>
    /// The request to send, with its OAuth 2.0 token and client certificate; or why it can't be
    /// sent. Both are null when the run was stopped while the token was obtained.
    /// </summary>
    private async Task<(OutgoingRequest? Request, string? Failure)> OutgoingAsync(
        ActiveRun run,
        HttpRequestDefinition definition,
        ActiveVariables variables,
        IReadOnlyDictionary<string, string> values)
    {
        var token = run.Cancellation.Token;
        var oauth = definition.Auth as OAuth2Auth;
        var prepared = RequestPreparation.Prepare(definition, values, oauth is null ? null : "token", run.Root);
        if (!prepared.IsValid)
        {
            return (null, variables.Explain(prepared.Errors, prepared.MissingVariables));
        }

        var outgoing = prepared.Request!;
        if (oauth is not null)
        {
            var resolution = OAuth2Flow.Resolve(oauth, values);
            if (!resolution.IsValid)
            {
                return (null, variables.Explain(resolution.Errors, resolution.MissingVariables));
            }

            var accessToken = await tokens.GetAsync(resolution.Settings!, run.Root, variables.EnvironmentId, token);
            if (!accessToken.IsSuccess)
            {
                return (null, token.IsCancellationRequested ? null : accessToken.Error!.Message);
            }

            outgoing = RequestPreparation.Prepare(definition, values, accessToken.Value.AccessToken, run.Root).Request!;
        }

        if (certificates is not null)
        {
            var certificate = await ClientCertificates.ForAsync(certificates, run.Root, variables.EnvironmentId, outgoing.Url, token);
            if (!certificate.IsSuccess)
            {
                return (null, certificate.Error!.Message);
            }

            outgoing = outgoing with { ClientCertificate = certificate.Value };
        }

        return (outgoing, null);
    }

    /// <summary>Checks a response against the plan's assertions and adds its sample, saving the response when asked to.</summary>
    private async Task RecordAsync(ActiveRun run, SampleSite site, HttpResponseData data, double latency, string url, int sent)
    {
        var path = site.Slot.Path;
        var assertions = run.Plan.AssertionsFor(path);
        var contentType = data.Headers.FirstOrDefault(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).Value;
        var (mediaType, charset) = ResponseBodyDecoder.ParseContentType(contentType);
        var body = assertions.Any(a => a.BodyContains is not null || a.BodyNotContains is not null)
            ? ResponseBodyDecoder.Decode(data.Body, mediaType, charset).Body
            : null;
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
            site.Slot.Thread,
            site.Slot.Iteration,
            (long)site.At.TotalMilliseconds,
            Math.Round(latency, 1),
            data.StatusCode,
            reason,
            site.Method,
            url,
            site.Slot.Row,
            kept && !pdf ? ActiveRun.Preview(data.Body) : null,
            site.BodyPath,
            mediaType,
            file,
            site.EnvironmentName);
        run.Add(path, sample, data.BytesSent > 0 ? data.BytesSent : sent, data.Body.LongLength, site.Slot.EnvironmentPath);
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

        return assertions.Select(assertion => AssertionFailure(assertion, response, body, latencyMs)).FirstOrDefault(reason => reason is not null);
    }

    /// <summary>Why a response fails one assertion; <c>null</c> when it passes.</summary>
    private static string? AssertionFailure(RunAssertion assertion, HttpResponseData response, string? body, double latencyMs)
    {
        if (assertion.Status.Count > 0 && !assertion.Status.Any(p => RunText.StatusMatches(p, response.StatusCode)))
        {
            return $"Expected status {string.Join(" or ", assertion.Status)}, got {response.StatusCode}";
        }

        if (assertion.MaxTime is { } max && latencyMs > max.TotalMilliseconds)
        {
            return $"Took {latencyMs:0}ms, more than {RunText.FormatDuration(max)}";
        }

        if (body is null)
        {
            return null;
        }

        if (assertion.BodyContains is { } contains && !body.Contains(contains, StringComparison.Ordinal))
        {
            return $"Body doesn't contain '{contains}'";
        }

        return assertion.BodyNotContains is { } notContains && body.Contains(notContains, StringComparison.Ordinal)
            ? $"Body contains '{notContains}'"
            : null;
    }
}
