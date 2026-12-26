using System.Drawing;
using System.Windows.Forms;

using JWinTool.Core.Proxy;

namespace JWinTool.App.Menu;

/// <summary>The five editable values, as the form hands them back.</summary>
internal sealed record ProfileFields(
    string Name,
    string HttpProxy,
    string HttpsProxy,
    string Socks5Proxy,
    string NoProxy)
{
    public ProxyProfile ToProfile() => new()
    {
        Name = Name,
        State = new ProxyState
        {
            HttpProxy = HttpProxy,
            HttpsProxy = HttpsProxy,
            Socks5Proxy = Socks5Proxy,
            NoProxy = NoProxy,
        },
    };

    public static ProfileFields FromProfile(ProxyProfile profile) => new(
        profile.Name,
        profile.State.HttpProxy,
        profile.State.HttpsProxy,
        profile.State.Socks5Proxy,
        profile.State.NoProxy);
}

/// <summary>
/// The add/edit profile dialog, the counterpart of the macOS profile form window.
/// It performs no validation itself: it hands the fields to the store and shows
/// whatever message comes back, so the rules live in exactly one place.
/// </summary>
internal sealed class ProfileForm : Form
{
    private readonly TextBox _nameBox = new();
    private readonly TextBox _httpBox = new();
    private readonly TextBox _httpsBox = new();
    private readonly TextBox _socks5Box = new();
    private readonly TextBox _noProxyBox = new();
    private readonly Label _errorLabel = new();

    private Func<ProfileFields, string?> _onSave = _ => null;

    public ProfileForm()
    {
        Text = "Proxy Profile";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        Font = SystemFonts.MessageBoxFont;

        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 7,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(Scaled(12)),
        };
        // The label column hugs its captions, so https_proxy / socks5_proxy fit
        // on one line whatever font size the display scaling produces.
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        AddField(layout, 0, "Name", _nameBox);
        AddField(layout, 1, "http_proxy", _httpBox);
        AddField(layout, 2, "https_proxy", _httpsBox);
        AddField(layout, 3, "socks5_proxy (ALL_PROXY)", _socks5Box);
        AddField(layout, 4, "no_proxy", _noProxyBox);

        _errorLabel.ForeColor = Color.Firebrick;
        _errorLabel.AutoSize = true;
        // Always part of the layout (empty when no error): the reserved line is
        // baked into the computed height, so showing an error never squeezes
        // the other rows.
        layout.Controls.Add(_errorLabel, 1, 5);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            AutoSize = true,
        };

        var saveButton = new Button
        {
            Text = "Save",
            AutoSize = true,
            MinimumSize = new Size(Scaled(84), 0),
            DialogResult = DialogResult.None,
        };
        saveButton.Click += (_, _) => Commit();
        var cancelButton = new Button
        {
            Text = "Cancel",
            AutoSize = true,
            MinimumSize = new Size(Scaled(84), 0),
            DialogResult = DialogResult.Cancel,
        };

        buttons.Controls.Add(saveButton);
        buttons.Controls.Add(cancelButton);
        layout.Controls.Add(buttons, 1, 6);

        Controls.Add(layout);

        // Fixed comfortable width, scaled for the display DPI; the height
        // follows the content, so no row is ever crushed at high font sizes.
        ClientSize = new Size(Scaled(600), layout.GetPreferredSize(Size.Empty).Height);

        AcceptButton = saveButton;
        CancelButton = cancelButton;
    }

    /// <summary>96-DPI design pixels to this display's device pixels.</summary>
    private int Scaled(int pixels) => (int)MathF.Round(pixels * DeviceDpi / 96f);

    /// <summary>
    /// Shows the dialog for the given profile, calling <paramref name="onSave"/>
    /// on Save. A non-null return value is an error to display and the dialog
    /// stays open.
    /// </summary>
    public void Present(ProfileFields fields, Func<ProfileFields, string?> onSave)
    {
        _onSave = onSave;
        _nameBox.Text = fields.Name;
        _httpBox.Text = fields.HttpProxy;
        _httpsBox.Text = fields.HttpsProxy;
        _socks5Box.Text = fields.Socks5Proxy;
        _noProxyBox.Text = fields.NoProxy;
        _errorLabel.Text = string.Empty;
        Text = fields.Name.Length == 0 ? "Add Proxy Profile" : $"Edit Proxy Profile — {fields.Name}";

        ShowDialog();
    }

    public ProfileFields Fields => new(
        _nameBox.Text.Trim(),
        _httpBox.Text.Trim(),
        _httpsBox.Text.Trim(),
        _socks5Box.Text.Trim(),
        _noProxyBox.Text.Trim());

    /// <summary>Drives Save without a real key press, so the flow stays testable.</summary>
    internal bool Commit()
    {
        var error = _onSave(Fields);
        if (error is null)
        {
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }

        _errorLabel.Text = error;
        return false;
    }

    private void AddField(TableLayoutPanel layout, int row, string label, TextBox box)
    {
        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(Scaled(3), Scaled(4), Scaled(3), Scaled(4));
        layout.Controls.Add(
            new Label
            {
                Text = label,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(Scaled(3), Scaled(8), Scaled(3), Scaled(4)),
            },
            0,
            row);
        layout.Controls.Add(box, 1, row);
    }
}
