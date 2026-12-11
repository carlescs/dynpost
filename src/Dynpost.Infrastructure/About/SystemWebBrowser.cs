using System.ComponentModel;
using System.Diagnostics;
using Dynpost.Application.About;
using Dynpost.Application.Common;

namespace Dynpost.Infrastructure.About;

/// <summary>
/// Opens web pages with the user's default browser: through the shell on Windows, <c>open</c> on
/// macOS and <c>xdg-open</c> elsewhere.
/// </summary>
public sealed class SystemWebBrowser : IWebBrowser
{
    public Result<Unit> Open(Uri url)
    {
        if (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
        {
            return new Error(ErrorCodes.InvalidRequest, $"Only web pages can be opened: {url}");
        }

        var start = StartInfo(url);
        try
        {
            // The browser runs on its own; nothing waits for it.
            using var process = Process.Start(start);
            return Unit.Value;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return new Error(ErrorCodes.Io, $"The browser could not be started: {ex.Message}");
        }
    }

    /// <summary>How to open a URL in the system's browser: through the shell on Windows, <c>open</c> on macOS, <c>xdg-open</c> elsewhere.</summary>
    internal static ProcessStartInfo StartInfo(Uri url)
    {
        if (OperatingSystem.IsWindows())
        {
            return new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true };
        }

        var opener = OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        return new ProcessStartInfo(opener) { ArgumentList = { url.AbsoluteUri } };
    }
}
