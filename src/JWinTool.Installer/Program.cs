using JWinTool.Core.Installer;

namespace JWinTool.Installer;

/// <summary>
/// Entry points: (no argument) the interactive install, <c>--uninstall</c>,
/// and <c>--selftest</c> (exit code only — the build checks the embedded
/// payload made it into the single-file exe). Both main flows accept
/// <c>/quiet</c> to skip every prompt; errors still surface in a message box.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var quiet = Has(args, "/quiet", "--quiet");

        if (Has(args, "--selftest"))
        {
            return Payload.IsEmbedded ? 0 : 1;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        try
        {
            var context = SetupFlow.CreateContext();

            if (Has(args, "--uninstall"))
            {
                return SetupFlow.RunUninstall(context, quiet) ? 0 : 2;
            }

            if (quiet)
            {
                // Silent install: no overwrite prompt, close a running
                // instance without asking. For scripts and CI; the ordinary
                // double-click path is below.
                var tray = new TrayAppInstance();
                if (tray.IsRunning)
                {
                    tray.CloseRunningInstances(TimeSpan.FromSeconds(3));
                }

                var operations = context.Operations;
                operations.Install(InstallOperations.DefaultTargetDirectory, SetupFlow.SetupVersion);
                return 0;
            }

            var reinstalling = new InstallationDetector(context.Registry).Detect() is not null;
            if (reinstalling && !SetupFlow.ConfirmOverwrite(context))
            {
                return 2;
            }

            if (!SetupFlow.ConfirmClosingRunningInstance())
            {
                return 2;
            }

            var form = new SetupForm(
                context.Operations,
                InstallOperations.DefaultTargetDirectory,
                reinstalling);
            Application.Run(form);
            return form.ExitCode;
        }
        catch (Exception error)
        {
            var message = error is InstallerException ? error.Message : error.ToString();
            MessageBox.Show(message, SetupFlow.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static bool Has(string[] args, params string[] names) =>
        names.Any(name => args.Contains(name));
}
