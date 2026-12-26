using System.Text.Json;
using System.Text.Json.Serialization;
using JWinTool.Core.Proxy;

namespace JWinTool.Core.Cli;

/// <summary>Everything a command handler needs, so handlers stay pure functions of their invocation.</summary>
public sealed record ProxyCliInvocation
{
    /// <summary>User arguments with the program name already removed.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>Arguments after the command name.</summary>
    public required IReadOnlyList<string> OptionArguments { get; init; }

    public required string ProgramName { get; init; }

    public required ProxyFileContext Context { get; init; }

    public required CliIo Io { get; init; }

    /// <summary>Injectable so `login` never touches the real Run key in tests.</summary>
    public IStartupRegistration Startup { get; init; } = new StartupRegistration();

    public int Print(string message)
    {
        Io.WriteStdout(message + "\n");
        return 0;
    }

    public void PrintError(string message) => Io.WriteStderr(message + "\n");
}

/// <summary>
/// The command line interface, ported from jpmanager's CLI module: the same
/// command surface, argument shapes and exit codes, with the shell integration
/// retargeted at PowerShell.
/// </summary>
public static class ProxyCli
{
    private sealed record CommandSpec(
        string Name,
        string Summary,
        Func<string, string[]> UsageLines,
        Func<ProxyCliInvocation, int> Run);

    private sealed record WriteOptions(
        ProxyProfile Profile,
        string? Rename,
        string? OriginalName,
        bool Force,
        HashSet<string> ProvidedStateKeys);

