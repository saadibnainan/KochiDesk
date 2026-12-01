using KochiDesk.Agent;
using Xunit;

/// <summary>KochiDesk works offline: a fresh install must not reach the internet until the user turns a feature on.</summary>
public sealed class OfflineDefaultsTests
{
    private static ConfigStore Store(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), "kochidesk-offline-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        return new ConfigStore(path);
    }

    [Fact]
    public void EveryInternetFeatureStartsOff()
    {
        var c = Store("{}").Get();
        Assert.False(c.Internet.Weather);
        Assert.False(c.Internet.AiUsage);
        Assert.False(c.Internet.Radio);
        Assert.True(string.IsNullOrEmpty(c.Ping.Host));
        Assert.False(c.Display.KeepAwake); // the screen stays on only while the app is open
    }

    [Fact]
    public void ThereIsNoUpdateServerEvenWhenAConfigNamesOne()
    {
        var c = Store("""{"updates":{"auto":true,"repo":"someone/else"}}""").Get();
        Assert.Equal("", c.Updates.Repo);
    }

    [Fact]
    public void AiUsageIsNotPolledUntilTurnedOn()
    {
        Assert.False(new QuotaMonitor(Store("{}"), Microsoft.Extensions.Logging.Abstractions.NullLogger<QuotaMonitor>.Instance).Online());
        Assert.True(new QuotaMonitor(Store("""{"internet":{"aiUsage":true}}"""),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<QuotaMonitor>.Instance).Online());
    }
}
