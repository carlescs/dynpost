using System.Diagnostics;

namespace Dynpost.Infrastructure.Tests.Git;

/// <summary>Runs git directly to arrange and inspect test repositories.</summary>
internal static class TestGit
{
    public static string Run(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var process = new Process { StartInfo = startInfo };
        // Read standard error as it arrives, so a full pipe can't block git while we read its output.
        var error = new System.Text.StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                error.AppendLine(e.Data);
            }
        };
        process.Start();
        process.BeginErrorReadLine();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        var errorText = error.ToString();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"git {string.Join(' ', arguments)} failed ({process.ExitCode}): {errorText}");
        }

        return output;
    }

    /// <summary>Gives a repository an identity and settings that make tests independent of the machine.</summary>
    public static void Configure(string repository, string name = "Test")
    {
        Run(repository, "config", "user.name", name);
        Run(repository, "config", "user.email", $"{name.ToLowerInvariant()}@example.com");
        Run(repository, "config", "commit.gpgsign", "false");
        Run(repository, "config", "core.autocrlf", "false");
    }

    public static void CommitAll(string repository, string message)
    {
        Run(repository, "add", "--all");
        Run(repository, "commit", "--quiet", "--message", message);
    }

    public static string Head(string repository) => Run(repository, "rev-parse", "HEAD").Trim();
}
