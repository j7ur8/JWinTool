using JWinTool.Core.Proxy;

using static JWinTool.Core.Proxy.MiniYaml;

namespace JWinTool.Core.Tests;

public class MiniYamlTests
{
    [Fact]
    public void ParsesNestedMappingsAndScalars()
    {
        var value = Parse("""
            version: 1
            target:
              name: npm
              path: ~/.npmrc
            """);

        Assert.Equal("1", value.String("version"));
        var target = value["target"];
        Assert.NotNull(target);
        Assert.Equal("npm", target.String("name"));
        Assert.Equal("~/.npmrc", target.String("path"));
    }

    [Fact]
    public void ParsesSequenceOfMappings()
    {
        var value = Parse("""
            write:
              - section: http
                key: proxy
                value: http_proxy
              - section: https
                key: proxy
                value: https_or_http
            """);

        var items = value["write"]?.SequenceValue;
        Assert.NotNull(items);
        Assert.Equal(2, items.Count);
        Assert.Equal("http", items[0].String("section"));
        Assert.Equal("https_or_http", items[1].String("value"));
    }

    [Fact]
    public void ParsesSequenceOfScalars()
    {
        var value = Parse("""
            aliases:
              - brew
              - gem
            """);

        Assert.Equal(["brew", "gem"], value.StringArray("aliases"));
    }

    [Fact]
    public void SkipsCommentsAndBlankLines()
    {
        var value = Parse("""
            # a leading comment

            name: npm  # trailing note
            """);

        Assert.Equal("npm", value.String("name"));
    }

    [Fact]
    public void KeepsAHashInsideQuotes()
    {
        var value = Parse("""
            proxy: "http://host:8080 #fragment"
            """);

        Assert.Equal("http://host:8080 #fragment", value.String("proxy"));
    }

    [Fact]
    public void UnquotesSingleAndDoubleQuotedScalars()
    {
        var value = Parse("""
            a: 'it''s here'
            b: "line\nbreak"
            """);

        Assert.Equal("it's here", value.String("a"));
        Assert.Equal("line\nbreak", value.String("b"));
    }

    [Fact]
    public void EmptyContentIsAnEmptyMapping()
    {
        var value = Parse("");
        Assert.NotNull(value.MappingValue);
        Assert.Empty(value.MappingValue!);
        Assert.Null(value.String("anything"));
    }

    [Fact]
    public void RejectsInconsistentIndentation()
    {
        // A second top-level key indented deeper than the first cannot belong to
        // any block.
        var error = Assert.Throws<ParseException>(() => Parse("""
            a: 1
              b: 2
            """));
        Assert.Equal(2, error.Line);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("plain", false)]
    // A plain scalar may contain spaces and embedded quotes; only a *leading*
    // indicator character forces quoting.
    [InlineData("with space", false)]
    [InlineData("a: b", true)]
    [InlineData("on", true)]
    [InlineData("true", true)]
    [InlineData("#x", true)]
    [InlineData("8080", true)]
    [InlineData("with # hash", true)]
    [InlineData("\"quoted\"", true)]
    [InlineData(" leading", true)]
    public void QuotesScalarsOnlyWhenNecessary(string scalar, bool expectQuoting)
    {
        var result = QuoteScalarIfNeeded(scalar);
        Assert.Equal(expectQuoting, result.StartsWith('"'));
    }

    [Fact]
    public void QuotesAndEscapesALeadingQuote()
    {
        Assert.Equal("\"\\\"quoted\\\"\"", QuoteScalarIfNeeded("\"quoted\""));
    }

    [Fact]
    public void RoundTripsThroughEmit()
    {
        var document = Parse("""
            profile:
              name: office
              http_proxy: "http://127.0.0.1:7890"
              no_proxy: ""
            """);

        var emitted = Emit(document);
        var reparsed = Parse(emitted);

        Assert.Equal(document["profile"]!.String("name"), reparsed["profile"]!.String("name"));
        Assert.Equal(document["profile"]!.String("http_proxy"), reparsed["profile"]!.String("http_proxy"));
        Assert.Equal("", reparsed["profile"]!.String("no_proxy"));
    }

    [Fact]
    public void MappingAccessorsReturnNullForTheWrongKind()
    {
        var value = Parse("name: npm");

        Assert.Equal("npm", value.String("name"));
        Assert.Null(value.Array("name"));
        Assert.Null(value["name"]!.MappingValue);
    }
}
