using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Dynpost.Application.Instances;

namespace Dynpost.Infrastructure.Instances;

/// <summary>
/// The running instance keeps a lock file open exclusively, which the system releases however the
/// process ends, and listens on a named pipe (only the same user can connect) for others asking it
/// to show its window.
/// </summary>
public sealed class LockFileSingleInstance(string lockFilePath) : ISingleInstance, IDisposable
{
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    private readonly CancellationTokenSource _stopped = new();
    private readonly string _pipeName = PipeName(lockFilePath);
    private FileStream? _lock;
    private bool _listening;

    public bool TryClaim()
    {
        if (_lock is not null)
        {
            return true;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(lockFilePath))!);
            _lock = new FileStream(lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException) when (File.Exists(lockFilePath))
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without a lock file there is no telling: never keep the app from starting over it.
            Trace.TraceWarning($"Could not create '{lockFilePath}': {ex.Message}");
            return true;
        }
    }

    public bool ShowRunning()
    {
        if (OperatingSystem.IsWindows())
        {
            // Only the process the user just started may bring a window to the front; pass that on.
            AllowSetForegroundWindow(AnyProcess);
        }

        // Startup is synchronous (the window needs the main thread), and a synchronous pipe can't
        // time out a read: ask on a thread of its own, left behind if the other end hangs.
        var answered = false;
        var asking = new Thread(() => Volatile.Write(ref answered, AskToShow())) { IsBackground = true };
        asking.Start();
        return asking.Join(AnswerTimeout * 2) && Volatile.Read(ref answered);
    }

    public void Listen(Action showRequested)
    {
        if (_lock is not null)
        {
            _listening = true;
            _ = Task.Run(() => ListenAsync(showRequested, _stopped.Token));
        }
    }

    /// <summary>Stops listening and, once that is done, lets another process be the running instance.</summary>
    public void Dispose()
    {
        if (_stopped.IsCancellationRequested)
        {
            return;
        }

        _stopped.Cancel();
        if (!_listening)
        {
            Release();
        }
    }

    private void Release()
    {
        _lock?.Dispose();
        _lock = null;
    }

    private bool AskToShow()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(
                ".", _pipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(AnswerTimeout);
            // A connection alone proves nothing (it may be queued): the answer says the window shows.
            return pipe.ReadByte() == 1;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task ListenAsync(Action showRequested, CancellationToken cancellationToken)
    {
        await AnswerRequestsAsync(showRequested, cancellationToken);
        // Only now that the pipe is closed, so the next instance's pipe never meets this one's.
        Release();
    }

    private async Task AnswerRequestsAsync(Action showRequested, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                showRequested();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(AnswerTimeout * 2);
                await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
                // Closing now could drop the answer: wait for the other end to close first.
                _ = await pipe.ReadAsync(new byte[1], timeout.Token);
            }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                // Such as a client that went away: keep listening, without spinning.
                Trace.TraceWarning($"Could not answer another instance: {ex.Message}");
                await Task.Delay(RetryDelay, CancellationToken.None);
            }
        }
    }

    // Pipe names are shared by the whole computer, and on Unix are socket paths with a short
    // limit: a hash of the lock file's path is unique per user and brief.
    private static string PipeName(string path) =>
        "dynpost-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path))))[..16];

    private const uint AnyProcess = 0xFFFFFFFF; // ASFW_ANY

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
