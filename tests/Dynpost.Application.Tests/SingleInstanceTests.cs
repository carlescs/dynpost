using Dynpost.Application.Common;
using Dynpost.Application.Instances;
using Dynpost.Application.Settings;
using NSubstitute;

namespace Dynpost.Application.Tests;

public class SingleInstanceTests
{
    private readonly IAppSettingsStore _store = Substitute.For<IAppSettingsStore>();
    private readonly ISingleInstance _instance = Substitute.For<ISingleInstance>();
    private AppSettings _saved = new("/work/api");

    public SingleInstanceTests()
    {
        _store.Load().Returns(_ => _saved);
        _store.UpdateAsync(Arg.Any<Func<AppSettings, AppSettings>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _saved = call.Arg<Func<AppSettings, AppSettings>>()(_saved);
                return Task.FromResult<Result<AppSettings>>(_saved);
            });
    }

    [Fact]
    public void TheFirstInstance_Runs()
    {
        _instance.TryClaim().Returns(true);

        Assert.True(new ClaimInstance(_store, _instance).Execute());
        _instance.DidNotReceive().ShowRunning();
    }

    [Fact]
    public void ASecondInstance_ShowsTheFirstAndEnds()
    {
        _instance.ShowRunning().Returns(true);

        Assert.False(new ClaimInstance(_store, _instance).Execute());
        _instance.Received(1).ShowRunning();
    }

    [Fact]
    public void ASecondInstance_RunsWhenTheUserAllowsSeveral()
    {
        _saved = new AppSettings(MultipleInstances: true);

        Assert.True(new ClaimInstance(_store, _instance).Execute());
        // Still tries to be the running instance, for when the setting is turned off.
        _instance.Received(1).TryClaim();
        _instance.DidNotReceive().ShowRunning();
    }

    [Fact]
    public void AnInstanceStartedWhileTheFirstCloses_TakesItsPlace()
    {
        _instance.TryClaim().Returns(false, false, true);

        Assert.True(new ClaimInstance(_store, _instance).Execute());
        _instance.Received(2).ShowRunning();
    }

    [Fact]
    public void AnInstanceThatNeverAnswers_DoesNotKeepTheAppFromStarting()
    {
        Assert.True(new ClaimInstance(_store, _instance).Execute());
        _instance.Received(ClaimInstance.MaxAttempts).ShowRunning();
    }

    [Fact]
    public async Task AllowingSeveral_IsSaved_AndTheDefaultIsOmitted()
    {
        var allowed = await new SetMultipleInstances(_store).ExecuteAsync(allowed: true);

        Assert.True(allowed.Value!.MultipleInstances);
        Assert.Equal(new AppSettings("/work/api", MultipleInstances: true), _saved);

        var single = await new SetMultipleInstances(_store).ExecuteAsync(allowed: false);

        Assert.False(single.Value!.MultipleInstances);
        Assert.Equal(new AppSettings("/work/api"), _saved);
    }
}
