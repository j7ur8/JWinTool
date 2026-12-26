namespace JWinTool.Core.Proxy;

/// <summary>
/// PowerShell integration helpers (<c>shell-init</c>/<c>shell-apply</c>), the
/// Windows counterpart of jpmanager's zsh helpers.
/// </summary>
public static class ProxyShellCommands
{
    /// <summary>
    /// The environment-shaped variable names this tool manages. Windows
    /// environment variables are case-insensitive, so the lowercase spellings the
    /// zsh build also wrote cannot exist alongside the uppercase ones.
    /// </summary>
    public static readonly string[] ShellProxyKeys = UserEnvVars.ManagedNames;

    public static string ShellQuote(string value) => "'" + value.Replace("'", "''") + "'";

    /// <summary>
    /// Absolute path of the running CLI binary, used by the generated shell
    /// wrapper.
    /// </summary>
    public static string CurrentInvocationCommand()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath))
        {
            return ShellQuote(processPath);
        }

        var argv0 = Environment.GetCommandLineArgs().FirstOrDefault();
        if (string.IsNullOrEmpty(argv0))
        {
            return ShellQuote(ProxyConstants.LegacyCommandName);
        }

        var resolved = Path.IsPathRooted(argv0) ? argv0 : Path.Combine(Directory.GetCurrentDirectory(), argv0);
        return File.Exists(resolved)
            ? ShellQuote(resolved)
            : ShellQuote(ProxyConstants.LegacyCommandName);
    }

    /// <summary>
    /// The assignments that reproduce <paramref name="state"/> in the current
    /// session, for <c>Invoke-Expression (&amp; jp shell-apply powershell)</c>.
    /// </summary>
    public static string BuildPowerShellCurrentShellCommands(ProxyState state)
    {
        var https = state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy;

        (string Name, string Value)[] entries =
        [
            (UserEnvVars.HttpProxyName, state.HttpProxy),
            (UserEnvVars.HttpsProxyName, https),
            (UserEnvVars.AllProxyName, state.Socks5Proxy),
            (UserEnvVars.NoProxyName, state.NoProxy),
        ];

        return string.Join("\n", entries.Select(entry => entry.Value.Length == 0
            ? $"Remove-Item Env:{entry.Name} -ErrorAction SilentlyContinue"
            : $"$env:{entry.Name} = {ShellQuote(entry.Value)}")) + "\n";
    }

    /// <summary>
    /// A PowerShell function that wraps the CLI and re-applies the environment to
    /// the live session after <c>set environment</c> / <c>unset environment</c>,
    /// so the change does not require opening a new terminal.
    /// </summary>
    public static string BuildPowerShellShellInitScript(string invocationCommand)
    {
        string[] lines =
        [
            "function jpmanager {",
            "  $env:JPMANAGER_SHELL_HOOK = '1'",
            $"  & {invocationCommand} @args",
            "  $exitCode = $LASTEXITCODE",
            "  Remove-Item Env:JPMANAGER_SHELL_HOOK -ErrorAction SilentlyContinue",
            "  if ($exitCode -eq 0 -and $args.Count -ge 2 -and $args[1] -eq 'environment') {",
            "    if ($args[0] -eq 'set' -or $args[0] -eq 'unset') {",
            $"      Invoke-Expression (& {invocationCommand} shell-apply powershell)",
            "    }",
            "  }",
            "  return $exitCode",
            "}",
            "",
        ];

        return string.Join("\n", lines);
    }
}

/// <summary>
/// Per-user autostart, the Windows equivalent of macOS's <c>SMAppService</c>.
/// Behind an interface so the CLI can be driven in tests without touching the
/// real <c>HKCU</c> Run key.
/// </summary>
public interface IStartupRegistration
{
    bool IsEnabled { get; }

    /// <summary>Returns null on success, or a message describing the failure.</summary>
    string? Enable();

    /// <summary>Returns null on success, or a message describing the failure.</summary>
    string? Disable();
}

/// <summary>
/// Uses <c>HKCU\...\CurrentVersion\Run</c>, which needs no elevation.
/// </summary>
public sealed class StartupRegistration : IStartupRegistration
{
    public const string ValueName = "JWinTool";

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>
    /// Where Task Manager records that the user switched a startup entry off.
    /// The Run value is left in place, so checking the key alone would report a
    /// disabled entry as enabled.
    /// </summary>
    private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>First byte 0x02 means enabled, 0x03 means disabled by the user.</summary>
    private const byte StartupDisabledMarker = 0x03;

    /// <summary>The tray executable that should be launched at logon.</summary>
    public static string TrayExecutablePath =>
        Path.Combine(AppContext.BaseDirectory, "JWinTool.exe");

    public static string Command => $"\"{TrayExecutablePath}\"";

    public bool IsEnabled
    {
        get
        {
            using var runKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (runKey?.GetValue(ValueName) is not string value || value.Length == 0)
            {
                return false;
            }

            using var approvedKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ApprovedKeyPath);
            if (approvedKey?.GetValue(ValueName) is byte[] { Length: > 0 } approved
                && approved[0] == StartupDisabledMarker)
            {
                return false;
            }

            return true;
        }
    }

    public string? Enable()
    {
        if (!File.Exists(TrayExecutablePath))
        {
            return $"Expected the tray application at {TrayExecutablePath}, but it is not there.";
        }

        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath);
            key.SetValue(ValueName, Command, Microsoft.Win32.RegistryValueKind.String);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            return error.Message;
        }

        return null;
    }

    public string? Disable()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            return error.Message;
        }

        return null;
    }

    public string StatusText() => IsEnabled ? "enabled" : "disabled";
}
