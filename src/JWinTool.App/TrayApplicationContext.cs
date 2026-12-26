using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

using JWinTool.App.Features;
using JWinTool.App.Menu;
using JWinTool.Core.Features;
using JWinTool.Core.Installer;
using JWinTool.Core.Proxy;
using JWinTool.Core.Settings;
using JWinTool.Core.Updates;

namespace JWinTool.App;

/// <summary>
/// The tray application: one notification-area icon whose menu is rebuilt every
/// time it opens, so the disk is the source of truth and nothing is cached. This
/// mirrors the macOS status item's <c>menuNeedsUpdate</c> behaviour.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly ProxyFileContext _context = ProxyFileContext.Live;
    private readonly IStartupRegistration _startup = new StartupRegistration();
    private readonly AppSettingsStore _settingsStore;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu = new();
    private readonly Icon _icon;
    private readonly UiDispatcher _dispatcher = new();
    private readonly KeyboardRouter _keyboardRouter = new();
    private readonly ArrowKeyRemapController _arrowKeys;
    private readonly CleaningModeController _cleaningMode;
    private readonly RemapLayerKey _layerKey;
    private readonly UpdateController _updates;
    private readonly UpdateProxyStore _updateProxyStore;

    /// <summary>
    /// Set when the settings file names a layer key this build does not know, so the tray
    /// tooltip can say which one is in use instead of the remap looking broken.
    /// </summary>
    private readonly string? _layerKeyNotice;

    private AppSettings _settings;
    private ProfileForm? _profileForm;
    private UpdateProxyForm? _updateProxyForm;

    public TrayApplicationContext()
    {
        _settingsStore = new AppSettingsStore(_context);
        _settings = _settingsStore.Load();

        var layerKeyRecognised = RemapLayerKeys.TryParse(_settings.RemapLayerKey, out var configuredLayerKey);
        _layerKey = layerKeyRecognised ? configuredLayerKey : RemapLayerKeys.Default;
        _layerKeyNotice = layerKeyRecognised
            ? null
            : $"The settings file asks for \"{_settings.RemapLayerKey}\", which is not a key this "
                + $"build knows, so {_layerKey.DisplayName} is in use.";

        _icon = TrayIconFactory.Create();
        _arrowKeys = new ArrowKeyRemapController(
            _keyboardRouter,
            _layerKey,
            new ArrowKeyMappingOptions(_settings.UseControlForWordJump));
        _arrowKeys.RemapSkippedForElevatedWindow += OnRemapSkippedForElevatedWindow;
        _cleaningMode = new CleaningModeController(_keyboardRouter, _dispatcher);

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Visible = true,
            Text = "JWinTool",
            ContextMenuStrip = _menu,
        };

        // Opening rebuilds the menu, so the rows always reflect what is on disk.
        _menu.Opening += (_, _) => BuildMenu();

        // WinForms opens a tray menu with its bottom-right corner on the cursor,
        // so it spreads to the left of the pointer. Opened is the last step of
        // the show, which makes it the place to move the menu to the right.
        _menu.Opened += (_, _) => PlaceMenuBesideCursor();

        _ = new TaskbarRestartWatcher(ReAddIcon);

        _updateProxyStore = new UpdateProxyStore(_context);
        _updates = new UpdateController(
            _dispatcher,
            _context,
            () => _cleaningMode.IsRunning,
            ShowMessage,
            ConfirmInstallUpdate,
            LaunchInstaller);

        RestoreSavedToggles();
        BuildMenu();

        // Housekeeping for update downloads left behind by an earlier run that
        // never finished (the installer that started is not deleted here).
        _ = Task.Run(() => UpdateDownloader.CleanStaleDirectories());

        // Reading last, so the window is on screen before a check can prompt.
        _updates.ScheduleStartupCheck();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _updates.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _icon.Dispose();
            _menu.Dispose();
            _cleaningMode.Dispose();
            _arrowKeys.Dispose();
            _keyboardRouter.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// The notification area is owned by explorer.exe; if it restarts, every icon
    /// registered with it is destroyed and must be re-added. NotifyIcon does not
    /// do this on its own, so without it the icon silently disappears.
    /// </summary>
    private void ReAddIcon()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Visible = true;
    }

    /// <summary>The remap's name in the menu, taken from the layer key it is armed by.</summary>
    private string RemapLabel => ArrowKeyMapping.Label(_layerKey);

    /// <summary>
    /// Re-applies the saved toggles at launch. A feature whose hook cannot be
    /// installed stays off rather than reporting itself as on.
    /// </summary>
    private void RestoreSavedToggles()
    {
        if (!_settings.ArrowKeyRemapEnabled)
        {
            return;
        }

        if (_arrowKeys.SetEnabled(true))
        {
            return;
        }

        _settings = _settings with { ArrowKeyRemapEnabled = false };
        _settingsStore.Save(_settings);
        ShowMessage(
            RemapLabel,
            $"The keyboard hook could not be installed: {_keyboardRouter.Failure ?? "unknown reason"}."
            + "\n\nThe remap stays off.",
            MessageBoxIcon.Warning);
    }

    // MARK: - Menu construction

    private void BuildMenu()
    {
        _menu.Items.Clear();

        _menu.Items.Add(BuildItem("Clear Screen", StartCleaningMode));
        _menu.Items.Add(BuildArrowKeyItem());
        _menu.Items.Add(new ToolStripSeparator());

        var data = ProxyDashboard.Collect(_context);
        _menu.Items.Add(BuildManagedAppsMenu(data));
        _menu.Items.Add(BuildProfilesMenu(data.Profiles));
        _menu.Items.Add(BuildItem("Add Profile…", () => OpenProfileForm(null)));

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(BuildLaunchAtLoginItem());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(BuildItem("Check for Updates…", _updates.CheckNow));
        _menu.Items.Add(BuildItem("Proxies…", OpenUpdateProxyForm));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(BuildItem("Quit", Quit));
    }

    private ToolStripMenuItem BuildArrowKeyItem()
    {
        var active = _arrowKeys.IsEnabled && _keyboardRouter.IsRunning;
        var tooltip = active ? ArrowKeyMapping.Describe(_layerKey, _arrowKeys.Options) : "The remap is off.";

        if (active && _layerKeyNotice is not null)
        {
            tooltip += $" {_layerKeyNotice}";
        }

        // A rejected SendInput consumes the keystroke without replacing it, which
        // the user experiences as "the layer key and I does nothing at all" — so say it
        // happened.
        if (active && _arrowKeys.InjectionFailureCount > 0)
        {
            tooltip += $" {_arrowKeys.InjectionFailureCount} keystrokes were consumed without a "
                + "replacement reaching the application.";
        }

        var item = new ToolStripMenuItem(RemapLabel)
        {
            Checked = active,
            ToolTipText = tooltip,
        };

        item.Click += (_, _) => WithErrorReport(RemapLabel, ToggleArrowKeyRemap);
        return item;
    }

    private ToolStripMenuItem BuildItem(string text, Action onClick)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => WithErrorReport(text, onClick);
        return item;
    }

    private ToolStripMenuItem BuildManagedAppsMenu(ProxyDashboard.DashboardData data)
    {
        var root = new ToolStripMenuItem("Managed Apps");
        if (data.Apps.Count == 0)
        {
            root.DropDownItems.Add(new ToolStripMenuItem("(no targets available)") { Enabled = false });
            return root;
        }

        foreach (var app in data.Apps)
        {
            var appItem = new ToolStripMenuItem($"{app.Name}: {app.Alias}");

            appItem.DropDownItems.Add(new ToolStripMenuItem($"Method: {app.Method.Label}") { Enabled = false });
            appItem.DropDownItems.Add(new ToolStripMenuItem($"Current: {app.ProxyDisplay}") { Enabled = false });
            if (app.UsedBy.Count > 0)
            {
                appItem.DropDownItems.Add(
                    new ToolStripMenuItem($"Used by: {string.Join(", ", app.UsedBy)}") { Enabled = false });
            }

            appItem.DropDownItems.Add(new ToolStripSeparator());

            foreach (var profile in data.Profiles)
            {
                var profileItem = new ToolStripMenuItem(profile.Name)
                {
                    Checked = app.MatchedProfileName == profile.Name,
                };
                var appName = app.Name;
                var profileName = profile.Name;
                profileItem.Click += (_, _) => WithErrorReportOffUi(
                    $"set {appName} {profileName}",
                    () => ApplyProfile(appName, profileName));
                appItem.DropDownItems.Add(profileItem);
            }

            if (data.Profiles.Count > 0)
            {
                appItem.DropDownItems.Add(new ToolStripSeparator());
            }

            var noneItem = new ToolStripMenuItem("None") { Checked = app.Alias == "None" };
            var name = app.Name;
            noneItem.Click += (_, _) => WithErrorReportOffUi($"unset {name}", () => ClearApp(name));
            appItem.DropDownItems.Add(noneItem);

            root.DropDownItems.Add(appItem);
        }

        return root;
    }

    private ToolStripMenuItem BuildProfilesMenu(IReadOnlyList<ProxyDashboard.DashboardProfile> profiles)
    {
        var root = new ToolStripMenuItem("Profiles");
        if (profiles.Count == 0)
        {
            root.DropDownItems.Add(new ToolStripMenuItem("(no saved profiles)") { Enabled = false });
            return root;
        }

        foreach (var profile in profiles)
        {
            var profileItem = new ToolStripMenuItem(profile.Name);

            profileItem.DropDownItems.Add(
                new ToolStripMenuItem($"http_proxy: {OrDash(profile.HttpProxy)}") { Enabled = false });
            profileItem.DropDownItems.Add(
                new ToolStripMenuItem($"https_proxy: {OrDash(profile.HttpsProxy)}") { Enabled = false });
            profileItem.DropDownItems.Add(
                new ToolStripMenuItem($"socks5_proxy: {OrDash(profile.Socks5Proxy)}") { Enabled = false });
            profileItem.DropDownItems.Add(
                new ToolStripMenuItem($"no_proxy: {OrDash(profile.NoProxy)}") { Enabled = false });

            profileItem.DropDownItems.Add(new ToolStripSeparator());

            var profileName = profile.Name;
            var editItem = new ToolStripMenuItem("Edit…");
            editItem.Click += (_, _) => WithErrorReport($"edit {profileName}", () => OpenProfileForm(profileName));
            profileItem.DropDownItems.Add(editItem);

            root.DropDownItems.Add(profileItem);
        }

        return root;
    }

    private ToolStripMenuItem BuildLaunchAtLoginItem()
    {
        var item = new ToolStripMenuItem("Launch at Login") { Checked = _startup.IsEnabled };
        item.Click += (_, _) => WithErrorReport("Launch at Login", ToggleLaunchAtLogin);
        return item;
    }

    private static string OrDash(string value) => value.Length == 0 ? "-" : value;

    /// <summary>
    /// Offers to install the update the check found. Returns true only when the
    /// user picks Install.
    /// </summary>
    /// <remarks>
    /// A TaskDialog rather than MessageBox because the buttons say Install and
    /// Later rather than Yes and No. The target folder comes from the installer's
    /// own constant, so a portable copy is told where it will be installed too.
    /// </remarks>
    private bool ConfirmInstallUpdate(UpdateManifest manifest, UpdateVersion current)
    {
        var page = new TaskDialogPage
        {
            Caption = "Check for Updates",
            Heading = $"JWinTool {manifest.Version} is available.",
            Text = $"You're currently using {current}.\n\n"
                + "Download and install the update now? Windows will ask for administrator permission. "
                + $"The update installs JWinTool into {InstallOperations.DefaultTargetDirectory}.",
            Icon = TaskDialogIcon.Information,
        };
        if (manifest.Notes.Trim().Length > 0)
        {
            page.Expander = new TaskDialogExpander
            {
                Text = manifest.Notes.Trim(),
                Expanded = false,
            };
        }

        var install = new TaskDialogButton("Install", enabled: true, allowCloseDialog: true);
        var later = new TaskDialogButton("Later", enabled: true, allowCloseDialog: true);
        page.Buttons.Add(install);
        page.Buttons.Add(later);
        page.DefaultButton = install;

        return TaskDialog.ShowDialog(page) == install;
    }

    /// <summary>
    /// Starts the downloaded installer elevated through the shell. The installer
    /// asks to close the running tray app; quitting here as well leaves it a
    /// clean close rather than the installer's forced one.
    /// </summary>
    private void LaunchInstaller(string installerPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true,
        });
        Quit();
    }

    private void OpenUpdateProxyForm()
    {
        UpdateProxy? existing = null;
        try
        {
            existing = _updateProxyStore.Load();
        }
        catch (UpdateProxyException error)
        {
            ShowMessage("Update Proxy", error.Message, MessageBoxIcon.Warning);
            return;
        }

        _updateProxyForm ??= new UpdateProxyForm();
        _updateProxyForm.Present(existing, candidate =>
        {
            try
            {
                _updateProxyStore.Save(candidate);
                return null;
            }
            catch (UpdateProxyException error)
            {
                return error.Message;
            }
        });
    }

    /// <summary>
    /// Repositions the open menu next to the cursor, inside the monitor's
    /// working area.
    /// </summary>
    /// <remarks>
    /// The size is measured here rather than read off the menu because the rows
    /// were rebuilt in Opening, after the framework had already placed the menu
    /// with the previous size.
    /// </remarks>
    private void PlaceMenuBesideCursor()
    {
        var cursor = Cursor.Position;
        var size = _menu.GetPreferredSize(Size.Empty);
        var area = Screen.GetWorkingArea(cursor);
        var target = TrayMenuPlacement.Place(
            new ScreenPoint(cursor.X, cursor.Y),
            size.Width,
            size.Height,
            new ScreenRect(area.Left, area.Top, area.Width, area.Height));

        if (target.X != _menu.Left || target.Y != _menu.Top)
        {
            _menu.Location = new Point(target.X, target.Y);
        }
    }

    // MARK: - Actions

    /// <summary>
    /// Restore is by the on-screen button or the Ctrl+Alt+Shift+J hotkey, so the
    /// tray menu is not needed while the curtain is up.
    /// </summary>
    private void StartCleaningMode()
    {
        _cleaningMode.Start();

        if (!_cleaningMode.IsExitHotKeyAvailable)
        {
            // Not fatal — the button still works — but the user should know the
            // hotkey they may expect is not there.
            ShowMessage(
                "Clear Screen",
                $"The screen is covered. Use the Restore System button to exit.\n\n"
                + $"The {GlobalHotKey.ExitHotKeyLabel} exit hotkey could not be registered, most likely "
                + "because another application is already using it.",
                MessageBoxIcon.Information);
        }
    }

    private void ToggleArrowKeyRemap()
    {
        var next = !_arrowKeys.IsEnabled;

        if (next && !_arrowKeys.SetEnabled(true))
        {
            ShowMessage(
                RemapLabel,
                $"The keyboard hook could not be installed: {_keyboardRouter.Failure ?? "unknown reason"}."
                + "\n\nThe remap stays off.",
                MessageBoxIcon.Warning);
        }
        else if (!next)
        {
            _arrowKeys.SetEnabled(false);
        }

        _settings = _settings with { ArrowKeyRemapEnabled = _arrowKeys.IsEnabled };
        _settingsStore.Save(_settings);
        BuildMenu();
    }

    /// <summary>
    /// Arrives on the hook thread, so the dialog is posted to the UI thread: a
    /// blocking call here would stall the hook callback and get the hook removed.
    /// </summary>
    private void OnRemapSkippedForElevatedWindow() =>
        _dispatcher.Post(() => ShowMessage(
            RemapLabel,
            "The focused window belongs to an application running as administrator, so the "
            + "keystroke was passed through unchanged: Windows does not let a normal process "
            + "send input to an elevated window.\n\nRun JWinTool as administrator if you need "
            + "the remap there.",
            MessageBoxIcon.Information));

    private void ApplyProfile(string appName, string profileName) =>
        ProxyOperations.ConfigureAppWithProfile(_context, appName, profileName);

    private void ClearApp(string appName)
    {
        // The menu path always forces: the confirmation exists for the interactive
        // CLI, where an unclear-by-accident `unset` is a real risk.
        ProxyOperations.ClearAppProxy(_context, appName, force: true);
    }

    private void ToggleLaunchAtLogin()
    {
        var currentlyEnabled = _startup.IsEnabled;
        var failure = currentlyEnabled ? _startup.Disable() : _startup.Enable();

        if (failure is not null)
        {
            ShowMessage(
                "Launch at Login",
                $"{failure}\n\nWindows starts the tray application from {StartupRegistration.TrayExecutablePath}, "
                + "so that file has to stay where it is.",
                MessageBoxIcon.Warning);
        }
    }

    private void OpenProfileForm(string? existingName)
    {
        StoredProfile? existing = null;
        if (existingName is not null)
        {
            var profiles = ProfileStore.EnsureStore(_context);
            existing = ProfileStore.FindProfileByName(profiles, existingName)
                ?? throw new ProxyEngineException($"Proxy profile \"{existingName}\" does not exist.");
        }

        _profileForm ??= new ProfileForm();
        var fields = existing is null
            ? new ProfileFields("", "", "", "", "")
            : ProfileFields.FromProfile(existing.Profile);

        _profileForm.Present(fields, candidate =>
        {
            try
            {
                if (existing is null)
                {
                    ProfileStore.SaveProxyProfile(candidate.ToProfile(), _context);
                }
                else
                {
                    ProfileStore.EditProxyProfile(
                        existing.Name,
                        new ProfileStore.ProxyProfileUpdates
                        {
                            Name = candidate.Name,
                            HttpProxy = candidate.HttpProxy,
                            HttpsProxy = candidate.HttpsProxy,
                            Socks5Proxy = candidate.Socks5Proxy,
                            NoProxy = candidate.NoProxy,
                        },
                        _context);
                }

                return null;
            }
            catch (ProxyEngineException error)
            {
                return error.Message;
            }
        });

        BuildMenu();
    }

    /// <summary>
    /// Runs an action and surfaces a failure as a dialog instead of letting it
    /// escape into the WinForms message loop, where it would tear down the tray.
    /// </summary>
    private void WithErrorReport(string description, Action action)
    {
        try
        {
            action();
        }
        catch (ProxyEngineException error)
        {
            ShowMessage(description, error.Message, MessageBoxIcon.Warning);
        }
        catch (Exception error)
        {
            ShowMessage(description, error.Message, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Runs a proxy action on a background thread, reporting failures as a
    /// dialog marshaled back here. Applying or clearing the environment-shaped
    /// targets writes HKCU\Environment and broadcasts WM_SETTINGCHANGE, which
    /// can take seconds against busy windows in the session; inline on the UI
    /// thread that froze the open menu into a black, dead rectangle.
    /// </summary>
    private void WithErrorReportOffUi(string description, Action action)
    {
        Task.Run(() =>
        {
            try
            {
                action();
            }
            catch (ProxyEngineException error)
            {
                _dispatcher.Post(() => ShowMessage(description, error.Message, MessageBoxIcon.Warning));
            }
            catch (Exception error)
            {
                _dispatcher.Post(() => ShowMessage(description, error.Message, MessageBoxIcon.Error));
            }
        });
    }

    private static void ShowMessage(string caption, string text, MessageBoxIcon icon) =>
        MessageBox.Show(text, caption, MessageBoxButtons.OK, icon);

    private void Quit()
    {
        _notifyIcon.Visible = false;
        ExitThread();
    }

    /// <summary>
    /// A hidden message window that listens for the shell's TaskbarCreated
    /// broadcast, which arrives on every top-level window when explorer.exe
    /// restarts.
    /// </summary>
    private sealed class TaskbarRestartWatcher : NativeWindow
    {
        private readonly uint _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        private readonly Action _onRestart;

        public TaskbarRestartWatcher(Action onRestart)
        {
            _onRestart = onRestart;
            CreateHandle(new CreateParams { Caption = "JWinTool.TaskbarRestartWatcher" });
        }

        protected override void WndProc(ref Message message)
        {
            if ((uint)message.Msg == _taskbarCreatedMessage)
            {
                _onRestart();
            }

            base.WndProc(ref message);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint RegisterWindowMessage(string lpString);
    }
}
