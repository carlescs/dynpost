using System.Diagnostics;
using Photino.NET;

namespace Dynpost.Desktop.Window;

/// <summary>
/// Notifications from the operating system, for news the user may miss while the window isn't in
/// front (it is hidden in the tray, minimized or behind other windows): a balloon or toast from
/// the tray icon on Windows, and the desktop's notifications through <c>notify-send</c> on Linux.
/// Nothing is shown elsewhere, or while the window has the focus, where the UI tells the user itself.
/// </summary>
internal sealed class SystemNotifications(WindowTray tray)
{
    private const string NotifySend = "notify-send";
    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    private volatile bool _focused = true;
    private bool _noNotifySend;
    private bool _noActions;

    /// <summary>Follows whether <paramref name="window"/> has the focus (before it is created).</summary>
    public void Attach(PhotinoWindow window)
    {
        window.RegisterFocusInHandler((_, _) => _focused = true);
        window.RegisterFocusOutHandler((_, _) => _focused = false);
    }

    /// <summary>
    /// Shows a notification unless the window has the focus; clicking it (where the system lets
    /// it be clicked) brings the window to the front and calls <paramref name="clicked"/>.
    /// </summary>
    public void Show(string title, string text, Action clicked)
    {
        if (_focused)
        {
            return;
        }

        void Open()
        {
            tray.ShowWindow();
            clicked();
        }

        if (OperatingSystem.IsWindows())
        {
            tray.Notify(title, text, Open);
        }
        else if (OperatingSystem.IsLinux() && !_noNotifySend)
        {
            _ = Task.Run(() => NotifySendAsync(title, text, Open));
        }
    }

    private async Task NotifySendAsync(string title, string text, Action clicked)
    {
        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "dynpost.png");
            List<string> arguments = ["--app-name=Dynpost", $"--icon={icon}"];
            if (!_noActions)
            {
                // Waits until the notification is clicked or closed, and prints the action clicked.
                arguments.Add("--action=default=View results");
            }

            arguments.AddRange([title, text]);
            var (exitCode, output) = await RunAsync(arguments);
            if (exitCode != 0 && !_noActions)
            {
                // Older notify-send has no actions: show it without one.
                _noActions = true;
                arguments.RemoveAll(argument => argument.StartsWith("--action=", StringComparison.Ordinal));
                (exitCode, output) = await RunAsync(arguments);
            }

            if (exitCode == 0 && output.Trim() == "default")
            {
                clicked();
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // notify-send isn't installed: the UI's own notification has to do.
            _noNotifySend = true;
        }
        catch (Exception ex)
        {
            Trace.TraceError($"Showing a notification failed: {ex}");
        }
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(NotifySend)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("notify-send didn't start.");
        var output = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(LongestWait);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            return (-1, string.Empty);
        }

        return (process.ExitCode, await output);
    }
}
