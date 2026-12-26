using JWinTool.Core.Cli;
using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

/// <summary>An autostart backend that never touches the real Run key.</summary>
internal sealed class FakeStartupRegistration : IStartupRegistration
{
    public bool IsEnabled { get; private set; }

    public string? FailWith { get; set; }

    public int EnableCalls { get; private set; }

    public int DisableCalls { get; private set; }

    public string? Enable()
    {
        EnableCalls++;
        if (FailWith is not null)
        {
            return FailWith;
        }
        IsEnabled = true;
        return null;
    }

    public string? Disable()
    {
        DisableCalls++;
        if (FailWith is not null)
        {
            return FailWith;
        }
        IsEnabled = false;
        return null;
    }
}

public class ProxyCliTests
{
    private static int Run(ScratchStore scratch, CliHarness harness, params string[] arguments) =>
        ProxyCli.Run(arguments, scratch.Context, harness.Io, "jp", new FakeStartupRegistration());

    [Fact]
    public void HelpListsEveryCommand()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "help");

        Assert.Equal(0, exitCode);
        Assert.Contains("Usage: jp <command> [options]", harness.Out, StringComparison.Ordinal);
        foreach (var command in new[] { "proxy", "list", "set", "unset", "test", "config", "shell-init", "shell-apply", "login" })
        {
            Assert.Contains(command, harness.Out, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NoArgumentsIsAnErrorWithUsage()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness);

        Assert.Equal(1, exitCode);
        Assert.Contains("A command is required", harness.Err, StringComparison.Ordinal);
        Assert.Contains("Usage: jp", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownCommandIsReported()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "bogus");

        Assert.Equal(1, exitCode);
        Assert.Contains("Unknown command \"bogus\"", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void AddSavesAProfile()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(
            scratch,
            harness,
            "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");

        Assert.Equal(0, exitCode);
        Assert.Contains("Saved proxy profile \"office\".", harness.Out, StringComparison.Ordinal);
        Assert.Equal(["office.yaml"], scratch.Files(".jpmanager/profiles"));
    }

    [Fact]
    public void AddingADuplicateNameFails()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");
        harness.Clear();

        var exitCode = Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://other:1");

        Assert.Equal(1, exitCode);
        Assert.Contains("already exists", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void ForceOverridesADuplicateName()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");
        harness.Clear();

        var exitCode = Run(
            scratch,
            harness,
            "proxy", "add", "--name", "office", "--http-proxy", "http://other:1", "--force");

        Assert.Equal(0, exitCode);
        var profile = ProfileStore.EnsureStore(scratch.Context).Single();
        Assert.Equal("http://other:1", profile.State.HttpProxy);
    }

    [Fact]
    public void AddWithoutANameFails()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "proxy", "add", "--http-proxy", "http://x:1");

        Assert.Equal(1, exitCode);
        Assert.Contains("Missing --name", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownOptionIsReported()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "proxy", "add", "--name", "office", "--bogus");

        Assert.Equal(1, exitCode);
        Assert.Contains("Unknown option \"--bogus\"", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOptionMissingItsValueIsReported()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "proxy", "add", "--name");

        Assert.Equal(1, exitCode);
        Assert.Contains("Missing value for --name", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void EditRenamesAProfile()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");
        harness.Clear();

        var exitCode = Run(scratch, harness, "proxy", "edit", "--name", "office", "--rename", "renamed");

        Assert.Equal(0, exitCode);
        Assert.Equal(["renamed.yaml"], scratch.Files(".jpmanager/profiles"));
    }

    [Fact]
    public void EditOnlyChangesTheFlagsThatWerePassed()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(
            scratch,
            harness,
            "proxy", "add", "--name", "office", "--http-proxy", "http://http:1", "--https-proxy", "http://https:2");
        harness.Clear();

        Run(scratch, harness, "proxy", "edit", "--name", "office", "--no-proxy", "localhost");

        var profile = ProfileStore.EnsureStore(scratch.Context).Single();
        Assert.Equal("http://http:1", profile.State.HttpProxy);
        Assert.Equal("http://https:2", profile.State.HttpsProxy);
        Assert.Equal("localhost", profile.State.NoProxy);
    }

    [Fact]
    public void RemoveWithoutATerminalRefuses()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://x:1");
        harness.Clear();

        var exitCode = Run(scratch, harness, "proxy", "remove", "office");

        Assert.Equal(1, exitCode);
        Assert.Contains("Refusing to remove", harness.Err, StringComparison.Ordinal);
        Assert.Single(ProfileStore.EnsureStore(scratch.Context));
    }

    [Fact]
    public void RemoveWithAConfirmationRemoves()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness { IsTty = true };
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://x:1");
        harness.Clear();
        harness.Type("y");

        var exitCode = Run(scratch, harness, "proxy", "remove", "office");

        Assert.Equal(0, exitCode);
        Assert.Contains("Removed proxy profile \"office\".", harness.Out, StringComparison.Ordinal);
        Assert.Empty(ProfileStore.EnsureStore(scratch.Context));
    }

    [Fact]
    public void RemoveDeclinedAtThePromptAborts()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness { IsTty = true };
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://x:1");
        harness.Clear();
        harness.Type("n");

        var exitCode = Run(scratch, harness, "proxy", "remove", "office");

        Assert.Equal(1, exitCode);
        Assert.Contains("Aborted.", harness.Err, StringComparison.Ordinal);
        Assert.Single(ProfileStore.EnsureStore(scratch.Context));
    }

    [Fact]
    public void RemoveWithForceSkipsThePrompt()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://x:1");
        harness.Clear();

        var exitCode = Run(scratch, harness, "proxy", "remove", "office", "--force");

        Assert.Equal(0, exitCode);
        Assert.Empty(ProfileStore.EnsureStore(scratch.Context));
    }

    [Fact]
    public void InteractiveProxyNeedsATerminal()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "proxy");

        Assert.Equal(1, exitCode);
        Assert.Contains("needs an interactive terminal", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void InteractiveProxyListsProfilesAndShowsTheChosenOne()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness { IsTty = true };
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");
        harness.Clear();
        harness.Type("1");

        var exitCode = Run(scratch, harness, "proxy");

        Assert.Equal(0, exitCode);
        Assert.Contains("Select a proxy profile:", harness.Out, StringComparison.Ordinal);
        Assert.Contains("office", harness.Out, StringComparison.Ordinal);
        Assert.Contains("HTTP:   http://127.0.0.1:7890", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void ListRendersATable()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "list");

        Assert.Equal(0, exitCode);
        Assert.Contains("Component", harness.Out, StringComparison.Ordinal);
        Assert.Contains("npm", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void ListJsonEmitsMachineReadableOutput()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");
        harness.Clear();

        var exitCode = Run(scratch, harness, "list", "--json");

        Assert.Equal(0, exitCode);
        Assert.Contains("\"apps\"", harness.Out, StringComparison.Ordinal);
        Assert.Contains("\"office\"", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void ListRejectsAnUnknownFormat()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "list", "--yaml");

        Assert.Equal(1, exitCode);
        Assert.Contains("Unknown option(s): --yaml", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void SetAppliesAProfileAndReportsTheWay()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");
        harness.Clear();

        var exitCode = Run(scratch, harness, "set", "npm", "office");

        Assert.Equal(0, exitCode);
        Assert.Contains("Configured npm with proxy profile \"office\" in ~/.npmrc.", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void SetWithoutEnoughArgumentsFails()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "set", "npm");

        Assert.Equal(1, exitCode);
        Assert.Contains("Usage: set <app> <profile-name>", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void TestSucceedsOnAMatchAndFailsOnAMismatch()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");
        Run(scratch, harness, "proxy", "add", "--name", "other", "--http-proxy", "http://127.0.0.1:9999");
        Run(scratch, harness, "set", "npm", "office");
        harness.Clear();

        Assert.Equal(0, Run(scratch, harness, "test", "npm", "office"));
        Assert.Contains("OK: npm matches proxy profile \"office\"", harness.Out, StringComparison.Ordinal);

        harness.Clear();
        Assert.Equal(1, Run(scratch, harness, "test", "npm", "other"));
        Assert.Contains("Mismatch: npm does not match proxy profile \"other\".", harness.Err, StringComparison.Ordinal);
        Assert.Contains("http_proxy: expected http://127.0.0.1:9999, actual http://127.0.0.1:7890", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsetClearsTheTarget()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        Run(scratch, harness, "proxy", "add", "--name", "office", "--http-proxy", "http://127.0.0.1:7890");
        Run(scratch, harness, "set", "npm", "office");
        harness.Clear();

        var exitCode = Run(scratch, harness, "unset", "npm");

        Assert.Equal(0, exitCode);
        Assert.Contains("Cleared npm proxy settings in ~/.npmrc.", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsetOfForeignEnvironmentSettingsExplainsForce()
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = "http://handwritten:1";
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "unset", "environment");

        Assert.Equal(1, exitCode);
        Assert.Contains("--force", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsetForcedThroughTheTerminalPromptClears()
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = "http://handwritten:1";
        var harness = new CliHarness { IsTty = true };
        harness.Type("y");

        var exitCode = Run(scratch, harness, "unset", "environment");

        Assert.Equal(0, exitCode);
        Assert.False(scratch.Variables.ContainsKey("HTTP_PROXY"));
    }

    [Fact]
    public void ShellInitPrintsAPowerShellWrapper()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "shell-init", "powershell");

        Assert.Equal(0, exitCode);
        Assert.Contains("function jpmanager {", harness.Out, StringComparison.Ordinal);
        Assert.Contains("shell-apply powershell", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void ShellInitRejectsAnUnknownShell()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "shell-init", "zsh");

        Assert.Equal(1, exitCode);
        Assert.Contains("Unknown shell \"zsh\". Available shells: powershell", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void ShellApplyPrintsAssignmentsForTheCurrentSession()
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = "http://127.0.0.1:7890";
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "shell-apply", "powershell");

        Assert.Equal(0, exitCode);
        Assert.Contains("$env:HTTP_PROXY = 'http://127.0.0.1:7890'", harness.Out, StringComparison.Ordinal);
        // Unset values must be removed rather than assigned an empty string.
        Assert.Contains("Remove-Item Env:NO_PROXY", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void ShellApplyRejectsAnUnknownShell()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "shell-apply", "fish");

        Assert.Equal(1, exitCode);
        Assert.Contains("Unknown shell \"fish\"", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void LoginStatusReportsTheCurrentState()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = ProxyCli.Run(
            ["login", "status"],
            scratch.Context,
            harness.Io,
            "jp",
            new FakeStartupRegistration());

        Assert.Equal(0, exitCode);
        Assert.Contains("Launch at login: disabled.", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void LoginEnableAndDisableToggleThroughTheBackend()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        var startup = new FakeStartupRegistration();

        Assert.Equal(0, ProxyCli.Run(["login", "enable"], scratch.Context, harness.Io, "jp", startup));
        Assert.True(startup.IsEnabled);
        Assert.Contains("Launch at login: enabled.", harness.Out, StringComparison.Ordinal);

        harness.Clear();
        Assert.Equal(0, ProxyCli.Run(["login", "disable"], scratch.Context, harness.Io, "jp", startup));
        Assert.False(startup.IsEnabled);
        Assert.Contains("Launch at login: disabled.", harness.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void LoginEnableReportsAFailure()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();
        var startup = new FakeStartupRegistration { FailWith = "not found" };

        var exitCode = ProxyCli.Run(["login", "enable"], scratch.Context, harness.Io, "jp", startup);

        Assert.Equal(1, exitCode);
        Assert.Contains("Failed to enable launch at login: not found", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void LoginStatusJsonIsMachineReadable()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = ProxyCli.Run(["login", "status", "--json"], scratch.Context, harness.Io, "jp", new FakeStartupRegistration());

        Assert.Equal(0, exitCode);
        Assert.Contains("\"enabled\":false", harness.Out.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("\"status\":\"disabled\"", harness.Out.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void LoginWithAnUnknownActionShowsUsage()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "login", "maybe");

        Assert.Equal(1, exitCode);
        Assert.Contains("Usage: login <enable|disable|status>", harness.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void GuiExplainsWhereTheTrayApplicationIs()
    {
        using var scratch = new ScratchStore();
        var harness = new CliHarness();

        var exitCode = Run(scratch, harness, "gui");

        Assert.Equal(0, exitCode);
        Assert.Contains("JWinTool.exe", harness.Out, StringComparison.Ordinal);
    }
}
