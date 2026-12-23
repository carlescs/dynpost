using Dynpost.Infrastructure.Instances;
using Dynpost.Infrastructure.Tests.Git;

namespace Dynpost.Infrastructure.Tests.Instances;

public sealed class LockFileSingleInstanceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly LockFileSingleInstance _first;
    private readonly LockFileSingleInstance _second;

    public LockFileSingleInstanceTests()
    {
        _first = Create();
        _second = Create();
    }

    public void Dispose()
    {
        _first.Dispose();
        _second.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public void OnlyOneClaims_UntilItEnds()
    {
        Assert.True(_first.TryClaim());
        Assert.True(_first.TryClaim());
        Assert.False(_second.TryClaim());

        _first.Dispose();

        Assert.True(_second.TryClaim());
    }

    [Fact]
    public void ShowRunning_AsksTheRunningInstanceEachTime()
    {
        var shown = 0;
        Assert.True(_first.TryClaim());
        _first.Listen(() => Interlocked.Increment(ref shown));

        // A slow machine may need more than one try, as ClaimInstance makes.
        Assert.True(SpinWait.SpinUntil(_second.ShowRunning, TimeSpan.FromSeconds(10)));
        var afterFirst = Volatile.Read(ref shown);
        Assert.True(afterFirst >= 1);
        Assert.True(SpinWait.SpinUntil(_second.ShowRunning, TimeSpan.FromSeconds(10)));
        Assert.True(Volatile.Read(ref shown) > afterFirst);
    }

    [Fact]
    public void ShowRunning_FailsWhenNothingListens()
    {
        Assert.False(_second.ShowRunning());

        Assert.True(_first.TryClaim());
        _first.Listen(() => { });
        _first.Dispose();

        Assert.False(_second.ShowRunning());
        // The lock goes once the listener has stopped.
        Assert.True(SpinWait.SpinUntil(_second.TryClaim, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void AnInstanceThatDidNotClaim_DoesNotListen()
    {
        _first.Listen(() => { });

        Assert.False(_second.ShowRunning());
    }

    [Fact]
    public void WhereTheLockFileCannotBeCreated_TheAppMayRun()
    {
        var file = _temp.Combine("file");
        File.WriteAllText(file, string.Empty);
        using var instance = new LockFileSingleInstance(Path.Combine(file, "instance.lock"));

        Assert.True(instance.TryClaim());
    }

    private LockFileSingleInstance Create() => new(_temp.Combine("Dynpost", "instance.lock"));
}
