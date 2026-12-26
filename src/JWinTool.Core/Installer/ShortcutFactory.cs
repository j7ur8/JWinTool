using System.Runtime.InteropServices;

namespace JWinTool.Core.Installer;

/// <summary>Creates Start menu shortcuts without referencing the Shell COM interfaces by hand.</summary>
public interface IShortcutFactory
{
    void Create(string shortcutPath, string targetPath, string description);
}

/// <summary>
/// Drives the <c>WScript.Shell</c> COM object through late binding — the one
/// scriptable way to build a <c>.lnk</c> that keeps Core free of a shell
/// interop dependency.
/// </summary>
public sealed class ShortcutFactory : IShortcutFactory
{
    public void Create(string shortcutPath, string targetPath, string description)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InstallerException("The Windows Script shell is not available, so no shortcut can be created.");

        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(shortcutPath);
            link.TargetPath = targetPath;
            link.WorkingDirectory = Path.GetDirectoryName(targetPath)!;
            link.Description = description;
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
