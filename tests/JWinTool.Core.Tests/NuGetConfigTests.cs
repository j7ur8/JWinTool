using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class NuGetConfigTests
{
    [Fact]
    public void WritesHttpProxyIntoAFreshConfiguration()
    {
        var next = NuGetConfig.Upsert("", new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.Equal(
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <configuration>
              <config>
                <add key="http_proxy" value="http://127.0.0.1:7890"/>
              </config>
            </configuration>

            """.ReplaceLineEndings("\n"),
            next);
    }

    [Fact]
    public void AlsoWritesNoProxyWhenTheProfileHasOne()
    {
        var next = NuGetConfig.Upsert("", new ProxyState
        {
            HttpProxy = "http://127.0.0.1:7890",
            NoProxy = "localhost,127.0.0.1",
        });

        Assert.Contains("key=\"no_proxy\" value=\"localhost,127.0.0.1\"", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsBackAsASingleUrlState()
    {
        // NuGet has one proxy setting that covers HTTPS too, so the read-back
        // projects it onto both http and https.
        var next = NuGetConfig.Upsert("", new ProxyState { HttpProxy = "http://127.0.0.1:7890" });
        var state = NuGetConfig.CurrentState(next);

        Assert.Equal("http://127.0.0.1:7890", state.HttpProxy);
        Assert.Equal("http://127.0.0.1:7890", state.HttpsProxy);
    }

    [Fact]
    public void PrefersHttpsWhenChoosingWhichUrlToWrite()
    {
        var next = NuGetConfig.Upsert("", new ProxyState
        {
            HttpProxy = "http://plain:1",
            HttpsProxy = "http://secure:2",
        });

        Assert.Contains("value=\"http://secure:2\"", next, StringComparison.Ordinal);
    }

    [Fact]
    public void PreservesPackageSourcesAndOtherConfigEntries()
    {
        var content = """
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="D:\packages" />
              </config>
              <packageSources>
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            </configuration>
            """;

        var next = NuGetConfig.Upsert(content, new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.Contains("globalPackagesFolder", next, StringComparison.Ordinal);
        Assert.Contains("packageSources", next, StringComparison.Ordinal);
        Assert.Contains("api.nuget.org", next, StringComparison.Ordinal);
        Assert.Contains("http_proxy", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ReplacesAPreviousProxyEntryInsteadOfAppending()
    {
        var first = NuGetConfig.Upsert("", new ProxyState { HttpProxy = "http://old:1" });
        var second = NuGetConfig.Upsert(first, new ProxyState { HttpProxy = "http://new:2" });

        Assert.Contains("http://new:2", second, StringComparison.Ordinal);
        Assert.DoesNotContain("http://old:1", second, StringComparison.Ordinal);
        Assert.Equal(1, second.Split("http_proxy", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void ClearingRemovesTheManagedEntriesAndTheEmptyConfigElement()
    {
        var content = NuGetConfig.Upsert("", new ProxyState { HttpProxy = "http://127.0.0.1:7890" });
        var next = NuGetConfig.Clear(content);

        Assert.DoesNotContain("http_proxy", next, StringComparison.Ordinal);
        Assert.DoesNotContain("<config>", next, StringComparison.Ordinal);
        Assert.Contains("<configuration", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearingKeepsUnrelatedConfigEntries()
    {
        var content = """
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="D:\packages" />
                <add key="http_proxy" value="http://127.0.0.1:7890" />
              </config>
            </configuration>
            """;

        var next = NuGetConfig.Clear(content);

        Assert.Contains("globalPackagesFolder", next, StringComparison.Ordinal);
        Assert.DoesNotContain("http_proxy", next, StringComparison.Ordinal);
        Assert.Contains("<config>", next, StringComparison.Ordinal);
    }

    [Fact]
    public void RefusesToOverwriteMalformedXml()
    {
        var error = Assert.Throws<ProxyEngineException>(
            () => NuGetConfig.Upsert("<configuration", new ProxyState { HttpProxy = "http://x:1" }));

        Assert.Contains("not valid XML", error.Message, StringComparison.Ordinal);
    }
}
