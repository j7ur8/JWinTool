using System.Windows.Forms;

namespace JWinTool.App;

internal static class Program
{
    /// <summary>
    /// Per-user, per-session name so a second launch from another session does not
    /// silently do nothing.
    /// </summary>
    private const string SingleInstanceMutexName = @"Local\JWinTool.SingleInstance";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            // A tray application with two icons is a bug, not a feature.
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        using var context = new TrayApplicationContext();
        Application.Run(context);
    }
}
