using System.ComponentModel;
using Dynpost.Infrastructure.Secrets;

namespace Dynpost.Infrastructure.Tests.Secrets;

/// <summary>Runs a real process (the .NET host, present wherever the tests run).</summary>
public sealed class KeychainProcessTests
{
    [Fact]
    public void Run_ReturnsTheExitCodeAndOutput()
    {
        var run = KeychainProcess.Run("dotnet", ["--version"]);

        Assert.Equal(0, run.ExitCode);
        Assert.NotEmpty(run.Output.Trim());
        Assert.Empty(run.Error.Trim());
    }

    [Fact]
    public void Run_ReportsWhatTheToolWritesToStandardError()
    {
        var run = KeychainProcess.Run("dotnet", ["no-such-command-for-dynpost"]);

        Assert.NotEqual(0, run.ExitCode);
        Assert.NotEmpty(run.Error.Trim() + run.Output.Trim());
    }

    [Fact]
    public void Run_ThrowsWhenTheToolIsMissing()
    {
        Assert.Throws<Win32Exception>(() => KeychainProcess.Run("dynpost-no-such-tool", []));
    }
}
