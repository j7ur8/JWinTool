using JWinTool.Core.Features;

namespace JWinTool.Core.Tests;

public class ArrowKeyMappingTests
{
    [Theory]
    [InlineData(VirtualKeys.I, VirtualKeys.Up)]
    [InlineData(VirtualKeys.J, VirtualKeys.Left)]
    [InlineData(VirtualKeys.K, VirtualKeys.Down)]
    [InlineData(VirtualKeys.L, VirtualKeys.Right)]
    public void IjklUnderTheLayerKeyBecomePlainArrows(int virtualKey, int expectedArrow)
    {
        var mapping = ArrowKeyMapping.Map(virtualKey, layerDown: true);

        Assert.NotNull(mapping);
        Assert.Equal(expectedArrow, mapping.TargetVirtualKey);
        // A plain arrow, or a browser reads Ctrl+Left as "navigate back".
        Assert.False(mapping.AddControl);
    }

    [Theory]
    [InlineData(VirtualKeys.N, VirtualKeys.Left)]
    [InlineData(VirtualKeys.M, VirtualKeys.Right)]
    public void NmUnderTheLayerKeyJumpByWord(int virtualKey, int expectedArrow)
    {
        var mapping = ArrowKeyMapping.Map(virtualKey, layerDown: true);

        Assert.NotNull(mapping);
        Assert.Equal(expectedArrow, mapping.TargetVirtualKey);
        // Windows spells jump-by-word as Ctrl+Arrow.
        Assert.True(mapping.AddControl);
    }

    [Theory]
    [InlineData(VirtualKeys.N, VirtualKeys.Left)]
    [InlineData(VirtualKeys.M, VirtualKeys.Right)]
    public void TheWordJumpCanBeTurnedIntoAPlainArrow(int virtualKey, int expectedArrow)
    {
        var mapping = ArrowKeyMapping.Map(
            virtualKey,
            layerDown: true,
            new ArrowKeyMappingOptions(UseControlForWordJump: false));

        Assert.NotNull(mapping);
        Assert.Equal(expectedArrow, mapping.TargetVirtualKey);
        Assert.False(mapping.AddControl);
    }

    [Theory]
    [InlineData(VirtualKeys.I)]
    [InlineData(VirtualKeys.J)]
    [InlineData(VirtualKeys.K)]
    [InlineData(VirtualKeys.L)]
    [InlineData(VirtualKeys.N)]
    [InlineData(VirtualKeys.M)]
    public void WithoutTheLayerKeyNothingIsRemapped(int virtualKey)
    {
        Assert.Null(ArrowKeyMapping.Map(virtualKey, layerDown: false));
    }

    [Theory]
    [InlineData(0x57)] // W
    [InlineData(0x41)] // A
    [InlineData(VirtualKeys.Left)]
    [InlineData(VirtualKeys.Up)]
    public void UnmappedKeysPassThrough(int virtualKey)
    {
        Assert.Null(ArrowKeyMapping.Map(virtualKey, layerDown: true));
    }

    [Fact]
    public void EverythingElseUnderTheLayerKeyKeepsItsMeaning()
    {
        // The remap covers six chords and nothing else: everything else has to reach the
        // application as the key it is, which means reporting no mapping for it so the key
        // is left alone. Alt is in the list because it used to arm these chords; it is now
        // an ordinary key with nothing remapped under it.
        int[] everythingElse =
        [
            0x73, // F4
            0x09, // Tab
            0x20, // Space
            0x0D, // Enter
            0x45, // E
            0x25, // the arrows themselves
            0x5B, // the Windows keys
            0x10, // Shift
            0x11, // Ctrl
            0x12, // Alt
        ];

        foreach (var virtualKey in everythingElse)
        {
            Assert.Null(ArrowKeyMapping.Map(virtualKey, layerDown: true));
        }
    }

    [Fact]
    public void TheDescriptionNamesTheLayerKeyAndTheJumpChord()
    {
        var capsLock = RemapLayerKeys.CapsLock;

        Assert.Contains("CapsLock+I/J/K/L", ArrowKeyMapping.Describe(capsLock), StringComparison.Ordinal);
        Assert.Contains("Ctrl+Left/Right", ArrowKeyMapping.Describe(capsLock), StringComparison.Ordinal);
        Assert.Contains(
            "a plain Left/Right",
            ArrowKeyMapping.Describe(capsLock, new ArrowKeyMappingOptions(UseControlForWordJump: false)),
            StringComparison.Ordinal);
        Assert.Contains(
            "Fn+I/J/K/L",
            ArrowKeyMapping.Describe(RemapLayerKeys.Fn),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheLabelNamesTheLayerKey()
    {
        Assert.Equal("CapsLock+IJKL → Arrow Keys", ArrowKeyMapping.Label(RemapLayerKeys.CapsLock));
        Assert.Equal("Fn+IJKL → Arrow Keys", ArrowKeyMapping.Label(RemapLayerKeys.Fn));
    }
}
