using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class ExpectedStateTests
{
    private static ProxyTargetDefinition Definition(string expected) => new()
    {
        Name = "probe",
        Handler = "ini-root",
        Expected = expected,
    };

    [Fact]
    public void HttpHttpsFallsBackToTheHttpValue()
    {
        var expected = ExpectedState.HttpHttps(new ProxyState { HttpProxy = "http://only:1" });

        Assert.Equal("http://only:1", expected.HttpProxy);
        Assert.Equal("http://only:1", expected.HttpsProxy);
    }

    [Fact]
    public void SingleUrlCarriesThePickedUrlOnBothSchemes()
    {
        var expected = ExpectedState.SingleUrl(new ProxyState
        {
            HttpProxy = "http://plain:1",
            HttpsProxy = "http://secure:2",
        });

        Assert.Equal("http://secure:2", expected.HttpProxy);
        Assert.Equal("http://secure:2", expected.HttpsProxy);
        Assert.Equal("", expected.Socks5Proxy);
    }

    [Fact]
    public void SingleUrlRecordsSocksWhenThatIsWhatWasPicked()
    {
        var expected = ExpectedState.SingleUrl(new ProxyState { Socks5Proxy = "socks5://127.0.0.1:7891" });

        Assert.Equal("socks5://127.0.0.1:7891", expected.HttpProxy);
        Assert.Equal("socks5://127.0.0.1:7891", expected.Socks5Proxy);
    }

    [Fact]
    public void FullEnvironmentKeepsAllFourValues()
    {
        var expected = ExpectedState.Build(
            Definition("env-vars"),
            new ProxyState
            {
                HttpProxy = "http://127.0.0.1:7890",
                Socks5Proxy = "socks5://127.0.0.1:7891",
                NoProxy = "localhost",
            });

        Assert.Equal("http://127.0.0.1:7890", expected.HttpProxy);
        Assert.Equal("http://127.0.0.1:7890", expected.HttpsProxy);
        Assert.Equal("socks5://127.0.0.1:7891", expected.Socks5Proxy);
        Assert.Equal("localhost", expected.NoProxy);
    }

    [Fact]
    public void WgetPreventsThePathologicalEmptyProxyAssignment()
    {
        // wget decides whether to use a proxy at all; an empty http_proxy with
        // use_proxy on is a broken configuration, so a fallback is projected.
        var expected = ExpectedState.Wget(new ProxyState { Socks5Proxy = "socks5://127.0.0.1:7891" });

        Assert.Equal("socks5://127.0.0.1:7891", expected.HttpProxy);
        Assert.Equal("socks5://127.0.0.1:7891", expected.HttpsProxy);
    }

    [Fact]
    public void IndifferentExpectedModesUseHttpHttps()
    {
        var expected = ExpectedState.Build(Definition("http-https"), new ProxyState { HttpProxy = "http://x:1" });

        Assert.Equal("http://x:1", expected.HttpProxy);
        Assert.Equal("http://x:1", expected.HttpsProxy);
    }

    [Fact]
    public void DiffComparesNormalizedValues()
    {
        var mismatches = ExpectedState.Diff(
            new ProxyState { HttpProxy = "  http://x:1  ", HttpsProxy = "None" },
            new ProxyState { HttpProxy = "http://x:1", HttpsProxy = "" });

        Assert.Empty(mismatches);
    }

    [Fact]
    public void DiffReportsEveryDifferingKey()
    {
        var mismatches = ExpectedState.Diff(
            new ProxyState { HttpProxy = "http://a:1" },
            new ProxyState { HttpProxy = "http://b:2", NoProxy = "localhost" });

        Assert.Equal(2, mismatches.Count);
        Assert.Equal(ProxyStateKey.HttpProxy, mismatches[0].Key);
        Assert.Equal("http://a:1", mismatches[0].Actual);
        Assert.Equal("http://b:2", mismatches[0].Expected);
        Assert.Equal(ProxyStateKey.NoProxy, mismatches[1].Key);
    }

    [Fact]
    public void SystemProxyToleratesBypassDomainsTheClientAdded()
    {
        var mismatches = ExpectedState.Diff(
            Definition("system-proxy"),
            actual: new ProxyState
            {
                HttpProxy = "http://127.0.0.1:7890",
                NoProxy = "localhost,127.0.0.1,192.168.0.0/16,<local>",
            },
            expected: new ProxyState
            {
                HttpProxy = "http://127.0.0.1:7890",
                NoProxy = "localhost,127.0.0.1",
            });

        Assert.Empty(mismatches);
    }

    [Fact]
    public void SystemProxyStillComparesEndpointsExactly()
    {
        var mismatches = ExpectedState.Diff(
            Definition("system-proxy"),
            actual: new ProxyState { HttpProxy = "http://127.0.0.1:9999" },
            expected: new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.Single(mismatches);
        Assert.Equal(ProxyStateKey.HttpProxy, mismatches[0].Key);
    }

    [Fact]
    public void SystemProxyReportsAMissingRequestedBypassDomain()
    {
        var mismatches = ExpectedState.Diff(
            Definition("system-proxy"),
            actual: new ProxyState { NoProxy = "localhost" },
            expected: new ProxyState { NoProxy = "localhost,example.com" });

        Assert.Single(mismatches);
        Assert.Equal(ProxyStateKey.NoProxy, mismatches[0].Key);
    }

    [Fact]
    public void SystemProxyComparesBypassDomainsCaseInsensitively()
    {
        var mismatches = ExpectedState.Diff(
            Definition("system-proxy"),
            actual: new ProxyState { NoProxy = "LocalHost" },
            expected: new ProxyState { NoProxy = "localhost" });

        Assert.Empty(mismatches);
    }

    [Fact]
    public void OtherTargetsDoNotGetTheBypassRelaxation()
    {
        var mismatches = ExpectedState.Diff(
            Definition("http-https"),
            actual: new ProxyState { NoProxy = "localhost,extra" },
            expected: new ProxyState { NoProxy = "localhost" });

        Assert.Single(mismatches);
    }

    [Fact]
    public void BypassDomainsHonoredIsTrueForAProfileWithNoBypassList()
    {
        Assert.True(ExpectedState.BypassDomainsHonored("localhost,<local>", ""));
    }

    [Fact]
    public void HasAnyProxyStateIgnoresPlaceholders()
    {
        Assert.False(ExpectedState.HasAnyProxyState(ProxyState.Empty));
        Assert.False(ExpectedState.HasAnyProxyState(new ProxyState { HttpProxy = "None" }));
        Assert.True(ExpectedState.HasAnyProxyState(new ProxyState { NoProxy = "localhost" }));
    }

    [Fact]
    public void GradleProjectionRoundTripsThroughItsOwnWriter()
    {
        var state = new ProxyState { HttpProxy = "http://127.0.0.1:7890", NoProxy = "localhost" };
        var expected = ExpectedState.Gradle(state);

        Assert.Equal(state.HttpProxy, expected.HttpProxy);
        Assert.Equal(state.NoProxy, expected.NoProxy);
    }
}
