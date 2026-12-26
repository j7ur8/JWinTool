using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class CondaConfigTests
{
    [Fact]
    public void ReadsTheProxyServersSection()
    {
        var content = """
            channels:
              - conda-forge
            proxy_servers:
              http: http://127.0.0.1:7890
              https: http://127.0.0.1:7890
              socks5: socks5://127.0.0.1:7891
            """;

        var state = CondaConfig.CurrentState(content);

        Assert.Equal("http://127.0.0.1:7890", state.HttpProxy);
        Assert.Equal("http://127.0.0.1:7890", state.HttpsProxy);
        Assert.Equal("socks5://127.0.0.1:7891", state.Socks5Proxy);
    }

    [Fact]
    public void ReadsATabIndentedSection()
    {
        // Indentation measured in spaces alone made this section read as empty.
        var content = "proxy_servers:\n\thttp: http://127.0.0.1:7890\n";
        Assert.Equal("http://127.0.0.1:7890", CondaConfig.CurrentState(content).HttpProxy);
    }

    [Fact]
    public void ReadsQuotedValuesAndStripsComments()
    {
        var content = """
            proxy_servers:
              http: "http://127.0.0.1:7890"  # office
            """;

        Assert.Equal("http://127.0.0.1:7890", CondaConfig.CurrentState(content).HttpProxy);
    }

    [Fact]
    public void WritesACanonicalSectionAtTheEnd()
    {
        var next = CondaConfig.Upsert("", new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.Equal(
            "proxy_servers:\n  http: \"http://127.0.0.1:7890\"\n  https: \"http://127.0.0.1:7890\"\n",
            next);
    }

    [Fact]
    public void PreservesUnrelatedKeysAndReplacesTheSection()
    {
        var content = """
            channels:
              - conda-forge
            proxy_servers:
              http: http://old:1
            ssl_verify: true
            """;

        var next = CondaConfig.Upsert(content, new ProxyState { HttpProxy = "http://new:2" });

        Assert.Contains("channels:", next, StringComparison.Ordinal);
        Assert.Contains("ssl_verify: true", next, StringComparison.Ordinal);
        Assert.Contains("http: \"http://new:2\"", next, StringComparison.Ordinal);
        Assert.DoesNotContain("http://old:1", next, StringComparison.Ordinal);

        // Exactly one proxy_servers header survives.
        Assert.Equal(1, next.Split("proxy_servers:", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void ClearingRemovesTheSectionEntirely()
    {
        var content = "channels:\n  - conda-forge\nproxy_servers:\n  http: http://old:1\n";
        var next = CondaConfig.Upsert(content, ProxyState.Empty);

        Assert.Equal("channels:\n  - conda-forge\n", next);
    }

    [Fact]
    public void ClearingAnEmptyDocumentProducesNothing()
    {
        Assert.Equal("", CondaConfig.Upsert("", ProxyState.Empty));
    }

    [Fact]
    public void ExpectedStateRoundTripsItsOwnWriter()
    {
        var state = new ProxyState
        {
            HttpProxy = "http://127.0.0.1:7890",
            HttpsProxy = "http://127.0.0.1:7890",
            Socks5Proxy = "socks5://127.0.0.1:7891",
        };

        var expected = CondaConfig.ExpectedState(state);

        Assert.Equal(state.HttpProxy, expected.HttpProxy);
        Assert.Equal(state.HttpsProxy, expected.HttpsProxy);
        Assert.Equal(state.Socks5Proxy, expected.Socks5Proxy);
    }

    [Fact]
    public void ExpectedStateFillsMissingProtocolsFromThePickedUrl()
    {
        // conda needs an http AND an https entry, so a profile carrying only one
        // URL is projected onto both.
        var expected = CondaConfig.ExpectedState(new ProxyState { HttpsProxy = "http://only:1" });

        Assert.Equal("http://only:1", expected.HttpProxy);
        Assert.Equal("http://only:1", expected.HttpsProxy);
    }

    [Fact]
    public void IgnoresACommentedOutSectionHeader()
    {
        var content = "# proxy_servers:\n#   http: http://old:1\n";
        var state = CondaConfig.CurrentState(content);

        Assert.Equal("", state.HttpProxy);
    }
}
