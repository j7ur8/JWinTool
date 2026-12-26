using System.Drawing;
using System.Windows.Forms;

using JWinTool.Core.Features;

namespace JWinTool.App.Features;

/// <summary>
/// A black, borderless, always-on-top curtain covering one monitor.
/// </summary>
internal sealed class CleaningWindow : Form
{
    private readonly Action _onExit;

    public CleaningWindow(MonitorBounds bounds, bool showsExitButton, Action onExit)
    {
        _onExit = onExit;
        ShowsExitButton = showsExitButton;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        // The full monitor rectangle, not the work area: the taskbar has to be
        // covered too.
        Bounds = new Rectangle(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        TopMost = true;
        KeyPreview = false;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = false;
        Text = "JWinTool";
        Cursor = Cursors.Default;

        if (showsExitButton)
        {
            Controls.Add(BuildExitButton());
        }
    }

    public bool ShowsExitButton { get; }

    /// <summary>Raised on window messages; used to keep the curtain unclosable.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason is CloseReason.UserClosing or CloseReason.ApplicationExitCall)
        {
            // Only the controller takes the curtains down.
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);
    }

    private Button BuildExitButton()
    {
        var fontFamily = (SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont).FontFamily;

        var button = new Button
        {
            Text = "Restore System",
            AutoSize = false,
            Size = new Size(260, 74),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.Black,
            ForeColor = Color.White,
            Font = new Font(fontFamily, 18f, FontStyle.Bold),
            TabStop = false,
            Anchor = AnchorStyles.None,
        };

        button.FlatAppearance.BorderColor = Color.FromArgb(102, 255, 255, 255);
        button.FlatAppearance.BorderSize = 1;
        button.Click += (_, _) => _onExit();

        // Centred by hand: a borderless, fixed-size window has no layout to
        // inherit and anchoring alone would leave it top-left.
        button.Location = new Point(
            Math.Max(0, (ClientSize.Width - button.Width) / 2),
            Math.Max(0, (ClientSize.Height - button.Height) / 2));

        return button;
    }
}
