using JWinTool.Core.Updates;

namespace JWinTool.Core.Tests;

public class UpdateVersionTests
{
    [Theory]
    [InlineData("1.0.0", 1, 0, 0)]
    [InlineData("1.10.0", 1, 10, 0)]
    [InlineData("0.0.1", 0, 0, 1)]
    [InlineData("10.20.30", 10, 20, 30)]
    public void ParsesPlainThreePartVersions(string text, int major, int minor, int patch)
    {
        Assert.True(UpdateVersion.TryParse(text, out var version));
        Assert.Equal(new UpdateVersion(major, minor, patch), version);
        Assert.Equal(text, version.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("1.0.0.0")]
    [InlineData("v1.0.0")]
    [InlineData("1.0.x")]
    [InlineData("1.0.0-rc.1")]
    [InlineData("1..0")]
    [InlineData(".1.0")]
    [InlineData("1.0.")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.0.00")]
    [InlineData(" 1.0.0")]
    [InlineData("1.0.0 ")]
    [InlineData("1.0.0+abc")]
    [InlineData("99999999999.0.0")]
    public void RejectsAnythingButThreePlainNumbers(string text)
    {
        Assert.False(UpdateVersion.TryParse(text, out _));
    }

    [Fact]
    public void ComparesEachPartNumerically()
    {
        UpdateVersion.TryParse("1.10.0", out var newer);
        UpdateVersion.TryParse("1.9.0", out var older);

        Assert.True(newer > older);
        Assert.True(older < newer);
        Assert.Equal(0, newer.CompareTo(older with { Minor = 10 }));
        Assert.True(newer >= older);
    }

    [Fact]
    public void AnOlderVersionIsNotAnUpdate()
    {
        UpdateVersion.TryParse("1.0.0", out var current);
        UpdateVersion.TryParse("0.9.9", out var remote);

        Assert.False(remote > current);
    }

    [Theory]
    [InlineData("1.0.0+ac66d98", "1.0.0")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData(null, "")]
    [InlineData("", "")]
    public void ReadsTheVersionOutOfAnInformationalVersion(string? informational, string expected)
    {
        Assert.Equal(expected, UpdateVersion.ReadCurrent(informational));
    }
}
