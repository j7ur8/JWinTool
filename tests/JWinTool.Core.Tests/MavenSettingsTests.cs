using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class MavenSettingsTests
{
    [Fact]
    public void WritesTheManagedNodeIntoAFreshDocument()
    {
        var next = MavenSettings.Upsert("", new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.Equal(
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <settings>
              <proxies>
                <proxy>
                  <id>jpmanager</id>
                  <active>true</active>
                  <protocol>http</protocol>
                  <host>127.0.0.1</host>
                  <port>7890</port>
                  <nonProxyHosts/>
                </proxy>
              </proxies>
            </settings>

            """.ReplaceLineEndings("\n"),
            next);
    }

    [Fact]
    public void ReadsBackWhatItWrote()
    {
        var state = new ProxyState { HttpProxy = "http://127.0.0.1:7890" };
        var roundTripped = MavenSettings.CurrentState(MavenSettings.Upsert("", state));

        Assert.Equal("http://127.0.0.1:7890", roundTripped.HttpProxy);
        Assert.Equal("", roundTripped.HttpsProxy);
    }

    [Fact]
    public void KeepsUnrelatedElementsAndComments()
    {
        var content = """
            <settings>
              <!-- keep me -->
              <mirrors>
                <mirror>
                  <id>central</id>
                </mirror>
              </mirrors>
            </settings>
            """;

        var next = MavenSettings.Upsert(content, new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.Contains("<!--keepme-->", next.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("<id>central</id>", next, StringComparison.Ordinal);
        Assert.Contains("<id>jpmanager</id>", next, StringComparison.Ordinal);
    }

    [Fact]
    public void KeepsAUsersOwnProxyNodeAlongsideTheManagedOne()
    {
        var content = """
            <settings>
              <proxies>
                <proxy>
                  <id>corp</id>
                  <active>true</active>
                </proxy>
              </proxies>
            </settings>
            """;

        var next = MavenSettings.Upsert(content, new ProxyState { HttpProxy = "http://127.0.0.1:7890" });

        Assert.Contains("<id>corp</id>", next, StringComparison.Ordinal);
        Assert.Contains("<id>jpmanager</id>", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ReplacesAPreviousManagedNodeInsteadOfAccumulating()
    {
        var first = MavenSettings.Upsert("", new ProxyState { HttpProxy = "http://old:1" });
        var second = MavenSettings.Upsert(first, new ProxyState { HttpProxy = "http://new:2" });

        Assert.Contains("<host>new</host>", second, StringComparison.Ordinal);
        Assert.DoesNotContain("http://old:1", second, StringComparison.Ordinal);
        Assert.Equal(1, second.Split("<id>jpmanager</id>", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void WritesCredentialsWhenTheProxyUrlCarriesThem()
    {
        var next = MavenSettings.Upsert("", new ProxyState { HttpProxy = "http://ada:secret@127.0.0.1:7890" });

        Assert.Contains("<username>ada</username>", next, StringComparison.Ordinal);
        Assert.Contains("<password>secret</password>", next, StringComparison.Ordinal);
    }

    [Fact]
    public void FallsBackToAUsersOwnProxyNodeWhenNothingIsManaged()
    {
        // Parity with the original: a hand-written proxy is reported as the
        // current state until this tool writes its own node.
        var content = """
            <settings>
              <proxies>
                <proxy>
                  <id>legacy</id>
                  <protocol>http</protocol>
                  <host>10.0.0.1</host>
                  <port>8080</port>
                </proxy>
              </proxies>
            </settings>
            """;

        Assert.Equal("http://10.0.0.1:8080", MavenSettings.CurrentState(content).HttpProxy);
    }

    [Fact]
    public void PrefersTheManagedNodeOverAnotherActiveOne()
    {
        var content = """
            <settings>
              <proxies>
                <proxy>
                  <id>other</id>
                  <protocol>http</protocol>
                  <host>10.0.0.1</host>
                  <port>8080</port>
                </proxy>
                <proxy>
                  <id>jpmanager</id>
                  <protocol>http</protocol>
                  <host>127.0.0.1</host>
                  <port>7890</port>
                </proxy>
              </proxies>
            </settings>
            """;

        Assert.Equal("http://127.0.0.1:7890", MavenSettings.CurrentState(content).HttpProxy);
    }

    [Fact]
    public void ClearingRemovesTheManagedNodeAndTheEmptyContainer()
    {
        var content = MavenSettings.Upsert("", new ProxyState { HttpProxy = "http://127.0.0.1:7890" });
        var next = MavenSettings.Clear(content);

        Assert.DoesNotContain("<proxies>", next, StringComparison.Ordinal);
        Assert.Contains("<settings", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearingKeepsTheContainerWhenTheUserHasTheirOwnProxy()
    {
        var content = """
            <settings>
              <proxies>
                <proxy>
                  <id>corp</id>
                </proxy>
                <proxy>
                  <id>jpmanager</id>
                </proxy>
              </proxies>
            </settings>
            """;

        var next = MavenSettings.Clear(content);

        Assert.Contains("<id>corp</id>", next, StringComparison.Ordinal);
        Assert.DoesNotContain("jpmanager", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearingEmptyContentProducesNothing()
    {
        Assert.Equal("", MavenSettings.Clear(""));
    }

    [Fact]
    public void RefusesToOverwriteMalformedXml()
    {
        // The macOS original rebuilt the document from scratch here, which deleted
        // every unrelated element of a settings.xml that merely had a typo.
        var error = Assert.Throws<ProxyEngineException>(
            () => MavenSettings.Upsert("<settings><proxies>", new ProxyState { HttpProxy = "http://x:1" }));

        Assert.Contains("not valid XML", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearingMalformedXmlDegradesToAnEmptySettingsDocument()
    {
        var next = MavenSettings.Clear("<settings><proxies>");
        Assert.Contains("<settings", next, StringComparison.Ordinal);
    }

    [Fact]
    public void DoesNotProcessExternalEntities()
    {
        var hostile = """
            <?xml version="1.0"?>
            <!DOCTYPE settings [<!ENTITY xxe SYSTEM "file:///c:/windows/win.ini">]>
            <settings><proxies><proxy><id>&xxe;</id></proxy></proxies></settings>
            """;

        // DTD processing is prohibited, so this is not valid XML and is refused
        // rather than read.
        Assert.Throws<ProxyEngineException>(
            () => MavenSettings.Upsert(hostile, new ProxyState { HttpProxy = "http://x:1" }));
    }

    [Fact]
    public void TranslatesNoProxyBetweenCommaAndPipeSeparators()
    {
        Assert.Equal("localhost|127.0.0.1", MavenSettings.FormatNoProxyHosts("localhost, 127.0.0.1"));
        Assert.Equal("localhost,127.0.0.1", MavenSettings.ParseNoProxyHosts("localhost|127.0.0.1"));
    }

    [Fact]
    public void ExpectedStateMatchesWhatAnApplyProduces()
    {
        var state = new ProxyState { HttpProxy = "http://127.0.0.1:7890", NoProxy = "localhost" };
        var expected = MavenSettings.ExpectedState(state);

        Assert.Equal(state.HttpProxy, expected.HttpProxy);
        Assert.Equal("localhost", expected.NoProxy);
    }
}
