using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class ProxyTargetRegistryTests
{
    [Fact]
    public void LoadsTheBuiltInTargets()
    {
        using var scratch = new ScratchStore();

        var registry = ProxyTargetRegistry.Load(scratch.Context);
        var names = registry.Targets.Select(target => target.Name).ToList();

        Assert.Contains("environment", names);
        Assert.Contains("powershell", names);
        Assert.Contains("npm", names);
        Assert.Contains("git", names);
        Assert.Contains("pip", names);
        Assert.Contains("curl", names);
        Assert.Contains("wget", names);
        Assert.Contains("yarn", names);
        Assert.Contains("maven", names);
        Assert.Contains("gradle", names);
        Assert.Contains("conda", names);
        Assert.Contains("go", names);
        Assert.Contains("docker", names);
        Assert.Contains("nuget", names);
        Assert.Contains("system", names);
    }

    [Fact]
    public void EveryBuiltInTargetUsesAWhitelistedHandler()
    {
        using var scratch = new ScratchStore();

        var registry = ProxyTargetRegistry.Load(scratch.Context);

        Assert.All(registry.Targets, target =>
            Assert.Contains(target.Handler, ProxyTargetRegistry.HandlerNames));
    }

    [Fact]
    public void TheEnvironmentTargetIsGuardedAndVisible()
    {
        using var scratch = new ScratchStore();

        var environment = ProxyTargetRegistry.Load(scratch.Context)
            .Targets.Single(target => target.Name == "environment");

        Assert.True(environment.GuardedUnset);
        Assert.False(environment.DashboardHidden);
    }

    [Fact]
    public void ThePowershellTargetIsGuardedAndHidden()
    {
        using var scratch = new ScratchStore();

        var powershell = ProxyTargetRegistry.Load(scratch.Context)
            .Targets.Single(target => target.Name == "powershell");

        Assert.True(powershell.GuardedUnset);
        Assert.True(powershell.DashboardHidden);
    }

    [Fact]
    public void PointsEachTargetAtItsWindowsLocation()
    {
        using var scratch = new ScratchStore();

        var targets = ProxyTargetRegistry.Load(scratch.Context).Targets.ToDictionary(target => target.Name);

        Assert.Equal("~/.npmrc", targets["npm"].Path);
        Assert.Equal("~/.gitconfig", targets["git"].Path);
        Assert.Equal("~/AppData/Roaming/pip/pip.ini", targets["pip"].Path);
        Assert.Equal("~/AppData/Roaming/go/env", targets["go"].Path);
        Assert.Equal("~/AppData/Roaming/NuGet/NuGet.Config", targets["nuget"].Path);
        Assert.Equal("~/.docker/config.json", targets["docker"].Path);
        Assert.Equal("~/.m2/settings.xml", targets["maven"].Path);
        Assert.Equal("~/Documents/PowerShell/profile.ps1", targets["powershell"].Path);
    }

    [Fact]
    public void ResolvesPercentVariablesInPaths()
    {
        using var scratch = new ScratchStore();

        // The path is expanded through the injected environment, so tests never
        // read the real %APPDATA%.
        Assert.Equal(
            Path.Combine(scratch.AppData, "pip", "pip.ini"),
            scratch.Context.ExpandPath("%APPDATA%/pip/pip.ini"));
    }

    [Fact]
    public void LeavesAnUnknownVariableVerbatim()
    {
        using var scratch = new ScratchStore();

        Assert.Equal(
            Path.Combine(scratch.Home, "%NOPE%", "thing"),
            scratch.Context.ExpandPath("~/%NOPE%/thing"));
    }

    [Fact]
    public void AUserFileOverridesOnlyTheKeysItDeclares()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/npm.yaml", """
            version: 1
            target:
              name: npm
              path: ~/.custom-npmrc
            """);

        var npm = ProxyTargetRegistry.Load(scratch.Context).Targets.Single(target => target.Name == "npm");

        // The handler and its read/write maps come from the built-in definition.
        Assert.Equal("ini-root", npm.Handler);
        Assert.Equal("~/.custom-npmrc", npm.Path);
        Assert.NotNull(npm.Read);
        Assert.NotNull(npm.Write);
    }

    [Fact]
    public void AUserFileCanAddATarget()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/custom.yaml", """
            version: 1
            target:
              name: custom
              wayLabel: ~/.customrc
              path: ~/.customrc
              handler: ini-root
              read:
                http_proxy: proxy
              write:
                proxy: http_proxy
              clear:
                proxy: ""
              expected: http-https
            """);

        var custom = ProxyTargetRegistry.Load(scratch.Context).Targets.Single(target => target.Name == "custom");

        Assert.Equal("ini-root", custom.Handler);
        Assert.Equal("~/.customrc", custom.WayLabel);
    }

    [Fact]
    public void AnUnsupportedHandlerIsRejected()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/bad.yaml", """
            version: 1
            target:
              name: bad
              handler: mystery-handler
            """);

        var error = Assert.Throws<ProxyEngineException>(() => ProxyTargetRegistry.Load(scratch.Context));

        Assert.Contains("unsupported handler \"mystery-handler\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATargetWithoutAHandlerIsRejected()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/nohandler.yaml", """
            version: 1
            target:
              name: nohandler
            """);

        var error = Assert.Throws<ProxyEngineException>(() => ProxyTargetRegistry.Load(scratch.Context));

        Assert.Contains("is missing handler", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABrokenUserFileFallsBackToTheBuiltIns()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/broken.yaml", "target:\n  name: broken\n   bad: indent\n");

        var registry = ProxyTargetRegistry.LoadOrDefault(scratch.Context);

        // The macOS original returned an empty registry here, which silently
        // disabled every target for every command.
        Assert.NotEmpty(registry.Targets);
        Assert.Contains(registry.Targets, target => target.Name == "npm");
    }

    [Fact]
    public void AnOverlayIsStillAppliedForTheTargetsThatAreValid()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/npm.yaml", """
            version: 1
            target:
              name: npm
              path: ~/.custom-npmrc
            """);

        var registry = ProxyTargetRegistry.LoadOrDefault(scratch.Context);
        var npm = registry.Targets.Single(target => target.Name == "npm");

        Assert.Equal("~/.custom-npmrc", npm.Path);
    }

    [Fact]
    public void BuildsAnAliasIndex()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/alias.yaml", """
            version: 1
            target:
              name: npm
              aliases:
                - np
                - nodepkg
            """);

        var registry = ProxyTargetRegistry.Load(scratch.Context);

        Assert.Equal("npm", registry.Aliases["np"]);
        Assert.Equal("npm", registry.Aliases["nodepkg"]);
    }

    [Fact]
    public void AcceptsASequenceOfTargetsInOneFile()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".jpmanager/targets/many.yaml", """
            version: 1
            targets:
              - name: alpha
                wayLabel: ~/.alpharc
                handler: ini-root
                expected: http-https
              - name: beta
                wayLabel: ~/.betarc
                handler: ini-root
                expected: http-https
            """);

        var names = ProxyTargetRegistry.Load(scratch.Context).Targets.Select(target => target.Name).ToList();

        Assert.Contains("alpha", names);
        Assert.Contains("beta", names);
    }

    [Fact]
    public void AnEmptyUserTargetsDirectoryIsFine()
    {
        using var scratch = new ScratchStore();

        Assert.NotEmpty(ProxyTargetRegistry.Load(scratch.Context).Targets);
    }
}