    /// <summary>
    /// Program name shown in usage and messages. Falls back to the historical
    /// <c>jpmanager</c> name so existing docs and aliases stay accurate.
    /// </summary>
    public static string ProgramName()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath))
        {
            var name = Path.GetFileNameWithoutExtension(processPath);
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }

        return ProxyConstants.LegacyCommandName;
    }

    public static int Run() =>
        Run(
            Environment.GetCommandLineArgs().Skip(1).ToArray(),
            ProxyFileContext.Live,
            CliIo.Live);

    /// <param name="programName">Overrides the name shown in usage text; tests pin it.</param>
    /// <param name="startup">Overrides the autostart backend; tests substitute it.</param>
    public static int Run(
        string[] arguments,
        ProxyFileContext context,
        CliIo io,
        string? programName = null,
        IStartupRegistration? startup = null)
    {
        var resolvedProgramName = programName ?? ProgramName();
        var invocation = new ProxyCliInvocation
        {
            Arguments = arguments,
            OptionArguments = [],
            ProgramName = resolvedProgramName,
            Context = context,
            Io = io,
            Startup = startup ?? new StartupRegistration(),
        };

        try
        {
            return Dispatch(invocation);
        }
        catch (ProxyEngineException error)
        {
            invocation.PrintError(error.Message);
            if (error.Usage.Length > 0)
            {
                invocation.PrintError(error.Usage);
            }
            return error.ExitCode;
        }
        catch (Exception error)
        {
            invocation.PrintError(error.Message);
            return 1;
        }
    }

    private static int Dispatch(ProxyCliInvocation invocation)
    {
        var arguments = invocation.Arguments;

        if (arguments.Count == 0)
        {
            throw new ProxyEngineException("A command is required.", GeneralUsage(invocation.ProgramName));
        }

        var commandName = arguments[0];
        if (commandName is "help" or "--help" or "-h")
        {
            invocation.Io.WriteStdout(GeneralUsage(invocation.ProgramName));
            return 0;
        }

        var spec = CommandSpecs.FirstOrDefault(candidate => candidate.Name == commandName);
        if (spec is null)
        {
            throw new ProxyEngineException($"Unknown command \"{commandName}\".", GeneralUsage(invocation.ProgramName));
        }

        var optionArguments = arguments.Skip(1).ToList();
        return spec.Run(invocation with { OptionArguments = optionArguments });
    }

    // MARK: - Command table

    private static readonly CommandSpec[] CommandSpecs =
    [
        new(
            "proxy",
            "Manage saved proxy profiles.",
            ProxyUsageLines,
            invocation => HandleProxyCommand(invocation)),

        new(
            "list",
            "List managed apps and the profile each one matches.",
            programName => [$"{programName} list [--json] [--show-secrets]"],
            invocation => HandleListCommand(invocation)),

        new(
            "set",
            "Apply a saved profile to one app.",
            programName => [$"{programName} set <app> <profile-name>"],
            invocation => HandleSetCommand(invocation)),

        new(
            "unset",
            "Clear an app's proxy settings.",
            programName => [$"{programName} unset <app> [--force]"],
            invocation => HandleUnsetCommand(invocation)),

        new(
            "test",
            "Check whether an app currently carries a profile.",
            programName => [$"{programName} test <app> <profile-name>"],
            invocation => HandleTestCommand(invocation)),

        new(
            "config",
            "Choose an app and a profile interactively.",
            programName => [$"{programName} config"],
            invocation => HandleConfigCommand(invocation)),

        new(
            "shell-init",
            "Print a PowerShell wrapper that applies changes to the current session.",
            programName => [$"{programName} shell-init powershell"],
            invocation => HandleShellInitCommand(invocation)),

        new(
            "shell-apply",
            "Print assignments that apply the current environment proxy to this session.",
            programName => [$"{programName} shell-apply powershell"],
            invocation => HandleShellApplyCommand(invocation)),

        new(
            "login",
            "Enable, disable or report launch at login.",
            programName => [$"{programName} login <enable|disable|status> [--json]"],
            invocation => HandleLoginCommand(invocation)),

        new(
            "gui",
            "Explain how to start the tray application.",
            programName => [$"{programName} gui"],
            invocation => HandleGuiCommand(invocation)),

        new(
            "keys",
            "Print every key the keyboard hook sees, to identify a key that has no name.",
            programName => [$"{programName} keys [--seconds <n>] [--out <file>]"],
            invocation => KeyProbeCli.Run(invocation)),
    ];

    private static string[] ProxyUsageLines(string programName) =>
    [
        $"{programName} proxy",
        $"{programName} proxy add --name <name> [--http-proxy <url>] [--https-proxy <url>] [--socks5-proxy <url>] [--no-proxy <value>] [--force]",
        $"{programName} proxy edit --name <existing-name> [--rename <new-name>] [--http-proxy <url>] [--https-proxy <url>] [--socks5-proxy <url>] [--no-proxy <value>] [--force]",
        $"{programName} proxy remove <name> [--force]",
    ];

    public static string GeneralUsage(string programName)
    {
        var lines = new List<string>
        {
            $"Usage: {programName} <command> [options]",
            "",
            "Commands:",
        };

        foreach (var spec in CommandSpecs)
        {
            lines.Add($"  {spec.Name,-12} {spec.Summary}");
        }

        lines.Add("");
        lines.Add($"Run `{programName} help` for this list. Saved profiles live in %USERPROFILE%\\.jpmanager\\profiles.");
        return string.Join("\n", lines) + "\n";
    }

    // MARK: - proxy

    private static int HandleProxyCommand(ProxyCliInvocation invocation)
    {
        var optionArguments = invocation.OptionArguments;

        if (optionArguments.Count == 0)
        {
            return RunInteractiveProxyBrowser(invocation);
        }

        switch (optionArguments[0])
        {
            case "add":
                return HandleProxyAdd(invocation with { OptionArguments = optionArguments.Skip(1).ToList() });

            case "edit":
                return HandleProxyEdit(invocation with { OptionArguments = optionArguments.Skip(1).ToList() });

            case "remove":
                return HandleProxyRemove(invocation with { OptionArguments = optionArguments.Skip(1).ToList() });

            default:
                throw new ProxyEngineException(
                    $"Unknown proxy action \"{optionArguments[0]}\".",
                    GeneralUsage(invocation.ProgramName) + "\n"
                    + string.Join("\n", ProxyUsageLines(invocation.ProgramName)));
        }
    }

    private static int HandleProxyAdd(ProxyCliInvocation invocation)
    {
        var options = ParseWriteOptions(invocation.OptionArguments, requireName: false);
        if (options.Profile.Name.Length == 0)
        {
            throw new ProxyEngineException("Missing --name for `proxy add`.");
        }

        var saved = RunProfileSave(invocation, options, allowOverwrite: options.Force, existingName: null);
        return saved is null ? 1 : invocation.Print($"Saved proxy profile \"{saved.Name}\".");
    }

    private static int HandleProxyEdit(ProxyCliInvocation invocation)
    {
        var options = ParseWriteOptions(invocation.OptionArguments, requireName: true);
        if (options.OriginalName is null)
        {
            throw new ProxyEngineException("Missing --name for `proxy edit`.");
        }

        return RunProfileEdit(invocation, options, allowOverwrite: options.Force);
    }

    private static int RunProfileEdit(ProxyCliInvocation invocation, WriteOptions options, bool allowOverwrite)
    {
        var context = invocation.Context;
        var profiles = ProfileStore.EnsureStore(context);
        var existing = ProfileStore.FindProfileByName(profiles, options.OriginalName!)
            ?? throw new ProxyEngineException($"Proxy profile \"{options.OriginalName}\" does not exist.");

        // Only the flags the user actually passed are applied, so an edit never
        // blanks a field that was left out (the `hasOwnProperty` semantics the JS
        // original had).
        var updates = new ProfileStore.ProxyProfileUpdates
        {
            Name = options.Rename ?? options.Profile.Name,
            HttpProxy = options.ProvidedStateKeys.Contains("http_proxy") ? options.Profile.State.HttpProxy : null,
            HttpsProxy = options.ProvidedStateKeys.Contains("https_proxy") ? options.Profile.State.HttpsProxy : null,
            Socks5Proxy = options.ProvidedStateKeys.Contains("socks5_proxy") ? options.Profile.State.Socks5Proxy : null,
            NoProxy = options.ProvidedStateKeys.Contains("no_proxy") ? options.Profile.State.NoProxy : null,
        };

        try
        {
            var saved = ProfileStore.EditProxyProfile(
                existing.Name,
                updates,
                context,
                allowOverwrite);
            return invocation.Print($"Saved proxy profile \"{saved.Name}\".");
        }
        catch (ProxyEngineException error) when (!allowOverwrite && error.Message.Contains("already exists", StringComparison.Ordinal))
        {
            if (!ConfirmOverwrite(invocation, error.Message))
            {
                invocation.PrintError("Aborted.");
                return 1;
            }

            var saved = ProfileStore.EditProxyProfile(existing.Name, updates, context, allowOverwrite: true);
            return invocation.Print($"Saved proxy profile \"{saved.Name}\".");
        }
    }

    private static int HandleProxyRemove(ProxyCliInvocation invocation)
    {
        var force = false;
        var names = new List<string>();

        foreach (var argument in invocation.OptionArguments)
        {
            if (argument == "--force")
            {
                force = true;
            }
            else if (argument.StartsWith('-'))
            {
                throw new ProxyEngineException($"Unknown option(s): {argument}");
            }
            else
            {
                names.Add(argument);
            }
        }

        if (names.Count == 0)
        {
            throw new ProxyEngineException("Missing profile name for `proxy remove`.");
        }

        var profileName = names[0];

        if (!force)
        {
            if (!invocation.Io.StdinIsTty())
            {
                throw new ProxyEngineException(
                    $"Refusing to remove proxy profile \"{profileName}\" without confirmation. "
                    + "Re-run with --force.");
            }

            if (!PromptConfirm(invocation, $"Remove proxy profile \"{profileName}\"?"))
            {
                invocation.PrintError("Aborted.");
                return 1;
            }
        }

        var removed = ProfileStore.RemoveProxyProfile(profileName, invocation.Context);
        return invocation.Print($"Removed proxy profile \"{removed.Name}\".");
    }

    private static int RunInteractiveProxyBrowser(ProxyCliInvocation invocation)
    {
        if (!invocation.Io.StdinIsTty())
        {
            throw new ProxyEngineException(
                "`proxy` without arguments needs an interactive terminal. "
                + "Use `proxy add`, `proxy edit` or `proxy remove` instead.");
        }

        var context = invocation.Context;
        var profiles = ProfileStore.EnsureStore(context);

        var items = profiles.Select(stored => ProxyDashboard.RenderProfileLine(stored.Profile)).ToList();
        items.Add("Add one proxy");

        var selection = InteractiveSelect(invocation, "Select a proxy profile:", items);
        if (selection is null)
        {
            return 0;
        }

        if (selection.Value < profiles.Count)
        {
            PrintProxyDetails(invocation, profiles[selection.Value].Profile);
            return 0;
        }

        var name = PromptInput(invocation, "Config name", allowEmpty: false);
        if (name is null)
        {
            invocation.PrintError("Aborted.");
            return 1;
        }

        var httpProxy = PromptInput(invocation, "http_proxy", allowEmpty: true) ?? "";
        var httpsProxy = PromptInput(invocation, "https_proxy", allowEmpty: true) ?? "";
        var socks5Proxy = PromptInput(invocation, "socks5_proxy", allowEmpty: true) ?? "";
        var noProxy = PromptInput(invocation, "no_proxy", allowEmpty: true) ?? "";

        var profile = new ProxyProfile
        {
            Name = name,
            State = new ProxyState
            {
                HttpProxy = httpProxy,
                HttpsProxy = httpsProxy,
                Socks5Proxy = socks5Proxy,
                NoProxy = noProxy,
            },
        };

        var existing = ProfileStore.FindProfileByName(profiles, name);
        var allowOverwrite = false;
        if (existing is not null)
        {
            if (!PromptConfirm(invocation, $"Proxy profile \"{existing.Name}\" already exists. Override it?"))
            {
                invocation.PrintError("Aborted.");
                return 1;
            }
            allowOverwrite = true;
        }

        var saved = ProfileStore.SaveProxyProfile(profile, context, allowOverwrite);
        return invocation.Print($"Saved proxy profile \"{saved.Name}\".");
    }

    /// <summary>
    /// Saves a new profile, offering an interactive override when the name is
    /// taken. Returns null when the user declines.
    /// </summary>
    private static StoredProfile? RunProfileSave(
        ProxyCliInvocation invocation,
        WriteOptions options,
        bool allowOverwrite,
        string? existingName)
    {
        _ = existingName;

        try
        {
            return ProfileStore.SaveProxyProfile(options.Profile, invocation.Context, allowOverwrite);
        }
        catch (ProxyEngineException error) when (!allowOverwrite && error.Message.Contains("already exists", StringComparison.Ordinal))
        {
            if (!invocation.Io.StdinIsTty())
            {
                invocation.PrintError(error.Message);
                return null;
            }

            if (!ConfirmOverwrite(invocation, error.Message))
            {
                invocation.PrintError("Aborted.");
                return null;
            }

            return ProfileStore.SaveProxyProfile(options.Profile, invocation.Context, allowOverwrite: true);
        }
    }

    private static bool ConfirmOverwrite(ProxyCliInvocation invocation, string message) =>
        PromptConfirm(invocation, $"{message} Override it?");

    // MARK: - list

    private static int HandleListCommand(ProxyCliInvocation invocation)
    {
        var asJson = false;
        var showSecrets = false;

        foreach (var argument in invocation.OptionArguments)
        {
            switch (argument)
            {
                case "--json":
                    asJson = true;
                    break;
                case "--show-secrets":
                    showSecrets = true;
                    break;
                default:
                    throw new ProxyEngineException($"Unknown option(s): {argument}");
            }
        }

        var data = ProxyDashboard.Collect(invocation.Context, showSecrets);

        if (asJson)
        {
            invocation.Io.WriteStdout(ProxyDashboard.JsonData(data));
            return 0;
        }

        invocation.Io.WriteStdout(ProxyDashboard.RenderListTable(data.Apps));
        return 0;
    }

    // MARK: - set / unset / test

    private static int HandleSetCommand(ProxyCliInvocation invocation)
    {
        var positional = invocation.OptionArguments.Where(argument => !argument.StartsWith('-')).ToList();
        EnsureNoUnknownOptions(invocation.OptionArguments, positional);

        if (positional.Count < 2)
        {
            throw new ProxyEngineException("Usage: set <app> <profile-name>");
        }

        var result = ProxyOperations.ConfigureAppWithProfile(invocation.Context, positional[0], positional[1]);
        var exitCode = invocation.Print(
            $"Configured {result.Selection.Target.Name} with proxy profile \"{result.Profile.Name}\" in {result.Way}.");

        MaybePrintShellHookHint(invocation, result.Selection);
        return exitCode;
    }

    private static int HandleUnsetCommand(ProxyCliInvocation invocation)
    {
        var force = false;
        var positional = new List<string>();

        foreach (var argument in invocation.OptionArguments)
        {
            if (argument == "--force")
            {
                force = true;
            }
            else if (argument.StartsWith('-'))
            {
                throw new ProxyEngineException($"Unknown option(s): {argument}");
            }
            else
            {
                positional.Add(argument);
            }
        }

        if (positional.Count == 0)
        {
            throw new ProxyEngineException("Usage: unset <app> [--force]");
        }

        // The confirmation is only wired up in a TTY; without one the operation
        // raises the --force instruction instead of silently clearing.
        Func<ProxyState, string, bool>? confirm = invocation.Io.StdinIsTty()
            ? (state, label) => PromptConfirm(
                invocation,
                $"Current {label} proxy settings ({ProxyDisplay.Describe(state)}) do not match any saved profile. Unset anyway?")
            : null;

        var result = ProxyOperations.ClearAppProxy(invocation.Context, positional[0], force, confirm);

        if (result.Aborted)
        {
            invocation.PrintError("Aborted.");
            return 1;
        }

        var exitCode = invocation.Print(
            $"Cleared {result.Selection.Target.Name} proxy settings in {result.Way}.");
        MaybePrintShellHookHint(invocation, result.Selection);
        return exitCode;
    }

    private static int HandleTestCommand(ProxyCliInvocation invocation)
    {
        var positional = invocation.OptionArguments.Where(argument => !argument.StartsWith('-')).ToList();
        EnsureNoUnknownOptions(invocation.OptionArguments, positional);

        if (positional.Count < 2)
        {
            throw new ProxyEngineException("Usage: test <app> <profile-name>");
        }

        var result = ProxyOperations.TestAppProfile(invocation.Context, positional[0], positional[1]);

        if (result.Mismatches.Count == 0)
        {
            return invocation.Print(
                $"OK: {result.Selection.Target.Name} matches proxy profile \"{result.Profile.Name}\" in {result.Way}.");
        }

        invocation.PrintError(
            $"Mismatch: {result.Selection.Target.Name} does not match proxy profile \"{result.Profile.Name}\".");
        foreach (var mismatch in result.Mismatches)
        {
            invocation.PrintError(
                $"  {mismatch.Key.WireName()}: expected {DescribeValue(mismatch.Expected)}, "
                + $"actual {DescribeValue(mismatch.Actual)}");
        }
        return 1;
    }

    private static string DescribeValue(string value) => value.Length == 0 ? "(none)" : value;

    private static void EnsureNoUnknownOptions(IReadOnlyList<string> arguments, IReadOnlyList<string> positional)
    {
        var unknown = arguments.Where(argument => argument.StartsWith('-')).ToList();
        if (unknown.Count > 0)
        {
            throw new ProxyEngineException($"Unknown option(s): {string.Join(", ", unknown)}");
        }
        _ = positional;
    }

    // MARK: - config

    private static int HandleConfigCommand(ProxyCliInvocation invocation)
    {
        if (!invocation.Io.StdinIsTty())
        {
            throw new ProxyEngineException("`config` needs an interactive terminal. Use `set <app> <profile>` instead.");
        }

        var context = invocation.Context;

        while (true)
        {
            // Re-collected every pass so the menu reflects what the last apply did.
            var data = ProxyDashboard.Collect(context);
            var appItems = data.Apps
                .Select(app => $"{app.Name}: {app.ProxyDisplay}")
                .Append("Exit")
                .ToList();

            var appSelection = InteractiveSelect(invocation, "Select an app:", appItems);
            if (appSelection is null || appSelection.Value >= data.Apps.Count)
            {
                return 0;
            }

            if (data.Profiles.Count == 0)
            {
                invocation.PrintError("No saved proxy profiles. Add one with `proxy add --name <name> --http-proxy <url>`.");
                return 1;
            }

            var profileItems = data.Profiles
                .Select(profile => $"{profile.Name}  {profile.ProxyDisplay}")
                .ToList();

            var profileSelection = InteractiveSelect(invocation, "Select a proxy profile:", profileItems);
            if (profileSelection is null)
            {
                continue;
            }

            var app = data.Apps[appSelection.Value];
            var profile = data.Profiles[profileSelection.Value];
            ProxyOperations.ConfigureAppWithProfile(context, app.Name, profile.Name);
            invocation.Print($"Configured {app.Name} with proxy profile \"{profile.Name}\".");
        }
    }

    // MARK: - shell-init / shell-apply

    private static int HandleShellInitCommand(ProxyCliInvocation invocation)
    {
        var shell = invocation.OptionArguments.FirstOrDefault() ?? "";
        if (shell != "powershell")
        {
            invocation.PrintError($"Unknown shell \"{shell}\". Available shells: powershell");
            return 1;
        }

        invocation.Io.WriteStdout(
            ProxyShellCommands.BuildPowerShellShellInitScript(ProxyShellCommands.CurrentInvocationCommand()));
        return 0;
    }

    private static int HandleShellApplyCommand(ProxyCliInvocation invocation)
    {
        var shell = invocation.OptionArguments.FirstOrDefault() ?? "";
        if (shell != "powershell")
        {
            invocation.PrintError($"Unknown shell \"{shell}\". Available shells: powershell");
            return 1;
        }

        var (targets, _) = ProxyTargetLoader.Load(invocation.Context);
        var target = targets.FirstOrDefault(candidate => candidate.Name == "environment");
        if (target is null)
        {
            invocation.PrintError("Target \"environment\" is not available.");
            return 1;
        }

        invocation.Io.WriteStdout(ProxyShellCommands.BuildPowerShellCurrentShellCommands(target.CurrentState()));
        return 0;
    }

    /// <summary>
    /// After changing the shared environment, tells the user how to make it take
    /// effect here and now — running processes keep the environment block they
    /// inherited at launch.
    /// </summary>
    private static void MaybePrintShellHookHint(ProxyCliInvocation invocation, ProxyOperations.AppSelection selection)
    {
        if (!invocation.Io.StdoutIsTty())
        {
            return;
        }

        if (Environment.GetEnvironmentVariable("JPMANAGER_SHELL_HOOK") == "1")
        {
            return;
        }

        if (!selection.Target.Definition.GuardedUnset)
        {
            return;
        }

        invocation.Io.WriteStderr(
            $"\nHint: this session keeps its current environment. Apply it now with\n"
            + $"  Invoke-Expression (& {ProxyConstants.LegacyCommandName} shell-apply powershell)\n"
            + "or open a new terminal.\n");
    }

    // MARK: - login

    private static int HandleLoginCommand(ProxyCliInvocation invocation)
    {
        var action = invocation.OptionArguments.FirstOrDefault(argument => !argument.StartsWith('-')) ?? "";
        var asJson = invocation.OptionArguments.Contains("--json");

        switch (action)
        {
            case "enable":
            case "disable":
            {
                var failure = action == "enable" ? invocation.Startup.Enable() : invocation.Startup.Disable();
                if (failure is not null)
                {
                    invocation.PrintError($"Failed to {action} launch at login: {failure}");
                    return 1;
                }

                return invocation.Print($"Launch at login: {(invocation.Startup.IsEnabled ? "enabled" : "disabled")}.");
            }

            case "status":
            {
                var status = invocation.Startup.IsEnabled ? "enabled" : "disabled";

                if (asJson)
                {
                    invocation.Io.WriteStdout(
                        JsonSerializer.Serialize(new LoginStatusPayload(invocation.Startup.IsEnabled, status)) + "\n");
                    return 0;
                }

                return invocation.Print($"Launch at login: {status}.");
            }

            default:
                throw new ProxyEngineException("Usage: login <enable|disable|status> [--json]");
        }
    }

    private sealed record LoginStatusPayload(
        [property: JsonPropertyName("enabled")] bool Enabled,
        [property: JsonPropertyName("status")] string Status);

    private static int HandleGuiCommand(ProxyCliInvocation invocation) =>
        invocation.Print(
            "The tray application is JWinTool.exe next to this binary.\n"
            + "Start it from the Start menu or the Startup folder entry that `login enable` creates.");

    // MARK: - Option parsing

    private static WriteOptions ParseWriteOptions(IReadOnlyList<string> arguments, bool requireName)
    {
        var profile = new ProxyProfile();
        string? rename = null;
        string? originalName = null;
        var force = false;
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var providedStateKeys = new HashSet<string>(StringComparer.Ordinal);

        string TakeValue(ref int index, string option)
        {
            if (index + 1 >= arguments.Count)
            {
                throw new ProxyEngineException($"Missing value for {option}.");
            }
            index++;
            return arguments[index];
        }

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];

            switch (argument)
            {
                case "--force":
                    force = true;
                    break;

                case "--name":
                {
                    var value = TakeValue(ref index, argument);
                    if (seenKeys.Add("name"))
                    {
                        originalName = value;
                    }
                    profile.Name = originalName ?? value;
                    break;
                }

                case "--rename":
                {
                    var value = TakeValue(ref index, argument);
                    seenKeys.Add("name");
                    rename = value;
                    profile.Name = value;
                    break;
                }

                case "--http-proxy":
                    profile.State.HttpProxy = TakeValue(ref index, argument);
                    providedStateKeys.Add("http_proxy");
                    break;

                case "--https-proxy":
                    profile.State.HttpsProxy = TakeValue(ref index, argument);
                    providedStateKeys.Add("https_proxy");
                    break;

                case "--socks5-proxy":
                    profile.State.Socks5Proxy = TakeValue(ref index, argument);
                    providedStateKeys.Add("socks5_proxy");
                    break;

                case "--no-proxy":
                    profile.State.NoProxy = TakeValue(ref index, argument);
                    providedStateKeys.Add("no_proxy");
                    break;

                default:
                    throw new ProxyEngineException($"Unknown option \"{argument}\".");
            }
        }

        if (requireName && profile.Name.Length == 0 && string.IsNullOrEmpty(originalName))
        {
            throw new ProxyEngineException("Missing --name for `proxy edit`.");
        }

        return new WriteOptions(profile, rename, originalName, force, providedStateKeys);
    }

    // MARK: - Interactive prompts

    private static int? InteractiveSelect(ProxyCliInvocation invocation, string title, IReadOnlyList<string> items)
    {
        if (!invocation.Io.StdinIsTty())
        {
            throw new ProxyEngineException("An interactive terminal is required.");
        }

        invocation.Io.WriteStdout(title + "\n");
        for (var index = 0; index < items.Count; index++)
        {
            invocation.Io.WriteStdout($"  {index + 1}. {items[index]}\n");
        }
        invocation.Io.WriteStdout("  0. Cancel\n");

        while (true)
        {
            invocation.Io.WriteStdout("> ");
            var line = invocation.Io.ReadLine();
            if (line is null)
            {
                return null;
            }

            if (!int.TryParse(line.Trim(), out var choice) || choice < 0 || choice > items.Count)
            {
                invocation.Io.WriteStdout($"Enter a number between 0 and {items.Count}.\n");
                continue;
            }

            return choice == 0 ? null : choice - 1;
        }
    }

    private static string? PromptInput(ProxyCliInvocation invocation, string label, bool allowEmpty)
    {
        while (true)
        {
            invocation.Io.WriteStdout($"{label}: ");
            var line = invocation.Io.ReadLine();
            if (line is null)
            {
                return null;
            }

            var trimmed = line.Trim();
            if (trimmed.Length > 0 || allowEmpty)
            {
                return trimmed;
            }

            invocation.Io.WriteStdout("A value is required.\n");
        }
    }

    private static bool PromptConfirm(ProxyCliInvocation invocation, string question)
    {
        invocation.Io.WriteStdout($"{question} [y/N] ");
        var line = invocation.Io.ReadLine();
        if (line is null)
        {
            return false;
        }

        var answer = line.Trim().ToLowerInvariant();
        return answer is "y" or "yes";
    }

    private static void PrintProxyDetails(ProxyCliInvocation invocation, ProxyProfile profile)
    {
        string Value(string value) => value.Length == 0 ? "-" : value;

        invocation.Io.WriteStdout($"Name:   {profile.Name}\n");
        invocation.Io.WriteStdout($"HTTP:   {Value(profile.State.HttpProxy)}\n");
        invocation.Io.WriteStdout($"HTTPS:  {Value(profile.State.HttpsProxy)}\n");
        invocation.Io.WriteStdout($"SOCKS5: {Value(profile.State.Socks5Proxy)}\n");
    }
}
