using JWinTool.Core.Updates;

namespace JWinTool.Core.Tests;

public class UpdateProxyTests
{
    [Fact]
    public void ParsesHostAndPort()
    {
        Assert.True(UpdateProxy.TryParse("127.0.0.1:7890", "http", out var proxy, out var error));

        Assert.Null(error);
        Assert.Equal("http", proxy!.Scheme);
        Assert.Equal("127.0.0.1", proxy.Host);
        Assert.Equal(7890, proxy.Port);
        Assert.False(proxy.HasCredentials);
    }

    [Fact]
    public void ParsesUsernameAndPassword()
    {
        Assert.True(UpdateProxy.TryParse("alice:s3cret@proxy.example.com:3128", "socks5", out var proxy, out _));

        Assert.Equal("alice", proxy!.Username);
        Assert.Equal("s3cret", proxy.Password);
        Assert.Equal("socks5", proxy.Scheme);
        Assert.True(proxy.HasCredentials);
    }

    [Fact]
    public void APasswordMayContainColonsAndAtSigns()
    {
        // The first ':' separates the user from the password and the last '@'
        // separates the credentials from the authority, so a password full of
        // separators still round-trips.
        Assert.True(UpdateProxy.TryParse("alice:p@ss:word@proxy.example.com:8080", "http", out var proxy, out _));

        Assert.Equal("alice", proxy!.Username);
        Assert.Equal("p@ss:word", proxy.Password);
        Assert.Equal("proxy.example.com", proxy.Host);
        Assert.Equal(8080, proxy.Port);
    }

    [Fact]
    public void FormatsBackTheSameValue()
    {
        UpdateProxy.TryParse("alice:s3cret@proxy.example.com:3128", "https", out var proxy, out _);

        Assert.Equal("alice:s3cret@proxy.example.com:3128", proxy!.Format());
    }

    [Fact]
    public void AcceptsABracketedIpv6Address()
    {
        Assert.True(UpdateProxy.TryParse("[::1]:7890", "http", out var proxy, out _));

        Assert.Equal("[::1]", proxy!.Host);
        Assert.Equal(7890, proxy.Port);
    }

    [Fact]
    public void RejectsAnUnbracketedIpv6Address()
    {
        Assert.False(UpdateProxy.TryParse("::1:7890", "http", out _, out var error));
        Assert.Contains("IPv6", error);
    }

    [Theory]
    [InlineData("http://127.0.0.1:7890", "scheme")]
    [InlineData("127.0.0.1", "host:port")]
    [InlineData("127.0.0.1:", "host:port")]
    [InlineData(":7890", "host:port")]
    [InlineData("127.0.0.1:abc", "Port")]
    [InlineData("127.0.0.1:0", "Port")]
    [InlineData("127.0.0.1:65536", "Port")]
    [InlineData("127.0.0.1:7890/path", "host:port")]
    [InlineData("127.0.0.1:7890?x=1", "host:port")]
    [InlineData(":pass@host:1", "username")]
    [InlineData("[::1]", "IPv6")]
    [InlineData("", "empty")]
    public void RejectsMalformedValues(string text, string expectedFragment)
    {
        Assert.False(UpdateProxy.TryParse(text, "http", out _, out var error));
        Assert.NotNull(error);
        Assert.Contains(expectedFragment, error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsAnUnknownScheme()
    {
        Assert.False(UpdateProxy.TryParse("127.0.0.1:7890", "ftp", out _, out var error));
        Assert.Contains("scheme", error);
    }

    [Fact]
    public void BuildsAWebProxyWithCredentialsOffTheUrl()
    {
        UpdateProxy.TryParse("alice:s3cret@proxy.example.com:3128", "http", out var proxy, out _);

        var webProxy = proxy!.ToWebProxy();

        Assert.Equal(new Uri("http://proxy.example.com:3128"), webProxy.Address);
        var credential = Assert.IsType<System.Net.NetworkCredential>(webProxy.Credentials);
        Assert.Equal("alice", credential.UserName);
        Assert.Equal("s3cret", credential.Password);
    }

    [Fact]
    public void AProxyWithoutCredentialsHasNoCredentialObject()
    {
        UpdateProxy.TryParse("127.0.0.1:7890", "socks5", out var proxy, out _);

        var webProxy = proxy!.ToWebProxy();

        Assert.Equal(new Uri("socks5://127.0.0.1:7890"), webProxy.Address);
        Assert.Null(webProxy.Credentials);
    }
}
