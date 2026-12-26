using System.Windows.Forms;

using JWinTool.Core.Features;

namespace JWinTool.App.Features;

/// <summary>
/// Clears the screen: one black curtain per monitor, with all keyboard input
/// swallowed, so the display and keyboard can be wiped without anything reaching
/// a running application.
/// </summary>
internal sealed class CleaningModeController : IDisposable
{
    private readonly KeyboardRouter _router;
    private readonly UiDispatcher _dispatcher;
    private readonly IDisposable _subscription;

    private readonly List<CleaningWindow> _windows = [];

    private HotKeyWindow? _hotKeyWindow;
    private bool _hotKeyRegistered;

    public CleaningModeController(KeyboardRouter router, UiDispatcher dispatcher)
    {
        _router = router;
        _dispatcher = dispatcher;

        // Priority 0: while the curtain is up this runs before the remap, so
        // nothing can synthesize input behind it. The subscription is permanent so
        // that ordering stays fixed, which is why the handler has to carry the gate
        // itself: an unconditional consumer here would swallow every keystroke the
        // moment another feature installed the shared hook.
        _subscription = router.Subscribe(
            "cleaning-mode",
            KeyboardRouter.CleaningPriority,
            CleaningInputPolicy.Handler(() => IsRunning));

        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public event Action<bool>? IsRunningChanged;

    public bool IsRunning { get; private set; }

    /// <summary>Whether the non-hook exit hotkey is available.</summary>
    public bool IsExitHotKeyAvailable => _hotKeyRegistered;

    public void Start()
    {
        if (IsRunning)
        {
            BringControlWindowToFront();
            return;
        }

        if (!_router.IsRunning && !_router.Start())
        {
            throw new InvalidOperationException(
                $"The keyboard hook could not be installed: {_router.Failure ?? "unknown reason"}");
        }

        RebuildWindows();
        RegisterExitHotKey();

        IsRunning = true;
        IsRunningChanged?.Invoke(true);
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        // Closed before the curtains go away, so the gate and a visible curtain
        // always flip together; the other order leaves a gap where a keystroke is
        // swallowed with nothing on screen.
        IsRunning = false;

        UnregisterExitHotKey();

        foreach (var window in _windows)
        {
            window.Close();
            window.Dispose();
        }
        _windows.Clear();

        IsRunningChanged?.Invoke(false);
    }

    public void Dispose()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        Stop();
        _subscription.Dispose();
    }

    private void RebuildWindows()
    {
        foreach (var window in _windows)
        {
            window.Close();
            window.Dispose();
        }
        _windows.Clear();

        var plan = CleaningOverlayPlan.Build(ReadMonitors());

        foreach (var overlay in plan)
        {
            var window = new CleaningWindow(overlay.Bounds, overlay.ShowsExitButton, Stop);
            window.Show();
            window.TopMost = true;
            _windows.Add(window);
        }

        BringControlWindowToFront();
    }

    /// <summary>
    /// A physical-pixel snapshot of every screen. <c>Screen.Bounds</c> is used
    /// rather than <c>WorkingArea</c> because the taskbar must be covered as well.
    /// </summary>
    private static List<MonitorBounds> ReadMonitors() =>
        Screen.AllScreens
            .Select(screen => new MonitorBounds(
                screen.Bounds.Left,
                screen.Bounds.Top,
                screen.Bounds.Width,
                screen.Bounds.Height,
                screen.Primary))
            .ToList();

    private void BringControlWindowToFront()
    {
        var control = _windows.FirstOrDefault(window => window.ShowsExitButton) ?? _windows.FirstOrDefault();
        if (control is null)
        {
            return;
        }

        control.Activate();
        control.TopMost = true;
        control.BringToFront();
        control.Focus();
    }

    /// <summary>
    /// The hotkey is the exit that does not depend on the keyboard hook: if the
    /// hook has been silently removed, or a modal dialog has eaten the click, the
    /// user can still get out.
    /// </summary>
    private void RegisterExitHotKey()
    {
        _hotKeyWindow ??= new HotKeyWindow(Stop);
        _hotKeyRegistered = _hotKeyWindow.Register();
    }

    private void UnregisterExitHotKey()
    {
        if (_hotKeyWindow is null)
        {
            return;
        }

        _hotKeyWindow.Dispose();
        _hotKeyWindow = null;
        _hotKeyRegistered = false;
    }

    /// <summary>
    /// Rebuilds the curtains when a display is added, removed or reconfigured —
    /// including mid-session, so hot-plugging a monitor does not leave it
    /// uncovered.
    /// </summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // SystemEvents raises this from its own pump thread; windows must be
        // touched on the UI thread.
        _dispatcher.Post(() =>
        {
            if (IsRunning)
            {
                RebuildWindows();
            }
        });
    }
}
