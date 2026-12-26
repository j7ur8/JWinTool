using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class ProxyUrlTests
{
    [Fact]
    public void ParsesSchemeHostPortAndCredentials()
    {
        var parts = ProxyUrl.Parse("http://ada:secret@127.0.0.1:8080");

        Assert.NotNull(parts);
        Assert.Equal("http", parts.Protocol);
        Assert.Equal("127.0.0.1", parts.Host);
        Assert.Equal("8080", parts.Port);
        Assert.Equal("ada", parts.Username);
        Assert.Equal("secret", parts.Password);
    }

    [Theory]
    [InlineData("http://host", "80")]
    [InlineData("https://host", "443")]
    [InlineData("socks5://host", "1080")]
    [InlineData("socks4://host", "1080")]
    public void AppliesTheProtocolDefaultPort(string url, string expectedPort)
    {
        Assert.Equal(expectedPort, ProxyUrl.Parse(url)?.Port);
    }

    [Fact]
    public void AnExplicitPortWinsOverTheDefault()
    {
        Assert.Equal("9999", ProxyUrl.Parse("https://host:9999")?.Port);
    }

    [Fact]
    public void AcceptsABareHostAndPort()
    {
        // The WinINET registry stores this form and users type it, so rejecting it
        // would make `set system <profile>` fail on a perfectly ordinary value.
        var parts = ProxyUrl.Parse("127.0.0.1:7890");

        Assert.NotNull(parts);
        Assert.Equal("http", parts.Protocol);
        Assert.Equal("127.0.0.1", parts.Host);
        Assert.Equal("7890", parts.Port);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    public void ReturnsNullForUnusableInput(string value)
    {
        Assert.Null(ProxyUrl.Parse(value));
    }

    [Fact]
    public void PercentDecodesCredentials()
    {
        var parts = ProxyUrl.Parse("http://user%40corp:p%40ss@host:1");

        Assert.Equal("user@corp", parts?.Username);
        Assert.Equal("p@ss", parts?.Password);
    }

    [Fact]
    public void BuildsAUrlFromParts()
    {
        Assert.Equal("http://host:8080", ProxyUrl.Build("http", "host", "8080"));
        Assert.Equal("socks5://host:1080", ProxyUrl.Build("socks5", "host", "1080"));
        Assert.Equal("http://ada:secret@host:1", ProxyUrl.Build("http", "host", "1", "ada", "secret"));
        Assert.Equal("http://ada@host:1", ProxyUrl.Build("http", "host", "1", "ada", ""));
    }

    [Fact]
    public void OmitsThePortWhenThereIsNone()
    {
        Assert.Equal("http://host", ProxyUrl.Build("http", "host", ""));
    }

    [Fact]
    public void BuildReturnsEmptyWithoutAHost()
    {
        Assert.Equal("", ProxyUrl.Build("http", "", "8080"));
    }

    [Fact]
    public void BuildFallsBackToHttpWithNoScheme()
    {
        Assert.Equal("http://host:1", ProxyUrl.Build("", "host", "1"));
    }

    [Fact]
    public void PickPrefersHttpsThenHttpThenSocks5()
    {
        Assert.Equal("https", ProxyUrl.Pick(new ProxyState
        {
            HttpProxy = "http",
            HttpsProxy = "https",
            Socks5Proxy = "socks5",
        }));

        Assert.Equal("http", ProxyUrl.Pick(new ProxyState { HttpProxy = "http", Socks5Proxy = "socks5" }));

        Assert.Equal("socks5", ProxyUrl.Pick(new ProxyState { Socks5Proxy = "socks5" }));

        Assert.Equal("", ProxyUrl.Pick(ProxyState.Empty));
    }
}
