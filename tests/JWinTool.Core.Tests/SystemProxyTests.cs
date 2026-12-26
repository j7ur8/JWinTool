using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class SystemProxyTests
{
    [Fact]
    public void EncodesASinglePairAsTheSingleFieldForm()
    {
        var endpoints = new SystemProxy.Endpoints(
            new SystemProxy.Endpoint("127.0.0.1", "7890"),
            new SystemProxy.Endpoint("127.0.0.1", "7890"),
            null,
            []);

        // The single form is what proxy clients like Clash write, so producing it
        // keeps the two tools from rewriting each other's value.
        Assert.Equal("127.0.0.1:7890", SystemProxy.EncodeProxyServer(endpoints));
    }

    [Fact]
    public void EncodesDifferingProtocolsInThePerProtocolForm()
    {
        var endpoints = new SystemProxy.Endpoints(
            new SystemProxy.Endpoint("10.0.0.1", "8080"),
            new SystemProxy.Endpoint("10.0.0.2", "8443"),
            null,
            []);

        Assert.Equal("http=10.0.0.1:8080;https=10.0.0.2:8443", SystemProxy.EncodeProxyServer(endpoints));
    }

    [Fact]
    public void EncodesSocksWithTheSocksKey()
    {
        var endpoints = new SystemProxy.Endpoints(
            null,
            null,
            new SystemProxy.Endpoint("127.0.0.1", "7891"),
            []);

        Assert.Equal("socks=127.0.0.1:7891", SystemProxy.EncodeProxyServer(endpoints));
    }

    [Fact]
    public void DecodesTheSingleFieldFormAsWebAndSecure()
    {
        var endpoints = SystemProxy.DecodeProxyServer("127.0.0.1:7890", []);

        Assert.Equal("127.0.0.1", endpoints.Web?.Host);
        Assert.Equal("7890", endpoints.Web?.Port);
        Assert.Equal(endpoints.Web, endpoints.Secure);
        // The single form does not describe SOCKS.
        Assert.Null(endpoints.Socks);
    }

    [Fact]
    public void DecodesThePerProtocolForm()
    {
        var endpoints = SystemProxy.DecodeProxyServer(
            "http=10.0.0.1:8080;https=10.0.0.2:8443;socks=127.0.0.1:7891",
            []);

        Assert.Equal(new SystemProxy.Endpoint("10.0.0.1", "8080"), endpoints.Web);
        Assert.Equal(new SystemProxy.Endpoint("10.0.0.2", "8443"), endpoints.Secure);
        Assert.Equal(new SystemProxy.Endpoint("127.0.0.1", "7891"), endpoints.Socks);
    }

    [Fact]
    public void FillsInTheProtocolDefaultPortWhenOmitted()
    {
        var endpoints = SystemProxy.DecodeProxyServer("socks=127.0.0.1", []);

        // Without this the read-back would be "socks5://127.0.0.1" while the
        // projection says "socks5://127.0.0.1:1080", and profile matching would
        // never agree.
        Assert.Equal("1080", endpoints.Socks?.Port);
    }

    [Theory]
    [InlineData("[::1]:8080", "::1", "8080")]
    [InlineData("[fe80::1]", "fe80::1", "80")]
    public void ParsesBracketedIpv6Literals(string value, string expectedHost, string expectedPort)
    {
        var endpoints = SystemProxy.DecodeProxyServer(value, []);
        Assert.Equal(expectedHost, endpoints.Web?.Host);
        Assert.Equal(expectedPort, endpoints.Web?.Port);
    }

    [Fact]
    public void DropsCredentialsBecauseWinInetStoresNone()
    {
        var expected = SystemProxy.ExpectedState(new ProxyState
        {
            HttpProxy = "http://ada:secret@127.0.0.1:7890",
        });

        Assert.Equal("http://127.0.0.1:7890", expected.HttpProxy);
        Assert.Equal("http://127.0.0.1:7890", expected.HttpsProxy);
    }

    [Fact]
    public void ReportsTheSecureEndpointAsHttpBecauseThatIsHowItIsRebuilt()
    {
        var expected = SystemProxy.ExpectedState(new ProxyState { HttpsProxy = "https://127.0.0.1:7890" });

        Assert.Equal("http://127.0.0.1:7890", expected.HttpsProxy);
    }

    [Fact]
    public void ReportsSocksAsSocks5()
    {
        var expected = SystemProxy.ExpectedState(new ProxyState { Socks5Proxy = "socks5://127.0.0.1:7891" });

        Assert.Equal("socks5://127.0.0.1:7891", expected.Socks5Proxy);
    }

    [Fact]
    public void SplitsBypassDomainsOnEitherSeparator()
    {
        Assert.Equal(
            ["localhost", "127.0.0.1", "<local>"],
            SystemProxy.BypassDomainList("localhost;127.0.0.1,<local>"));
    }

    [Fact]
    public void ApplyingAProfileWithNoBypassListKeepsTheExistingOne()
    {
        using var scratch = new ScratchStore();
        var store = scratch.SystemProxy;
        store.Apply(new ProxyState { HttpProxy = "http://127.0.0.1:7890", NoProxy = "localhost;<local>" });

        // A later profile that says nothing about bypassing must not wipe the
        // entries the OS and the proxy client own.
        store.Apply(new ProxyState { HttpProxy = "http://127.0.0.1:9999" });

        Assert.Equal("localhost,<local>", store.CurrentState.NoProxy);
        Assert.Equal("http://127.0.0.1:9999", store.CurrentState.HttpProxy);
    }

    [Fact]
    public void ApplyThenReadRoundTrips()
    {
        using var scratch = new ScratchStore();
        var state = new ProxyState
        {
            HttpProxy = "http://127.0.0.1:7890",
            NoProxy = "localhost,127.0.0.1",
        };

        scratch.SystemProxy.Apply(state);

        Assert.Equal(state.HttpProxy, scratch.SystemProxy.CurrentState.HttpProxy);
        Assert.Equal(state.NoProxy, scratch.SystemProxy.CurrentState.NoProxy);
    }

    [Fact]
    public void ApplyingAnEmptyStateIsTheSameAsClearing()
    {
        using var scratch = new ScratchStore();
        scratch.SystemProxy.Apply(new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        scratch.SystemProxy.Apply(ProxyState.Empty);

        Assert.Equal("", scratch.SystemProxy.CurrentState.HttpProxy);
    }

    [Fact]
    public void ClearingLeavesAnEmptyState()
    {
        using var scratch = new ScratchStore();
        scratch.SystemProxy.Apply(new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        scratch.SystemProxy.Clear();

        Assert.False(ExpectedState.HasAnyProxyState(scratch.SystemProxy.CurrentState));
    }
}
