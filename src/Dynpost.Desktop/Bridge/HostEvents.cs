using System.Diagnostics;
using System.Text.Json;
using Dynpost.Application.Runs;
using Dynpost.Application.Workspaces;

namespace Dynpost.Desktop.Bridge;

/// <summary>
/// Tells the UI about changes it didn't make itself (for example, an AI assistant editing requests
/// through the MCP server), so it can re-read what changed. Events are sent once the bridge is
/// connected to the window; until then they are dropped, as there is no UI to update.
/// </summary>
internal sealed class HostEvents
{
    private Func<string, Task>? _send;

    /// <summary>Sends events through <paramref name="send"/> from now on.</summary>
    public void Connect(Func<string, Task> send) => Volatile.Write(ref _send, send);

    /// <summary>Files of the open workspace changed (or, with no paths, something else in it, such as the selected environment).</summary>
    /// <param name="paths">The workspace paths of the files and folders that changed.</param>
    public Task WorkspaceChangedAsync(IReadOnlyList<string> paths) =>
        SendAsync(BridgeEventTypes.WorkspaceChanged, new WorkspaceChangedEvent(paths));

    /// <summary>
    /// The open workspace's files or git state changed (in the app, in other programs or through
    /// other git tools), so the git status may have too.
    /// </summary>
    public Task GitChangedAsync() =>
        SendAsync(BridgeEventTypes.GitChanged, new GitChangedEvent());

    /// <summary>
    /// Files the UI shows changed on disk, by anyone: those at <paramref name="paths"/> (workspace
    /// paths), or any of them when <paramref name="paths"/> is <see langword="null"/>.
    /// </summary>
    public Task FilesChangedAsync(IReadOnlyList<string>? paths) =>
        SendAsync(BridgeEventTypes.FilesChanged, new FilesChangedEvent(paths));

    /// <summary>A run of the plan at <paramref name="planPath"/> started outside the UI, so the UI can follow it.</summary>
    public Task RunStartedAsync(string planPath, string runId) =>
        SendAsync(BridgeEventTypes.RunStarted, new RunStartedEvent(planPath, runId));

    /// <summary>A scheduled run started, ended or couldn't start.</summary>
    public Task RunScheduledAsync(ScheduledRunNotice notice) =>
        SendAsync(BridgeEventTypes.RunScheduled, notice);

    /// <summary>
    /// The user asked, outside the UI, to see a run of the plan at <paramref name="planPath"/> of the
    /// workspace at <paramref name="root"/>.
    /// </summary>
    public Task RunOpenAsync(string root, string planPath, string runId) =>
        SendAsync(BridgeEventTypes.RunOpen, new RunOpenEvent(root, planPath, runId));

    /// <summary>Something outside the UI asked it to open a workspace file in a tab.</summary>
    public Task OpenRequestedAsync(WorkspaceItemDto item) =>
        SendAsync(BridgeEventTypes.ItemOpen, item);

    /// <summary>The window was maximized or restored, so the UI's title bar buttons change.</summary>
    public Task WindowStateChangedAsync(WindowStateDto state) =>
        SendAsync(BridgeEventTypes.WindowStateChanged, state);

    /// <summary>The user chose Quit in the tray icon's menu, so the UI should quit as its own Quit does.</summary>
    public Task QuitRequestedAsync() =>
        SendAsync(BridgeEventTypes.QuitRequested, new QuitRequestedEvent());

    private async Task SendAsync(string type, object payload)
    {
        if (Volatile.Read(ref _send) is not { } send)
        {
            return;
        }

        try
        {
            await send(JsonSerializer.Serialize(new BridgeEvent(type, payload), BridgeRouter.JsonOptions));
        }
        catch (Exception ex)
        {
            Trace.TraceError($"Bridge event '{type}' failed: {ex}");
        }
    }
}
