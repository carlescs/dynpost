using System.Collections;
using Dynpost.Domain.Requests;

namespace Dynpost.Domain.Tests.Requests;

public sealed class DynamicVariablesAndSettingsTests
{
    [Fact]
    public void DynamicVariables_WrappedDictionary_SupportsIndexerKeysValuesContainsKeyAndEnumeration()
    {
        var baseVars = new Dictionary<string, string> { ["host"] = "api.test" };
        var now = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
        var wrapped = DynamicVariables.With(baseVars, now, new Random(42));

        Assert.Single(wrapped);
        Assert.Equal(["host"], wrapped.Keys.ToList());
        Assert.Equal(["api.test"], wrapped.Values.ToList());
        Assert.True(wrapped.ContainsKey("host"));
        Assert.True(wrapped.ContainsKey("$uuid"));
        Assert.False(wrapped.ContainsKey("missing"));
        Assert.Equal("api.test", wrapped["host"]);
        Assert.NotEmpty(wrapped["$timestamp"]);
        Assert.Throws<KeyNotFoundException>(() => _ = wrapped["$unknownDynamic"]);

        var enumerated = new List<KeyValuePair<string, string>>();
        foreach (var kv in (IEnumerable)wrapped)
        {
            enumerated.Add((KeyValuePair<string, string>)kv);
        }

        Assert.Single(enumerated);
    }

    [Fact]
    public void RequestSettings_EffectiveTimeoutVersionNameAndTryParseVersion()
    {
        var defaults = new RequestSettings();
        Assert.Equal(RequestSettings.DefaultTimeout, defaults.EffectiveTimeout);
        Assert.Equal("1.1", RequestSettings.VersionName(HttpVersionPreference.Http11));
        Assert.Equal("2", RequestSettings.VersionName(HttpVersionPreference.Http2));
        Assert.Throws<ArgumentOutOfRangeException>(() => RequestSettings.VersionName((HttpVersionPreference)99));

        Assert.True(RequestSettings.TryParseVersion("http/1.1", out var v11));
        Assert.Equal(HttpVersionPreference.Http11, v11);
        Assert.True(RequestSettings.TryParseVersion("2.0", out var v2));
        Assert.Equal(HttpVersionPreference.Http2, v2);
        Assert.False(RequestSettings.TryParseVersion("3", out _));
    }
}
