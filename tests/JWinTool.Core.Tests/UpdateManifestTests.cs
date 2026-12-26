using JWinTool.Core.Updates;

namespace JWinTool.Core.Tests;

public class UpdateManifestTests
{
    private const string Repository = "j7ur8/JWinTool";

    private const string Sha = "992adb97a35f29f6e9f68bb2d2d872a6a2bfb687f966a3eb45845df121d3781c";

    private static string Manifest(
        string version = "1.0.1",
        string url = "https://github.com/j7ur8/JWinTool/releases/download/v1.0.1/JWinTool-setup-1.0.1.exe",
        string sha = Sha,
        string extra = "") =>
        $$"""
        {
          "version": "{{version}}",
          "pub_date": "2026-12-26T12:00:00Z",
          "notes": "Bug fixes and improvements.",
          "platforms": {
            "windows-x86_64": {
              "url": "{{url}}",
              "sha256": "{{sha}}",
              "size": 123456789
            }
          }{{extra}}
        }
        """;

    [Fact]
    public void ParsesTheManifestARelaseePublishes()
    {
        Assert.True(UpdateManifest.TryParse(Manifest(), Repository, out var manifest, out var error));

        Assert.Null(error);
        Assert.NotNull(manifest);
        Assert.Equal("1.0.1", manifest.Version.ToString());
        Assert.Equal("Bug fixes and improvements.", manifest.Notes);
        Assert.Equal(Sha, manifest.WindowsPlatform.Sha256);
        Assert.Equal("https://github.com/j7ur8/JWinTool/releases/download/v1.0.1/JWinTool-setup-1.0.1.exe", manifest.WindowsPlatform.Url);
        Assert.Equal(123456789, manifest.WindowsPlatform.Size);
    }

    [Fact]
    public void SizeAndNotesAreOptional()
    {
        var json = """
            {"version":"1.0.1","platforms":{"windows-x86_64":{
              "url":"https://github.com/j7ur8/JWinTool/releases/download/v1.0.1/JWinTool-setup-1.0.1.exe",
              "sha256":"992adb97a35f29f6e9f68bb2d2d872a6a2bfb687f966a3eb45845df121d3781c"}}}
            """;

        Assert.True(UpdateManifest.TryParse(json, Repository, out var manifest, out _));
        Assert.Null(manifest!.WindowsPlatform.Size);
        Assert.Equal("", manifest.Notes);
        Assert.Null(manifest.PublishedAt);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"platforms":{"windows-x86_64":{}}}""")]
    [InlineData("""{"version":"v1.0.1","platforms":{"windows-x86_64":{}}}""")]
    [InlineData("""{"version":"1.0.1"}""")]
    [InlineData("""{"version":"1.0.1","platforms":{"darwin-aarch64":{}}}""")]
    public void RejectsMalformedManifests(string json)
    {
        Assert.False(UpdateManifest.TryParse(json, Repository, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void RejectsAMissingSha256()
    {
        var json = Manifest(sha: "");

        Assert.False(UpdateManifest.TryParse(json, Repository, out _, out var error));
        Assert.Contains("sha256", error);
    }

    [Fact]
    public void RejectsASha256ThatIsNotSixtyFourHexDigits()
    {
        Assert.False(UpdateManifest.TryParse(Manifest(sha: "abc"), Repository, out _, out _));
        Assert.False(UpdateManifest.TryParse(Manifest(sha: new string('z', 64)), Repository, out _, out _));
    }

    [Theory]
    [InlineData("http://github.com/j7ur8/JWinTool/releases/download/v1.0.1/JWinTool-setup-1.0.1.exe")]
    [InlineData("https://evil.example/j7ur8/JWinTool/releases/download/v1.0.1/JWinTool-setup-1.0.1.exe")]
    [InlineData("https://github.com/other/repo/releases/download/v1.0.1/JWinTool-setup-1.0.1.exe")]
    [InlineData("https://github.com/j7ur8/JWinTool/releases/download/v1.0.1/other.exe")]
    [InlineData("https://github.com/j7ur8/JWinTool/releases/download/v1.0.1/JWinTool-setup-9.9.9.exe")]
    [InlineData("not a url")]
    public void RejectsAManifestThatPointsOutsideTheUpdateRepository(string url)
    {
        Assert.False(UpdateManifest.TryParse(Manifest(url: url), Repository, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void RejectsASizeThatIsNotPositive()
    {
        var json = Manifest().Replace("\"size\": 123456789", "\"size\": 0", StringComparison.Ordinal);

        Assert.False(UpdateManifest.TryParse(json, Repository, out _, out var error));
        Assert.Contains("size", error);
    }

    [Fact]
    public void NormalisesTheDigestToLowerCase()
    {
        Assert.True(UpdateManifest.TryParse(Manifest(sha: Sha.ToUpperInvariant()), Repository, out var manifest, out _));
        Assert.Equal(Sha, manifest!.WindowsPlatform.Sha256);
    }
}
