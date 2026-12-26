using Microsoft.Win32;

using JWinTool.Core.Proxy;

namespace JWinTool.Core.Installer;

/// <summary>
/// Raw access to the per-user Run entry for JWinTool. The tray app's own
/// toggle (<see cref="IStartupRegistration"/>) validates the executable and
/// reports status; the installer instead needs to read a stale path left by a
/// previous install and rewrite or remove it.
/// </summary>
public interface IStartupAutostart
{
    /// <summary>The current Run value, or null when there is no entry.</summary>
    string? CurrentCommand();

    void SetCommand(string command);

    /// <summary>
    /// Removes the Run value and Task Manager's enable/disable marker, so an
    /// uninstall leaves no startup residue behind.
    /// </summary>
    void Remove();
}

/// <summary>
/// Reads and writes <c>HKCU\...\CurrentVersion\Run</c> value
/// <see cref="StartupRegistration.ValueName"/>. Needs no elevation.
/// </summary>
/// <remarks>
/// The root key is a constructor parameter so tests run against a scratch key.
/// </remarks>
public sealed class StartupAutostartStore : IStartupAutostart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private readonly RegistryKey _root;

    public StartupAutostartStore(RegistryKey root) => _root = root;

    public string? CurrentCommand()
    {
        using var key = _root.OpenSubKey(RunKeyPath);
        if (key?.GetValue(StartupRegistration.ValueName) is not string value || value.Length == 0)
        {
            return null;
        }

        return value;
    }

    public void SetCommand(string command)
    {
        using var key = _root.CreateSubKey(RunKeyPath, writable: true);
        key.SetValue(StartupRegistration.ValueName, command, RegistryValueKind.String);
    }

    public void Remove()
    {
        using var runKey = _root.OpenSubKey(RunKeyPath, writable: true);
        runKey?.DeleteValue(StartupRegistration.ValueName, throwOnMissingValue: false);

        using var approvedKey = _root.OpenSubKey(ApprovedKeyPath, writable: true);
        approvedKey?.DeleteValue(StartupRegistration.ValueName, throwOnMissingValue: false);
    }
}
