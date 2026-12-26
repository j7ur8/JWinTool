using JWinTool.Core.Features;

namespace JWinTool.Core.Tests;

public class RemapLayerKeyTests
{
    [Theory]
    [InlineData("capslock", VirtualKeys.CapsLock)]
    [InlineData("CapsLock", VirtualKeys.CapsLock)]
    [InlineData("scrolllock", VirtualKeys.ScrollLock)]
    [InlineData("menu", VirtualKeys.Menu)]
    public void NamesPickTheKeyTheyName(string configured, int expectedVirtualKey)
    {
        Assert.True(RemapLayerKeys.TryParse(configured, out var layerKey));
        Assert.Equal(expectedVirtualKey, layerKey.VirtualKey);
        Assert.Equal(0, layerKey.ScanCode);
    }

    [Fact]
    public void TheFunctioningKeysSayTheyHaveOne()
    {
        // The remap swallows the layer key while it is held, so a key that does something
        // on its own has to be given back on a plain tap, and the state has to be
        // reconciled against the keyboard if a release goes missing.
        Assert.True(RemapLayerKeys.CapsLock.HasNativeFunction);
        Assert.True(RemapLayerKeys.CapsLock.ReportsKeyUp);
        Assert.True(RemapLayerKeys.ScrollLock.HasNativeFunction);
        Assert.True(RemapLayerKeys.Menu.HasNativeFunction);
    }

    [Theory]
    [InlineData("0x14", VirtualKeys.CapsLock, 0)]
    [InlineData("20", VirtualKeys.CapsLock, 0)]
    [InlineData("0xff:0x63", 0xFF, 0x63)]
    [InlineData("255", 0xFF, 0)]
    public void AKeyOfTheUsersOwnCanBeWrittenAsACode(string configured, int expectedVirtualKey, int expectedScanCode)
    {
        Assert.True(RemapLayerKeys.TryParse(configured, out var layerKey));
        Assert.Equal(expectedVirtualKey, layerKey.VirtualKey);
        Assert.Equal(expectedScanCode, layerKey.ScanCode);
        // Nothing is known about such a key, so it is assumed to behave: a tap is passed
        // through, and the release is checked against the keyboard state.
        Assert.False(layerKey.HasNativeFunction);
        Assert.True(layerKey.ReportsKeyUp);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    [InlineData("nonsense")]
    [InlineData("0x14:0x3a:0x00")]
    [InlineData("0x100")]
    [InlineData("0")]
    [InlineData("-1")]
    public void AnythingElseFallsBackToTheDefault(string? configured)
    {
        Assert.False(RemapLayerKeys.TryParse(configured, out var layerKey));
        Assert.Equal(RemapLayerKeys.Default, layerKey);
    }

    [Fact]
    public void FnIsOfferedOnlyWhenTheKeyboardSendsOne()
    {
        // An Fn key handled inside the keyboard never reaches Windows, so offering the
        // name would be offering a key that cannot be bound. Whether the keyboard has one
        // is what `JWinTool.Cli keys` answers; see the README.
        var parsed = RemapLayerKeys.TryParse("fn", out var layerKey);

        Assert.Equal(RemapLayerKeys.IsFnAvailable, parsed);

        if (parsed)
        {
            Assert.Equal(RemapLayerKeys.FnVirtualKey, layerKey.VirtualKey);
            Assert.Equal(RemapLayerKeys.FnScanCode, layerKey.ScanCode);
            Assert.False(layerKey.HasNativeFunction);
        }
    }

    [Fact]
    public void TheMeasuredFnKeyIsIdentifiedByItsScanCodeToo()
    {
        // 0xFF is where every key without a standard code lands, so an Fn key is only
        // itself when the scan code matches as well — measured on a keyboard that sends
        // one as vk=0xFF scan=0x78 flags=ext, press and release.
        var fn = RemapLayerKeys.Fn;

        Assert.True(fn.Matches(0xFF, 0x78));
        Assert.False(fn.Matches(0xFF, 0x63));
        Assert.False(fn.Matches(0x4E, 0x78));

        // The release is reported, so the key can stay down for a whole chord rather than
        // arming only one.
        Assert.True(fn.ReportsKeyUp);
    }

    [Theory]
    [InlineData("capslock", true)]
    [InlineData("scrolllock", true)]
    [InlineData("menu", true)]
    [InlineData("0x14", true)]
    [InlineData("0xff:0x78", false)]
    public void OnlyKeysTheSystemCarriesCanBePolled(string configured, bool expected)
    {
        // The system's keyboard state does not follow 0xFF, so asking about a key there
        // always answers "not down": that answer would drop the layer mid-chord. The layer
        // key's own events are the only source for such a key.
        Assert.True(RemapLayerKeys.TryParse(configured, out var layerKey));
        Assert.Equal(expected, layerKey.StateIsPollable);
    }

    [Fact]
    public void TheDefaultIsTheKeyTheKeyboardCanActuallySend()
    {
        var expected = RemapLayerKeys.IsFnAvailable ? RemapLayerKeys.Fn : RemapLayerKeys.CapsLock;

        Assert.Equal(expected, RemapLayerKeys.Default);
        Assert.Contains(RemapLayerKeys.Default, RemapLayerKeys.Known);
    }

    [Fact]
    public void AKeyWithAScanCodeNeedsBothHalves()
    {
        var vendorKey = new RemapLayerKey("test", 0x4E, 0x63, "Vendor", false, true);

        Assert.True(vendorKey.Matches(0x4E, 0x63));
        Assert.False(vendorKey.Matches(0x4E, 0x00));
        Assert.False(vendorKey.Matches(0x4F, 0x63));
    }

    [Fact]
    public void AKeyWithoutAScanCodeMatchesWhateverTheKeyboardSends()
    {
        Assert.True(RemapLayerKeys.CapsLock.Matches(VirtualKeys.CapsLock, 0x3A));
        Assert.True(RemapLayerKeys.CapsLock.Matches(VirtualKeys.CapsLock, 0));
        Assert.False(RemapLayerKeys.CapsLock.Matches(VirtualKeys.ScrollLock, 0x3A));
    }
}
