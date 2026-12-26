using System.Diagnostics;

namespace JWinTool.Core.Installer;

/// <summary>Decides whether JWinTool is installed, and where.</summary>
public sealed class InstallationDetector
{
    private readonly IUninstallRegistry _registry;
    private readonly Func<string> _programFiles;

    public InstallationDetector(IUninstallRegistry registry, Func<string>? programFiles = null)
    {
        _registry = registry;
        _programFiles = programFiles ?? (() => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
    }

    /// <summary>
    /// The registry entry is the source of truth. A leftover folder with no
    /// entry — a hand-deleted key, or a hand-copied folder — still counts, so
    /// the overwrite flow cleans it up instead of layering a second copy.
    /// </summary>
    public InstalledProduct? Detect()
    {
        if (_registry.Read() is { } registered)
        {
            return registered;
        }

        var location = Path.Combine(_programFiles(), InstallOperations.ProductName);
        var trayExecutable = Path.Combine(location, InstallOperations.TrayExecutableName);
        if (!File.Exists(trayExecutable))
        {
            return null;
        }

        var version = FileVersionInfo.GetVersionInfo(trayExecutable);
        return new InstalledProduct
        {
            InstallLocation = location,
            Version = string.IsNullOrEmpty(version.FileVersion) ? "unknown" : version.FileVersion!,
            UninstallCommand = "",
        };
    }
}
