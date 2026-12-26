using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class ProxyDisplayTests
{
    [Theory]
    [InlineData("  value  ", "value")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("null", "")]
    [InlineData("undefined", "")]
    [InlineData("None", "")]
    [InlineData("http://x:1", "http://x:1")]
    public void NormalizesPlaceholdersToEmpty(string input, string expected)
    {
        Assert.Equal(expected, ProxyDisplay.NormalizeValue(input));
    }

    [Fact]
    public void MasksUserAndPassword()
    {
        Assert.Equal(
            "http://****:****@127.0.0.1:7890",
            ProxyDisplay.RedactProxyUrl("http://ada:secret@127.0.0.1:7890"));
    }

    [Fact]
    public void MasksAUsernameOnItsOwn()
    {
        Assert.Equal("http://****@127.0.0.1:7890", ProxyDisplay.RedactProxyUrl("http://ada@127.0.0.1:7890"));
    }

    [Fact]
    public void LeavesACredentialFreeUrlUntouched()
    {
        Assert.Equal("http://127.0.0.1:7890", ProxyDisplay.RedactProxyUrl("http://127.0.0.1:7890"));
        Assert.Equal("socks5://127.0.0.1:7891", ProxyDisplay.RedactProxyUrl("socks5://127.0.0.1:7891"));
    }

    [Fact]
    public void MasksTheLastAtSignSoAPasswordContainingOneIsFullyHidden()
    {
        Assert.Equal(
            "http://****:****@127.0.0.1:7890",
            ProxyDisplay.RedactProxyUrl("http://ada:p@ss@127.0.0.1:7890"));
    }

    [Fact]
    public void HandlesEmptyAndSchemeLessValues()
    {
        Assert.Equal("", ProxyDisplay.RedactProxyUrl(""));
        Assert.Equal("host:8080", ProxyDisplay.RedactProxyUrl("host:8080"));
    }

    [Fact]
    public void RedactStateAlsoNormalizes()
    {
        var redacted = ProxyDisplay.RedactState(new ProxyState
        {
            HttpProxy = "http://ada:secret@127.0.0.1:7890",
            HttpsProxy = "None",
            NoProxy = "  localhost  ",
        });

        Assert.Equal("http://****:****@127.0.0.1:7890", redacted.HttpProxy);
        Assert.Equal("", redacted.HttpsProxy);
        Assert.Equal("localhost", redacted.NoProxy);
    }

    [Fact]
    public void DescribeMasksCredentialsAndJoinsTheSetFields()
    {
        var description = ProxyDisplay.Describe(new ProxyState
        {
            HttpProxy = "http://ada:secret@127.0.0.1:7890",
            Socks5Proxy = "socks5://127.0.0.1:7891",
            NoProxy = "localhost",
        });

        // The socks5 part carries the ALL_PROXY spelling it is written as, so a
        // stray all_proxy in a shell can be traced back to the profile field.
        Assert.Equal(
            "http=http://****:****@127.0.0.1:7890 | socks5(ALL_PROXY)=socks5://127.0.0.1:7891 | no_proxy=localhost",
            description);
        Assert.DoesNotContain("secret", description, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeReportsAnEmptyState()
    {
        Assert.Equal("Not set", ProxyDisplay.Describe(ProxyState.Empty));
        Assert.Equal("Not set", ProxyDisplay.Describe(new ProxyState { HttpProxy = "None" }));
    }
}
