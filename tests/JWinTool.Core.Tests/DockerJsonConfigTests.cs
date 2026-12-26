using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class DockerJsonConfigTests
{
    [Fact]
    public void ReadsTheProxiesSection()
    {
        var content = """
            {
              "proxies": {
                "http-proxy": "http://127.0.0.1:7890",
                "https-proxy": "http://127.0.0.1:7890",
                "no-proxy": "localhost,127.0.0.1"
              }
            }
            """;

        var state = DockerJsonConfig.CurrentState(content);

        Assert.Equal("http://127.0.0.1:7890", state.HttpProxy);
        Assert.Equal("http://127.0.0.1:7890", state.HttpsProxy);
        Assert.Equal("localhost,127.0.0.1", state.NoProxy);
    }

    [Fact]
    public void WritesProxiesWithSortedKeysAndTwoSpaceIndent()
    {
        var next = DockerJsonConfig.Upsert("", new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.Equal(
            """
            {
              "proxies": {
                "http-proxy": "http://127.0.0.1:7890",
                "https-proxy": "http://127.0.0.1:7890"
              }
            }

            """.ReplaceLineEndings("\n"),
            next);
    }

    [Fact]
    public void KeepsUnrelatedKeysAndTheirTypes()
    {
        var content = """
            {
              "auths": { "ghcr.io": {} },
              "cpu": 4,
              "experimental": true,
              "proxies": { "http-proxy": "http://old:1" }
            }
            """;

        var next = DockerJsonConfig.Upsert(content, new ProxyState { HttpProxy = "http://new:2" });

        Assert.Contains("\"cpu\": 4", next, StringComparison.Ordinal);
        Assert.Contains("\"experimental\": true", next, StringComparison.Ordinal);
        Assert.Contains("\"ghcr.io\"", next, StringComparison.Ordinal);
        Assert.Contains("\"http-proxy\": \"http://new:2\"", next, StringComparison.Ordinal);
        Assert.DoesNotContain("http://old:1", next, StringComparison.Ordinal);
    }

    [Fact]
    public void DoesNotEscapeForwardSlashes()
    {
        var next = DockerJsonConfig.Upsert("", new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.DoesNotContain("\\/", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearingRemovesTheProxiesKey()
    {
        var content = """
            {
              "auths": {},
              "proxies": { "http-proxy": "http://old:1" }
            }
            """;

        var next = DockerJsonConfig.Upsert(content, ProxyState.Empty);

        Assert.DoesNotContain("proxies", next, StringComparison.Ordinal);
        Assert.Contains("\"auths\"", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearingAFreshDocumentProducesAnEmptyObject()
    {
        Assert.Equal("{}\n", DockerJsonConfig.Upsert("", ProxyState.Empty));
    }

    [Fact]
    public void MalformedJsonIsDiscardedAndRebuilt()
    {
        var next = DockerJsonConfig.Upsert("{ not json", new ProxyState { HttpProxy = "http://new:2" });

        Assert.Contains("\"http-proxy\": \"http://new:2\"", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpectedStateRoundTripsItsOwnWriter()
    {
        var state = new ProxyState
        {
            HttpProxy = "http://127.0.0.1:7890",
            NoProxy = "localhost,127.0.0.1",
        };

        var expected = DockerJsonConfig.ExpectedState(state);

        Assert.Equal(state.HttpProxy, expected.HttpProxy);
        Assert.Equal(state.HttpProxy, expected.HttpsProxy);
        Assert.Equal(state.NoProxy, expected.NoProxy);
    }

    [Fact]
    public void NonObjectJsonIsTreatedAsAnEmptyDocument()
    {
        var next = DockerJsonConfig.Upsert("[1, 2, 3]", new ProxyState { HttpProxy = "http://new:2" });

        Assert.Contains("\"http-proxy\"", next, StringComparison.Ordinal);
        Assert.DoesNotContain("[1, 2, 3]", next, StringComparison.Ordinal);
    }
}
