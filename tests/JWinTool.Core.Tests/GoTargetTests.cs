using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

/// <summary>
/// The go target is a file target whose file the go toolchain does not actually
/// read proxy settings from: cmd/go takes HTTP_PROXY and friends from the process
/// environment only, so <c>%APPDATA%\go\env</c> keys display in <c>go env</c> but
/// never affect a download. The target therefore mirrors every apply into the
/// user environment and reports the user environment as its current state.
/// </summary>
public class GoTargetTests
{
    [Fact]
    public void IsMarkedAsSyncingTheUserEnvironmentAndGuarded()
    {
        using var scratch = new ScratchStore();

        var go = ProxyTargetRegistry.Load(scratch.Context).Targets.Single(target => target.Name == "go");

        Assert.True(go.SyncUserEnv);
        Assert.True(go.GuardedUnset);
    }

    [Fact]
    public void ConfigureWritesTheFileAndTheUserEnvironment()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);

        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "go", "office");

        var file = scratch.Read("AppData/Roaming/go/env");
        Assert.Contains("HTTP_PROXY=http://127.0.0.1:7890", file, StringComparison.Ordinal);
        Assert.Equal("http://127.0.0.1:7890", scratch.Variables["HTTP_PROXY"]);
        Assert.Equal("http://127.0.0.1:7890", scratch.Variables["HTTPS_PROXY"]);
    }

    [Fact]
    public void TestJudgesTheUserEnvironmentNotTheMirrorFile()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "go", "office");

        Assert.Empty(ProxyOperations.TestAppProfile(scratch.Context, "go", "office").Mismatches);

        // Something else changes the shared environment the way `set environment`
        // would: the file still carries the office values, but they are no longer
        // what go commands inherit, so the test must fail.
        scratch.Variables["HTTP_PROXY"] = "http://127.0.0.1:9999";

        Assert.NotEmpty(ProxyOperations.TestAppProfile(scratch.Context, "go", "office").Mismatches);
    }

    [Fact]
    public void UnsetClearsTheFileAndTheUserEnvironment()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "go", "office");

        // The current state matches the saved profile, so the shared-state guard
        // lets the unset through without --force.
        var result = ProxyOperations.ClearAppProxy(scratch.Context, "go", force: false);

        Assert.False(result.Aborted);
        Assert.DoesNotContain("HTTP_PROXY", scratch.Read("AppData/Roaming/go/env"), StringComparison.Ordinal);
        Assert.False(scratch.Variables.ContainsKey("HTTP_PROXY"));
        Assert.False(scratch.Variables.ContainsKey("NO_PROXY"));
    }
}
