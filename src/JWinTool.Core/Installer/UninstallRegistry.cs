using Microsoft.Win32;

namespace JWinTool.Core.Installer;

/// <summary>
/// What "installed" means for JWinTool: an entry under the machine-wide
/// Uninstall key, which is what Settings → Apps and the classic Control Panel
/// read.
/// </summary>
public sealed record InstalledProduct
{
    public required string InstallLocation { get; init; }

    public required string Version { get; init; }

    /// <summary>The quoted command line Programs &amp; Features would run.</summary>
    public required string UninstallCommand { get; init; }
}

/// <summary>
/// Behind an interface so the install and uninstall flows run in tests without
/// touching <c>HKLM</c>.
/// </summary>
public interface IUninstallRegistry
{
    /// <summary>The registered product, or null when JWinTool is not installed.</summary>
    InstalledProduct? Read();

    /// <summary>Writes or overwrites the entry.</summary>
    void Write(InstalledProduct product, long estimatedSizeKilobytes);

    /// <summary>Removes the entry; a missing entry is not an error.</summary>
    void Delete();
}

/// <summary>
/// The machine-wide <c>HKLM\...\CurrentVersion\Uninstall\JWinTool</c> entry.
/// Writes need elevation, which the setup executable's manifest requests.
/// </summary>
/// <remarks>
/// The root key is a constructor parameter so tests can exercise the same code
/// against a scratch key instead of the real machine hive.
/// </remarks>
public sealed class UninstallRegistryStore : IUninstallRegistry
{
    public const string KeyName = "JWinTool";

    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + KeyName;

    private readonly RegistryKey _root;

    public UninstallRegistryStore(RegistryKey root) => _root = root;

    public InstalledProduct? Read()
    {
        using var key = _root.OpenSubKey(KeyPath);
        if (key?.GetValue("InstallLocation") is not string location || location.Length == 0)
        {
            return null;
        }

        return new InstalledProduct
        {
            InstallLocation = location,
            Version = key.GetValue("DisplayVersion") as string ?? "unknown",
            UninstallCommand = key.GetValue("UninstallString") as string ?? "",
        };
    }

    public void Write(InstalledProduct product, long estimatedSizeKilobytes)
    {
        using var key = _root.CreateSubKey(KeyPath, writable: true);
        key.SetValue("DisplayName", "JWinTool", RegistryValueKind.String);
        key.SetValue("DisplayVersion", product.Version, RegistryValueKind.String);
        key.SetValue("Publisher", "j7ur8", RegistryValueKind.String);
        key.SetValue("InstallLocation", product.InstallLocation, RegistryValueKind.String);
        key.SetValue("DisplayIcon", Path.Combine(product.InstallLocation, "JWinTool.exe") + ",0", RegistryValueKind.String);
        key.SetValue("UninstallString", product.UninstallCommand, RegistryValueKind.String);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        // EstimatedSize is a DWORD in kilobytes; a payload large enough to
        // overflow int would be far past any disk that can host it anyway.
        key.SetValue("EstimatedSize", (int)Math.Min(estimatedSizeKilobytes, int.MaxValue), RegistryValueKind.DWord);
    }

    public void Delete()
    {
        _root.DeleteSubKeyTree(KeyPath, throwOnMissingSubKey: false);
    }
}
