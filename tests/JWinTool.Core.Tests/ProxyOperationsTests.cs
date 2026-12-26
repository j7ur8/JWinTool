using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class ProxyOperationsTests
{
    [Fact]
    public void ConfigureAppliesTheProfileToTheTargetFile()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);

        var result = ProxyOperations.ConfigureAppWithProfile(scratch.Context, "npm", "office");

        Assert.Equal("npm", result.Selection.Target.Name);
        Assert.Equal("office", result.Profile.Name);
        Assert.Equal("~/.npmrc", result.Way);
        Assert.Equal("proxy = http://127.0.0.1:7890\nhttps-proxy = http://127.0.0.1:7890\n", scratch.Read(".npmrc"));
    }

    [Fact]
    public void ConfigureResolvesAnAliasToItsTarget()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/alias.yaml", """
            version: 1
            target:
              name: npm
              aliases:
                - np
            """);
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);

        var result = ProxyOperations.ConfigureAppWithProfile(scratch.Context, "np", "office");

        Assert.Equal("npm", result.Selection.CanonicalName);
        Assert.True(scratch.Exists(".npmrc"));
    }

    [Fact]
    public void TestReportsAMatchWhenTheFileCarriesTheProfile()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "npm", "office");

        var result = ProxyOperations.TestAppProfile(scratch.Context, "npm", "office");

        Assert.Empty(result.Mismatches);
    }

    [Fact]
    public void TestReportsEachMismatchedKey()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("other", "http://127.0.0.1:9999"), scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "npm", "office");

        var result = ProxyOperations.TestAppProfile(scratch.Context, "npm", "other");

        Assert.Equal(2, result.Mismatches.Count);
        Assert.All(result.Mismatches, mismatch => Assert.Equal("http://127.0.0.1:9999", mismatch.Expected));
    }

    [Fact]
    public void UnsetClearsTheTargetFile()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "npm", "office");

        var result = ProxyOperations.ClearAppProxy(scratch.Context, "npm", force: false);

        Assert.False(result.Aborted);
        Assert.Equal("", scratch.Read(".npmrc"));
    }

    [Fact]
    public void UnsetDoesNotCreateAFileThatWasNeverThere()
    {
        using var scratch = new ScratchStore();

        ProxyOperations.ClearAppProxy(scratch.Context, "docker", force: false);

        Assert.False(scratch.Exists(".docker/config.json"));
        Assert.False(Directory.Exists(scratch.Resolve(".docker")));
    }

    [Fact]
    public void UnknownAppNamesTheAvailableOnes()
    {
        using var scratch = new ScratchStore();

        var error = Assert.Throws<ProxyEngineException>(
            () => ProxyOperations.ResolveAppSelection("nope", scratch.Context));

        Assert.Contains("Unknown app \"nope\"", error.Message, StringComparison.Ordinal);
        Assert.Contains("npm", error.Message, StringComparison.Ordinal);
        Assert.Contains("environment", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownProfileIsReported()
    {
        using var scratch = new ScratchStore();

        var error = Assert.Throws<ProxyEngineException>(
            () => ProxyOperations.FindProxyProfileByName(scratch.Context, "ghost"));

        Assert.Contains("Unknown proxy profile \"ghost\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsetOfAMatchingProfileNeedsNoConfirmation()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "environment", "office");

        // No throw, no confirmation prompt: the settings are a saved profile's.
        var result = ProxyOperations.ClearAppProxy(scratch.Context, "environment", force: false);

        Assert.False(result.Aborted);
        Assert.Equal("", scratch.Variables.GetValueOrDefault("HTTP_PROXY", ""));
    }

    [Fact]
    public void UnsetOfForeignEnvironmentSettingsIsRefusedWithoutForce()
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = "http://handwritten:1";

        var error = Assert.Throws<ProxyEngineException>(
            () => ProxyOperations.ClearAppProxy(scratch.Context, "environment", force: false));

        Assert.Contains("do not match any saved jpmanager profile", error.Message, StringComparison.Ordinal);
        Assert.Contains("--force", error.Message, StringComparison.Ordinal);
        // Still untouched.
        Assert.Equal("http://handwritten:1", scratch.Variables["HTTP_PROXY"]);
    }

    [Fact]
    public void UnsetOfForeignEnvironmentSettingsProceedsWithForce()
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = "http://handwritten:1";

        var result = ProxyOperations.ClearAppProxy(scratch.Context, "environment", force: true);

        Assert.False(result.Aborted);
        Assert.False(scratch.Variables.ContainsKey("HTTP_PROXY"));
    }

    [Fact]
    public void ADeclinedConfirmationAbortsWithoutChangingAnything()
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = "http://handwritten:1";

        var result = ProxyOperations.ClearAppProxy(
            scratch.Context,
            "environment",
            force: false,
            confirmUnsafeUnset: (_, _) => false);

        Assert.True(result.Aborted);
        Assert.Equal("http://handwritten:1", scratch.Variables["HTTP_PROXY"]);
    }

    [Fact]
    public void AnAcceptedConfirmationProceeds()
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = "http://handwritten:1";
        var asked = false;

        var result = ProxyOperations.ClearAppProxy(
            scratch.Context,
            "environment",
            force: false,
            confirmUnsafeUnset: (_, _) =>
            {
                asked = true;
                return true;
            });

        Assert.True(asked);
        Assert.False(result.Aborted);
        Assert.False(scratch.Variables.ContainsKey("HTTP_PROXY"));
    }

    [Fact]
    public void APowershellLabelIsUsedWhenClearingPowershell()
    {
        using var scratch = new ScratchStore();
        scratch.Write("Documents/PowerShell/profile.ps1", "$env:HTTP_PROXY = 'http://handwritten:1'\n");

        var result = ProxyOperations.ClearAppProxy(scratch.Context, "powershell", force: true);

        Assert.Equal("powershell", ProxyOperations.EnvironmentProxySubjectLabel(result.Selection.RequestedName));
    }

    [Fact]
    public void AnOrdinaryTargetIsNeverGuarded()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".npmrc", "proxy = http://handwritten:1\n");

        // No throw: the guard only applies to targets that hold shared shell state.
        var result = ProxyOperations.ClearAppProxy(scratch.Context, "npm", force: false);

        Assert.False(result.Aborted);
    }

    [Fact]
    public void AvailableAppNamesIncludesAliases()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/alias.yaml", """
            version: 1
            target:
              name: npm
              aliases:
                - np
            """);

        Assert.Contains("np", ProxyOperations.AvailableAppNames(scratch.Context));
    }
}
