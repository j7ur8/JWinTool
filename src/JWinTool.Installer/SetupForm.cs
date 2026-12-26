using System.Diagnostics;

using JWinTool.Core.Installer;

namespace JWinTool.Installer;

/// <summary>
/// One window for the whole install: what is about to happen, a progress bar
/// while it happens, and the launch checkbox at the end. Every decision was
/// already made in <see cref="SetupFlow"/> before this window opens — the
/// install starts on its own, the way the user asked for it.
/// </summary>
internal sealed class SetupForm : Form
{
    private readonly InstallOperations _operations;
    private readonly string _version;
    private readonly string _targetDirectory;
    private readonly bool _reinstalling;

    private readonly Label _heading = new();
    private readonly Label _status = new();
    private readonly ProgressBar _progress = new();
    private readonly CheckBox _launch = new();
    private readonly Button _finish = new();

    private bool _settled;

    /// <summary>Exit code for the process: 0 installed, 1 failed.</summary>
    public int ExitCode { get; private set; }

    public SetupForm(InstallOperations operations, string targetDirectory, bool reinstalling)
    {
        _operations = operations;
        _version = SetupFlow.SetupVersion;
        _targetDirectory = targetDirectory;
        _reinstalling = reinstalling;

        Text = SetupFlow.Title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(430, 160);

        _heading.Location = new Point(14, 14);
        _heading.Size = new Size(402, 22);
        _heading.Font = new Font(Font, FontStyle.Bold);
        _heading.Text = reinstalling
            ? $"Reinstalling JWinTool {_version}"
            : $"Installing JWinTool {_version}";

        _status.Location = new Point(14, 44);
        _status.Size = new Size(402, 20);
        _status.ForeColor = SystemColors.GrayText;
        _status.Text = $"To {targetDirectory}";

        _progress.Location = new Point(14, 74);
        _progress.Size = new Size(402, 20);
        _progress.Style = ProgressBarStyle.Marquee;
        _progress.MarqueeAnimationSpeed = 40;

        _launch.Location = new Point(14, 100);
        _launch.Size = new Size(402, 24);
        _launch.Text = "Launch JWinTool";
        _launch.Checked = true;
        _launch.Visible = false;

        _finish.Location = new Point(316, 126);
        _finish.Size = new Size(100, 28);
        _finish.Text = "Finish";
        _finish.Enabled = false;
        _finish.Visible = false;
        _finish.Click += (_, _) => Finish();

        Controls.AddRange([_heading, _status, _progress, _launch, _finish]);
        AcceptButton = _finish;
        Shown += (_, _) => RunInstall();
        FormClosing += (_, args) =>
        {
            if (!_settled)
            {
                args.Cancel = true;
            }
        };
    }

    private void RunInstall()
    {
        Task.Run(() =>
        {
            try
            {
                _operations.Install(_targetDirectory, _version);
                SafeInvoke(InstallSucceeded);
            }
            catch (Exception error)
            {
                SafeInvoke(() => InstallFailed(error));
            }
        });
    }

    private void InstallSucceeded()
    {
        _settled = true;
        _progress.Visible = false;
        _status.ForeColor = SystemColors.ControlText;
        _status.Text = $"Installed to {_targetDirectory}";
        _launch.Visible = true;
        _finish.Visible = true;
        _finish.Enabled = true;
    }

    private void InstallFailed(Exception error)
    {
        _settled = true;
        ExitCode = 1;
        var message = error is InstallerException ? error.Message : error.ToString();
        MessageBox.Show(message, SetupFlow.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        Close();
    }

    private void Finish()
    {
        if (_launch.Checked)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(_targetDirectory, InstallOperations.TrayExecutableName),
                UseShellExecute = true,
            });
        }

        Close();
    }

    private void SafeInvoke(Action action)
    {
        try
        {
            Invoke(action);
        }
        catch (ObjectDisposedException)
        {
            // The window is already gone; nothing to report to.
        }
    }
}
