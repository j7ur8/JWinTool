using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class LineFormatsTests
{
    [Fact]
    public void ReadsGoEnvKeys()
    {
        var content = """
            GOPROXY=https://proxy.golang.org,direct
            HTTP_PROXY=http://127.0.0.1:7890
            """;

        Assert.Equal("http://127.0.0.1:7890", LineFormats.ReadGoEnvKey(content, "HTTP_PROXY"));
        Assert.Equal("https://proxy.golang.org,direct", LineFormats.ReadGoEnvKey(content, "GOPROXY"));
    }

    [Fact]
    public void TheLastGoEnvAssignmentWins()
    {
        var content = """
            HTTP_PROXY=http://old:1
            HTTP_PROXY=http://new:2
            """;

        Assert.Equal("http://new:2", LineFormats.ReadGoEnvKey(content, "HTTP_PROXY"));
    }

    [Fact]
    public void UpsertingGoEnvKeysDropsEmptyOnesEntirely()
    {
        var next = LineFormats.UpsertGoEnvKeys(
            "GOPROXY=https://proxy.golang.org,direct\n",
            [("HTTP_PROXY", "http://127.0.0.1:7890"), ("NO_PROXY", "")]);

        Assert.Contains("GOPROXY=https://proxy.golang.org,direct", next, StringComparison.Ordinal);
        Assert.Contains("HTTP_PROXY=http://127.0.0.1:7890", next, StringComparison.Ordinal);
        // Removed, not written as an empty assignment.
        Assert.DoesNotContain("NO_PROXY", next, StringComparison.Ordinal);
    }

    [Fact]
    public void PreservesUnmanagedLinesInGoEnv()
    {
        var next = LineFormats.UpsertGoEnvKeys(
            "# my notes\nGOPRIVATE=example.com\n",
            [("HTTP_PROXY", "http://127.0.0.1:7890")]);

        Assert.Contains("# my notes", next, StringComparison.Ordinal);
        Assert.Contains("GOPRIVATE=example.com", next, StringComparison.Ordinal);
    }

    [Fact]
    public void QuotesGoEnvValuesThatContainSpaces()
    {
        var next = LineFormats.UpsertGoEnvKeys("", [("NO_PROXY", "localhost, 127.0.0.1")]);
        Assert.Equal("NO_PROXY=\"localhost, 127.0.0.1\"\n", next);
    }

    [Fact]
    public void ClearsGoEnvKeysToAnEmptyFile()
    {
        var next = LineFormats.UpsertGoEnvKeys(
            "HTTP_PROXY=http://127.0.0.1:7890\n",
            [("HTTP_PROXY", "")]);

        Assert.Equal("", next);
    }

    [Fact]
    public void ReadsYarnRcKeys()
    {
        var content = """
            proxy "http://127.0.0.1:7890"
            https-proxy "http://127.0.0.1:7890"
            """;

        Assert.Equal("http://127.0.0.1:7890", LineFormats.ReadYarnRcKey(content, "proxy"));
        Assert.Equal("http://127.0.0.1:7890", LineFormats.ReadYarnRcKey(content, "https-proxy"));
    }

    [Fact]
    public void WritesYarnRcInTheSpaceSeparatedForm()
    {
        var next = LineFormats.UpsertYarnRcKeys("", [("proxy", "http://127.0.0.1:7890")]);
        Assert.Equal("proxy \"http://127.0.0.1:7890\"\n", next);
    }

    [Fact]
    public void YarnRcDoesNotMistakeASpaceSeparatedKeyForAKeyValuePair()
    {
        // `yarn-offline-mirror "./cache"` has no `=`; only a space-separated
        // `key value` line counts.
        var content = "yarn-offline-mirror \"./npm-packages-offline-cache\"\n";
        Assert.Equal("", LineFormats.ReadGoEnvKey(content, "proxy"));
        Assert.Equal(
            "./npm-packages-offline-cache",
            LineFormats.ReadYarnRcKey(content, "yarn-offline-mirror"));
    }

    [Fact]
    public void NormalizesCrlfLineEndings()
    {
        var next = LineFormats.UpsertGoEnvKeys(
            "GOPRIVATE=example.com\r\n",
            [("HTTP_PROXY", "http://127.0.0.1:7890")]);

        Assert.DoesNotContain("\r", next, StringComparison.Ordinal);
    }
}
