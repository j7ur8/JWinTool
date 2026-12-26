using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class ProfileStoreTests
{
    [Theory]
    [InlineData("Office Proxy", "office-proxy")]
    [InlineData("  direct  ", "direct")]
    [InlineData("a_b.c-d", "a_b.c-d")]
    [InlineData("///", "profile")]
    [InlineData("中文", "profile")]
    [InlineData("Mixed CASE", "mixed-case")]
    public void SlugifiesProfileNames(string name, string expected)
    {
        Assert.Equal(expected, ProfileStore.SlugifyProfileName(name));
    }

    [Fact]
    public void EmitsTheJpmanagerProfileLayout()
    {
        var yaml = ProfileStore.EmitProfileYaml(new ProxyProfile
        {
            Name = "office",
            State = new ProxyState { HttpProxy = "http://127.0.0.1:7890" },
        });

        // Byte-compatible with the macOS build, so profile files are portable.
        Assert.Equal(
            """
            version: 1
            profile:
              name: office
              http_proxy: http://127.0.0.1:7890
              https_proxy: ""
              socks5_proxy: ""
              no_proxy: ""

            """.ReplaceLineEndings("\n"),
            yaml);
    }

    [Fact]
    public void SavesAndReadsBackAProfile()
    {
        using var scratch = new ScratchStore();

        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        var profiles = ProfileStore.EnsureStore(scratch.Context);

        Assert.Single(profiles);
        Assert.Equal("office", profiles[0].Name);
        Assert.Equal("http://127.0.0.1:7890", profiles[0].State.HttpProxy);
        Assert.Equal(["office.yaml"], scratch.Files(".jpmanager/profiles"));
    }

    [Fact]
    public void ReadsAProfileWrittenByTheMacOsBuild()
    {
        using var scratch = new ScratchStore();
        // The exact shape the macOS JMacTool writes, including the untyped version.
        scratch.Write(".jpmanager/profiles/office.yaml", """
            version: 1
            profile:
              name: office
              http_proxy: http://127.0.0.1:7890
              https_proxy: http://127.0.0.1:7890
              socks5_proxy: ""
              no_proxy: localhost,127.0.0.1
            """);

        var profile = ProfileStore.EnsureStore(scratch.Context).Single();

        Assert.Equal("office", profile.Name);
        Assert.Equal("http://127.0.0.1:7890", profile.State.HttpProxy);
        Assert.Equal("localhost,127.0.0.1", profile.State.NoProxy);
    }

    [Fact]
    public void AcceptsAProfileFileWithoutTheWrapperKey()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/profiles/flat.yaml", "name: flat\nhttp_proxy: http://x:1\n");

        var profile = ProfileStore.EnsureStore(scratch.Context).Single();

        Assert.Equal("flat", profile.Name);
        Assert.Equal("http://x:1", profile.State.HttpProxy);
    }

    [Fact]
    public void RefusesADuplicateNameWithoutOverwrite()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);

        var error = Assert.Throws<ProxyEngineException>(
            () => ProfileStore.SaveProxyProfile(ScratchStore.Profile("office", "http://other:1"), scratch.Context));

        Assert.Contains("already exists", error.Message, StringComparison.Ordinal);
        Assert.Contains("--force", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OverwritingReplacesInPlaceRatherThanAddingASecondFile()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office", "http://new:2"), scratch.Context, allowOverwrite: true);

        var profiles = ProfileStore.EnsureStore(scratch.Context);

        Assert.Single(profiles);
        Assert.Equal("http://new:2", profiles[0].State.HttpProxy);
        Assert.Equal(["office.yaml"], scratch.Files(".jpmanager/profiles"));
    }

    [Fact]
    public void RequiresAtLeastOneProxyValue()
    {
        using var scratch = new ScratchStore();

        var error = Assert.Throws<ProxyEngineException>(
            () => ProfileStore.SaveProxyProfile(new ProxyProfile { Name = "empty" }, scratch.Context));

        Assert.Contains("At least one proxy value", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ANameOfOnlyNoProxyIsNotEnough()
    {
        using var scratch = new ScratchStore();

        Assert.Throws<ProxyEngineException>(() => ProfileStore.SaveProxyProfile(
            new ProxyProfile { Name = "bypass-only", State = new ProxyState { NoProxy = "localhost" } },
            scratch.Context));
    }

    [Fact]
    public void RequiresAName()
    {
        using var scratch = new ScratchStore();

        var error = Assert.Throws<ProxyEngineException>(
            () => ProfileStore.SaveProxyProfile(
                new ProxyProfile { State = new ProxyState { HttpProxy = "http://x:1" } },
                scratch.Context));

        Assert.Contains("name is required", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EditingRenamesAndMovesTheFile()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);

        var edited = ProfileStore.EditProxyProfile(
            "office",
            new ProfileStore.ProxyProfileUpdates { Name = "renamed" },
            scratch.Context);

        Assert.Equal("renamed", edited.Name);
        Assert.Equal(["renamed.yaml"], scratch.Files(".jpmanager/profiles"));
    }

    [Fact]
    public void EditingOnlyTouchesTheFieldsThatWereProvided()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(
            new ProxyProfile
            {
                Name = "office",
                State = new ProxyState { HttpProxy = "http://http:1", HttpsProxy = "http://https:2" },
            },
            scratch.Context);

        var edited = ProfileStore.EditProxyProfile(
            "office",
            new ProfileStore.ProxyProfileUpdates { NoProxy = "localhost" },
            scratch.Context);

        Assert.Equal("http://http:1", edited.State.HttpProxy);
        Assert.Equal("http://https:2", edited.State.HttpsProxy);
        Assert.Equal("localhost", edited.State.NoProxy);
    }

    [Fact]
    public void EditingAMissingProfileFails()
    {
        using var scratch = new ScratchStore();

        var error = Assert.Throws<ProxyEngineException>(() => ProfileStore.EditProxyProfile(
            "nope",
            new ProfileStore.ProxyProfileUpdates { Name = "x" },
            scratch.Context));

        Assert.Contains("does not exist", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EditingOntoAnExistingNameNeedsOverwrite()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("one"), scratch.Context);
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("two"), scratch.Context);

        Assert.Throws<ProxyEngineException>(() => ProfileStore.EditProxyProfile(
            "one",
            new ProfileStore.ProxyProfileUpdates { Name = "two" },
            scratch.Context));
    }

    [Fact]
    public void RemovingAProfileDeletesItsFile()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);

        ProfileStore.RemoveProxyProfile("office", scratch.Context);

        Assert.Empty(scratch.Files(".jpmanager/profiles"));
    }

    [Fact]
    public void RemovingAMissingProfileFails()
    {
        using var scratch = new ScratchStore();

        var error = Assert.Throws<ProxyEngineException>(
            () => ProfileStore.RemoveProxyProfile("ghost", scratch.Context));

        Assert.Contains("does not exist", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnparseableFileIsQuarantinedAndTheRestStillLoad()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        scratch.Write(".jpmanager/profiles/broken.yaml", "profile:\n  http_proxy: http://x:1\n");

        var profiles = ProfileStore.EnsureStore(scratch.Context);

        // The valid profile survives and the broken one is moved aside rather than
        // deleted.
        Assert.Single(profiles);
        Assert.Equal("office", profiles[0].Name);

        var files = scratch.Files(".jpmanager/profiles");
        Assert.Contains("office.yaml", files);
        Assert.Contains(files, name => name.StartsWith("broken.yaml.invalid-", StringComparison.Ordinal));
    }

    [Fact]
    public void EnsureStoreCreatesTheDirectory()
    {
        using var scratch = new ScratchStore();

        Assert.Empty(ProfileStore.EnsureStore(scratch.Context));
        Assert.True(Directory.Exists(scratch.Resolve(".jpmanager/profiles")));
    }

    [Fact]
    public void FindIsExactAndTrimsTheQuery()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        var profiles = ProfileStore.EnsureStore(scratch.Context);

        Assert.NotNull(ProfileStore.FindProfileByName(profiles, "office"));
        Assert.NotNull(ProfileStore.FindProfileByName(profiles, "  office  "));
        Assert.Null(ProfileStore.FindProfileByName(profiles, "Office"));
    }
}
