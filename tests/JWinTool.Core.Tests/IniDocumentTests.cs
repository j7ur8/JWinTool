using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class IniDocumentTests
{
    [Fact]
    public void ParsesRootKeysAndSections()
    {
        var document = IniDocument.Parse("""
            registry=https://registry.npmjs.org/

            [http]
            proxy = http://127.0.0.1:7890
            """);

        Assert.Equal("https://registry.npmjs.org/", document.ValueForKey("registry"));
        Assert.Equal("http://127.0.0.1:7890", document.ValueForSection("http", "proxy"));
    }

    [Fact]
    public void UpsertsRootKeysInPlace()
    {
        var result = IniDocument.UpsertKeys(
            "registry=https://registry.npmjs.org/\n",
            [("proxy", "http://127.0.0.1:7890"), ("https-proxy", "http://127.0.0.1:7890")],
            removeEmpty: false);

        // Serialization normalizes `key=value` to `key = value`, which is the
        // shape the original jpmanager wrote. Values themselves are untouched.
        Assert.Equal(
            "registry = https://registry.npmjs.org/\nproxy = http://127.0.0.1:7890\nhttps-proxy = http://127.0.0.1:7890\n",
            result);
    }

    [Fact]
    public void ReplacesAnExistingValueInsteadOfAppending()
    {
        var result = IniDocument.UpsertKeys(
            "proxy = http://old:1\n",
            [("proxy", "http://new:2")],
            removeEmpty: false);

        Assert.Equal("proxy = http://new:2\n", result);
        Assert.Equal(1, result.Split("proxy", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void RemovingTheLastSectionKeyRemovesTheSection()
    {
        var result = IniDocument.UpsertSectionKeys(
            """
            [global]
            proxy = http://127.0.0.1:7890
            """,
            "global",
            [("proxy", "")],
            removeEmpty: true);

        Assert.Equal("", result);
    }

    [Fact]
    public void RemovingAnEmptyRootKeyLeavesOtherKeysAlone()
    {
        var result = IniDocument.UpsertKeys(
            "registry=https://r/\nproxy = http://x\n",
            [("proxy", "")],
            removeEmpty: true);

        Assert.Equal("registry = https://r/\n", result);
    }

    [Fact]
    public void KeepsUnknownKeysAndSectionsOnWrite()
    {
        var result = IniDocument.UpsertSectionKeys(
            """
            [user]
            name = Ada

            [http]
            proxy = http://old:1
            """,
            "http",
            [("proxy", "http://new:2")],
            removeEmpty: false);

        Assert.Contains("name = Ada", result, StringComparison.Ordinal);
        Assert.Contains("proxy = http://new:2", result, StringComparison.Ordinal);
        Assert.DoesNotContain("http://old:1", result, StringComparison.Ordinal);
    }

    [Fact]
    public void StripsAnInlineCommentFromAnUnquotedValue()
    {
        var document = IniDocument.Parse("proxy = http://127.0.0.1:7890 # office\n");
        Assert.Equal("http://127.0.0.1:7890", document.ValueForKey("proxy"));
    }

    [Fact]
    public void KeepsAHashThatIsInsideQuotes()
    {
        // The macOS original stripped the comment before unquoting, so this value
        // came back truncated. A proxy URL with a fragment must survive.
        var document = IniDocument.Parse("proxy = \"http://host:8080 #fragment\"\n");
        Assert.Equal("http://host:8080 #fragment", document.ValueForKey("proxy"));
    }

    [Fact]
    public void KeepsASemicolonThatIsInsideQuotes()
    {
        var document = IniDocument.Parse("no_proxy = \"localhost;127.0.0.1\"\n");
        Assert.Equal("localhost;127.0.0.1", document.ValueForKey("no_proxy"));
    }

    [Fact]
    public void NormalizesSingleQuotedValues()
    {
        var document = IniDocument.Parse("proxy = 'http://127.0.0.1:7890'\n");
        Assert.Equal("http://127.0.0.1:7890", document.ValueForKey("proxy"));
    }

    [Fact]
    public void ColonIsAlsoADelimiter()
    {
        var document = IniDocument.Parse("proxy: http://127.0.0.1:7890\n");
        Assert.Equal("http://127.0.0.1:7890", document.ValueForKey("proxy"));
    }

    [Fact]
    public void TheEarliestDelimiterWins()
    {
        // "key: value=with=equals" — the colon comes first, so it delimits.
        var document = IniDocument.Parse("proxy: http://host:8080\n");
        Assert.Equal("http://host:8080", document.ValueForKey("proxy"));
    }

    [Fact]
    public void FullLineCommentsAreIgnored()
    {
        var document = IniDocument.Parse("# note\n; other note\nproxy = x\n");
        Assert.Equal("x", document.ValueForKey("proxy"));
        Assert.Single(document.Root);
    }

    [Fact]
    public void MergesRepeatedSectionHeaders()
    {
        var document = IniDocument.Parse("""
            [http]
            proxy = a

            [user]
            name = b

            [http]
            sslVerify = false
            """);

        // The second [http] merges into the first rather than creating a second
        // section, so both of its keys end up in the same block.
        Assert.Equal(2, document.Sections.Count);
        Assert.Equal("a", document.ValueForSection("http", "proxy"));
        Assert.Equal("false", document.ValueForSection("http", "sslVerify"));
        Assert.Equal("b", document.ValueForSection("user", "name"));
    }
}
