using System.Diagnostics;
using System.Reflection;

using JWinTool.Core.Installer;

namespace JWinTool.Installer;

/// <summary>
/// The interactive sequences around <see cref="InstallOperations"/>: the
/// overwrite prompt, the running-instance prompt, and the uninstall flow.
/// The window itself only reports progress; every decision happens here.
/// </summary>
internal static class SetupFlow
{
    public const string Title = "JWinTool Setup";

    /// <summary>The installer's own version, i.e. the VERSION file at build time.</summary>
    /// <remarks>
    /// InformationalVersion is <c>1.0.0+&lt;git sha&gt;</c> — the SDK appends the
    /// commit when building inside a repo. The hash is useful in a crash log,
    /// not in "JWinTool 1.0.0 is already installed", so it is trimmed.
    /// </remarks>
    public static string SetupVersion
    {
        get
        {
            var informational = typeof(SetupFlow).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrEmpty(informational))
            {
                return "unknown";
            }

            var cut = informational.IndexOf('+');
            return cut < 0 ? informational : informational[..cut];
        }
    }

    /// <summary>The real seams, wired once and shared by every flow.</summary>
    public static SetupContext CreateContext()
    {
        var selfPath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(selfPath))
        {
            throw new InstallerException("Cannot determine the setup executable's own path.");
        }

        var registry = new UninstallRegistryStore(Microsoft.Win32.Registry.LocalMachine);
        return new SetupContext
        {
            Registry = registry,
            Operations = new InstallOperations(new InstallerServices
            {
                Registry = registry,
                Autostart = new StartupAutostartStore(Microsoft.Win32.Registry.CurrentUser),
                Shortcuts = new ShortcutFactory(),
                ExtractPayload = Payload.Extract,
                SelfExecutablePath = selfPath,
                CommonStartMenuPrograms = () =>
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            }),
        };
    }

    /// <summary>
    /// The pre-flight for installing: asks about an existing installation.
    /// Returns true when setup may proceed, false when the user backed out.
    /// The running-instance check is a separate step so callers decide when to
    /// ask it.
    /// </summary>
    public static bool ConfirmOverwrite(SetupContext context)
    {
        if (new InstallationDetector(context.Registry).Detect() is { } product)
        {
            var overwrite = MessageBox.Show(
                $"JWinTool {product.Version} is already installed.\n\nOverwrite it with version {SetupVersion}?",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (overwrite != DialogResult.Yes)
            {
                // The user declined the overwrite: only a clean uninstall
                // leaves room for this setup.
                if (MessageBox.Show(
                        "Setup only replaces an existing installation. Please uninstall JWinTool first, then run setup again.\n\nUninstall it now?",
                        Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                {
                    return false;
                }

                if (!RunUninstallerAndWait(product))
                {
                    return false;
                }

                if (new InstallationDetector(context.Registry).Detect() is { } leftover)
                {
                    MessageBox.Show(
                        $"JWinTool {leftover.Version} is still registered at {leftover.InstallLocation}. Uninstall it and run setup again.",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// The tray app locks its own executable, so files cannot be replaced
    /// (installed or removed) while it runs.
    /// </summary>
    public static bool ConfirmClosingRunningInstance()
    {
        var tray = new TrayAppInstance();
        if (!tray.IsRunning)
        {
            return true;
        }

        if (MessageBox.Show(
                "JWinTool is running. Close it and continue?",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return false;
        }

        tray.CloseRunningInstances(TimeSpan.FromSeconds(3));
        return true;
    }

    /// <summary>Returns true when the machine no longer has a registered JWinTool.</summary>
    public static bool RunUninstall(SetupContext context, bool quiet)
    {
        var installed = new InstallationDetector(context.Registry).Detect();
        var target = installed?.InstallLocation ?? InstallOperations.DefaultTargetDirectory;

        if (!quiet && MessageBox.Show(
                "Uninstall JWinTool?\n\nYour settings are kept.",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return false;
        }

        if (!ConfirmClosingRunningInstance())
        {
            return false;
        }

        context.Operations.Uninstall(target);

        if (!quiet)
        {
            MessageBox.Show("JWinTool was uninstalled.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        return true;
    }

    private static bool RunUninstallerAndWait(InstalledProduct product)
    {
        if (product.UninstallCommand.Length == 0)
        {
            MessageBox.Show(
                $"No uninstaller is registered. Remove the folder {product.InstallLocation} manually, then run setup again.",
                Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = product.UninstallCommand.Trim('"'),
            UseShellExecute = true,
        });
        process?.WaitForExit();
        return true;
    }
}

/// <summary>The real seams an install or uninstall run against.</summary>
internal sealed record SetupContext
{
    public required IUninstallRegistry Registry { get; init; }

    public required InstallOperations Operations { get; init; }
}
