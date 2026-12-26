using JWinTool.Core.Features;
using JWinTool.Core.Settings;

namespace JWinTool.Core.Tests;

public class AppSettingsStoreTests
{
    [Fact]
    public void LivesUnderAppData()
    {
        using var scratch = new ScratchStore();
        var store = new AppSettingsStore(scratch.Context);

        Assert.Equal(
            Path.Combine(scratch.AppData, "JWinTool", "settings.json"),
            store.SettingsPath);
    }

    [Fact]
    public void DefaultsWhenNothingHasBeenSaved()
    {
        using var scratch = new ScratchStore();

        var settings = new AppSettingsStore(scratch.Context).Load();

        Assert.False(settings.ArrowKeyRemapEnabled);
        // Ctrl is the Windows spelling of the jump-by-word the macOS chord means.
        Assert.True(settings.UseControlForWordJump);
        // The remap is armed by a key the keyboard can actually send: Fn only where the
        // keyboard reports one, CapsLock otherwise.
        Assert.Equal(RemapLayerKeys.DefaultName, settings.RemapLayerKey);
        Assert.True(RemapLayerKeys.TryParse(settings.RemapLayerKey, out _));
    }

    [Fact]
    public void RoundTrips()
    {
        using var scratch = new ScratchStore();
        var store = new AppSettingsStore(scratch.Context);

        store.Save(new AppSettings
        {
            ArrowKeyRemapEnabled = true,
            UseControlForWordJump = false,
            RemapLayerKey = RemapLayerKeys.ScrollLockName,
        });
        var loaded = store.Load();

        Assert.True(loaded.ArrowKeyRemapEnabled);
        Assert.False(loaded.UseControlForWordJump);
        Assert.Equal(RemapLayerKeys.ScrollLockName, loaded.RemapLayerKey);
    }

    [Fact]
    public void WritesReadableJson()
    {
        using var scratch = new ScratchStore();

        new AppSettingsStore(scratch.Context).Save(new AppSettings { ArrowKeyRemapEnabled = true });

        var content = scratch.Read("AppData/Roaming/JWinTool/settings.json");
        Assert.Contains("\"arrowKeyRemapEnabled\": true", content, StringComparison.Ordinal);
        Assert.Contains("\"remapLayerKey\":", content, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", content, StringComparison.Ordinal);
    }

    [Fact]
    public void ASettingsFileFromBeforeTheLayerKeyStillLoads()
    {
        // An older file has no remapLayerKey at all, and the remap must still come up armed
        // by the default rather than by an empty name.
        using var scratch = new ScratchStore();
        scratch.Write(
            "AppData/Roaming/JWinTool/settings.json",
            "{\n  \"arrowKeyRemapEnabled\": true,\n  \"useControlForWordJump\": false\n}\n");

        var settings = new AppSettingsStore(scratch.Context).Load();

        Assert.True(settings.ArrowKeyRemapEnabled);
        Assert.Equal(RemapLayerKeys.DefaultName, settings.RemapLayerKey);
    }

    [Fact]
    public void CorruptSettingsFallBackToDefaultsInsteadOfFailing()
    {
        using var scratch = new ScratchStore();
        scratch.Write("AppData/Roaming/JWinTool/settings.json", "{ not json");

        var settings = new AppSettingsStore(scratch.Context).Load();

        Assert.False(settings.ArrowKeyRemapEnabled);
    }

    [Fact]
    public void AnEmptyFileIsTreatedAsUnset()
    {
        using var scratch = new ScratchStore();
        scratch.Write("AppData/Roaming/JWinTool/settings.json", "");

        Assert.False(new AppSettingsStore(scratch.Context).Load().ArrowKeyRemapEnabled);
    }

    [Fact]
    public void SavingTwiceReplacesRatherThanAppends()
    {
        using var scratch = new ScratchStore();
        var store = new AppSettingsStore(scratch.Context);

        store.Save(new AppSettings { ArrowKeyRemapEnabled = true });
        store.Save(new AppSettings { ArrowKeyRemapEnabled = false });

        Assert.False(store.Load().ArrowKeyRemapEnabled);
    }
}
