using System.Drawing;
using System.Windows.Forms;

using JWinTool.Core.Updates;

namespace JWinTool.App.Menu;

/// <summary>
/// The "Update Proxy" dialog, the WinForms counterpart of AI SSH's proxy
/// window: pick a scheme, type <c>host:port</c> or <c>user:pass@host:port</c>,
/// and confirm. It only validates through <see cref="UpdateProxy.TryParse"/>
/// and hands the result back; the caller saves it and shows any error the
/// dialog returns.
/// </summary>
internal sealed class UpdateProxyForm : Form
{
    private readonly ComboBox _schemeBox = new();
    private readonly TextBox _addressBox = new();
    private readonly Label _errorLabel = new();
    private readonly Button _confirmButton = new();
    private readonly Button _cancelButton = new();

    private Func<UpdateProxy?, string?> _onConfirm = _ => null;

    public UpdateProxyForm()
    {
        Text = "Update Proxy";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        Font = SystemFonts.MessageBoxFont;

        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 5,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(Scaled(12)),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var hint = new Label
        {
            Text = "Used only by Check for Updates.\nLeave empty to connect directly.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(Scaled(3), Scaled(3), Scaled(3), Scaled(8)),
        };
        layout.Controls.Add(hint, 0, 0);
        layout.SetColumnSpan(hint, 2);

        _schemeBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _schemeBox.Items.AddRange(UpdateProxy.Schemes);
        _schemeBox.SelectedIndex = 0;
        _schemeBox.Width = Scaled(80);

        _addressBox.Dock = DockStyle.Fill;
        _addressBox.Margin = new Padding(Scaled(3), Scaled(4), Scaled(3), Scaled(4));
        _addressBox.PlaceholderText = "user:pass@host:port";

        var row = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            Dock = DockStyle.Fill,
            WrapContents = false,
            Margin = new Padding(0),
        };
        row.Controls.Add(_schemeBox);
        row.Controls.Add(_addressBox);
        _addressBox.Width = Scaled(300);
        layout.Controls.Add(row, 0, 1);
        layout.SetColumnSpan(row, 2);

        _errorLabel.ForeColor = Color.Firebrick;
        _errorLabel.AutoSize = true;
        _errorLabel.MaximumSize = new Size(Scaled(480), 0);
        layout.Controls.Add(_errorLabel, 0, 2);
        layout.SetColumnSpan(_errorLabel, 2);

        _confirmButton.Text = "Confirm";
        _confirmButton.AutoSize = true;
        _confirmButton.MinimumSize = new Size(Scaled(84), 0);
        _confirmButton.DialogResult = DialogResult.None;
        _confirmButton.Click += (_, _) => Commit();
        _cancelButton.Text = "Cancel";
        _cancelButton.AutoSize = true;
        _cancelButton.MinimumSize = new Size(Scaled(84), 0);
        _cancelButton.DialogResult = DialogResult.Cancel;

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, Scaled(8), 0, 0),
        };
        buttons.Controls.Add(_confirmButton);
        buttons.Controls.Add(_cancelButton);
        layout.Controls.Add(buttons, 0, 3);
        layout.SetColumnSpan(buttons, 2);

        Controls.Add(layout);
        ClientSize = new Size(Scaled(520), layout.GetPreferredSize(Size.Empty).Height);

        AcceptButton = _confirmButton;
        CancelButton = _cancelButton;
    }

    /// <summary>96-DPI design pixels to this display's device pixels.</summary>
    private int Scaled(int pixels) => (int)MathF.Round(pixels * DeviceDpi / 96f);

    /// <summary>
    /// Shows the dialog for the given saved proxy (or <c>null</c>), calling
    /// <paramref name="onConfirm"/> with the parsed value — <c>null</c> when
    /// the address was cleared. A non-null return is an error to display and
    /// the dialog stays open.
    /// </summary>
    public void Present(UpdateProxy? existing, Func<UpdateProxy?, string?> onConfirm)
    {
        _onConfirm = onConfirm;
        _schemeBox.SelectedItem = existing?.Scheme ?? "http";
        _addressBox.Text = existing?.Format() ?? "";
        _errorLabel.Text = "";
        ShowDialog();
    }

    /// <summary>Drives Confirm without a real click, so the flow stays testable.</summary>
    internal bool Commit()
    {
        var text = _addressBox.Text.Trim();
        UpdateProxy? proxy = null;
        if (text.Length > 0)
        {
            var scheme = _schemeBox.SelectedItem as string ?? "http";
            if (!UpdateProxy.TryParse(text, scheme, out proxy, out var error))
            {
                _errorLabel.Text = error ?? "The proxy address is not valid.";
                return false;
            }
        }

        var failure = _onConfirm(proxy);
        if (failure is null)
        {
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }

        _errorLabel.Text = failure;
        return false;
    }
}
