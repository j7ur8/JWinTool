using JWinTool.Core.Cli;
using JWinTool.Core.Features;

namespace JWinTool.Core.Tests;

/// <summary>
/// How the <c>keys</c> probe reads a keyboard, tested against synthetic events so the
/// verdicts it prints can be trusted when the events are real.
/// </summary>
public class KeyProbeReportTests
{
    private static KeyboardHookEvent Key(
        int virtualKey,
        bool isKeyDown = true,
        int scanCode = 0,
        bool altDown = false,
        bool injected = false) =>
        new(virtualKey, isKeyDown, altDown, Extended: false, injected, scanCode);

    [Fact]
    public void AnEventIsPrintedWithEverythingNeededToIdentifyTheKey()
    {
        var line = KeyProbeReport.Describe(Key(0x49, scanCode: 0x17));

        Assert.Contains("down", line, StringComparison.Ordinal);
        Assert.Contains("vk=0x49", line, StringComparison.Ordinal);
        Assert.Contains("scan=0x17", line, StringComparison.Ordinal);
        Assert.Contains("I", line, StringComparison.Ordinal);
    }

    [Fact]
    public void AKeyThatProducesNothingIsCalledOutAsUnbindable()
    {
        // The answer the probe exists for: an Fn key the keyboard keeps to itself.
        var summary = KeyProbeReport.Summarise([]);

        Assert.Contains("No key events were seen at all", summary, StringComparison.Ordinal);
        Assert.Contains("handled inside the keyboard", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void AKeyPressedWithoutAReleaseIsCalledOut()
    {
        // What an Fn key that is passed through looks like: a press, and no release ever.
        var summary = KeyProbeReport.Summarise([Key(0xFF, scanCode: 0x63), Key(0xFF, scanCode: 0x63, isKeyDown: false)]);
        Assert.DoesNotContain("never released", summary, StringComparison.Ordinal);

        var oneSided = KeyProbeReport.Summarise(
        [
            Key(0x14, scanCode: 0x3A),
            Key(0x14, scanCode: 0x3A, isKeyDown: false),
            Key(0xFF, scanCode: 0x63),
        ]);

        Assert.Contains("Pressed but never released", oneSided, StringComparison.Ordinal);
        Assert.Contains("CapsLock", oneSided, StringComparison.Ordinal);
        Assert.Contains("0xFF", oneSided, StringComparison.Ordinal);
        Assert.Contains("3 events, 2 distinct keys", oneSided, StringComparison.Ordinal);
    }

    [Fact]
    public void KeysAreCountedByBothCodeAndScanCode()
    {
        // Two keys can share a virtual key code, which is exactly why the scan code is
        // printed: it is what separates them.
        var summary = KeyProbeReport.Summarise(
        [
            Key(0x4E, scanCode: 0x31),
            Key(0x4E, scanCode: 0x63),
        ]);

        Assert.Contains("2 events, 2 distinct keys", summary, StringComparison.Ordinal);
        Assert.Contains("scan=0x31", summary, StringComparison.Ordinal);
        Assert.Contains("scan=0x63", summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0x49, "I")]
    [InlineData(0x31, "1")]
    [InlineData(0x71, "F2")]
    [InlineData(0x14, "CapsLock")]
    [InlineData(0x5D, "Menu")]
    [InlineData(0x26, "Up")]
    [InlineData(0xA3, "RightCtrl")]
    [InlineData(0xFF, "unassigned")]
    [InlineData(0x1F, "vk 0x1F")]
    public void KeysAreNamedWhereANameHelps(int virtualKey, string expected)
    {
        Assert.Contains(expected, KeyProbeReport.Name(virtualKey), StringComparison.Ordinal);
    }
}
