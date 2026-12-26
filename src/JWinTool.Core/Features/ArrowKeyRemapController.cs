using JWinTool.Core.Interop;

namespace JWinTool.Core.Features;

/// <summary>
/// What the remap needs to know about the desktop it is rewriting input for, grouped so
/// a test can answer for the one it is not running on.
/// </summary>
public sealed record RemapEnvironment
{
    /// <summary>
    /// Whether the focused window belongs to an elevated process. Nothing can be delivered
    /// there, so the remap hands such keystrokes through instead of deleting them.
    /// </summary>
    public Func<bool> IsElevatedForeground { get; init; } = ForegroundWindow.IsElevatedForeground;

    /// <summary>The foreground window itself, which the "already warned" check is keyed on.</summary>
    public Func<IntPtr> ForegroundHandle { get; init; } = () => ForegroundWindow.Handle;

    /// <summary>
    /// Whether a key is physically down, which is how a layer key's recorded state is
    /// checked when its release never arrived.
    /// </summary>
    public Func<int, bool> IsKeyDown { get; init; } =
        virtualKey => (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    /// <summary>
    /// Sends one arrow as input. A seam because the real one types into whatever is focused
    /// on the machine, which a test must not do.
    /// </summary>
    public Func<int, bool> SendArrow { get; init; } = ArrowKeyDelivery.SendArrow;

    /// <summary>The word-wise jump: Ctrl held for real while the arrow is sent.</summary>
    public Func<int, bool> PressControlAndSendArrow { get; init; } = ArrowKeyDelivery.PressControlAndSendArrow;
}

/// <summary>
/// The IJKL/NM arrow remap, the Windows counterpart of the macOS event-tap keymap.
/// Subscribes to the shared <see cref="KeyboardRouter"/> rather than installing a hook of
/// its own, so Clear Screen can reliably run in front of it.
/// </summary>
/// <remarks>
/// <para>
/// The chords are armed by a layer key held down — see <see cref="RemapLayerKey"/> — and
/// not by Alt, which the macOS build used as Option: Windows has given Alt too many jobs
/// (menu mnemonics, menu mode, Alt+Tab) for a remap to ride on it. The layer key is
/// swallowed while it is held, and a tap that armed nothing is handed back as the key it
/// normally is, so CapsLock keeps toggling.
/// </para>
/// <para>
/// Only the six mapped chords are touched: I/J/K/L/N/M with the layer key down become
/// arrows and their key releases are consumed with them. Everything else keeps its
/// meaning — the remap never takes a key away from the application.
/// </para>
/// <para>
/// The replacement is sent as input rather than posted as a message, which is what makes
/// the word-wise jump a word-wise jump; see <see cref="ArrowKeyDelivery"/> for the
/// measurement behind it.
/// </para>
/// </remarks>
public sealed class ArrowKeyRemapController : IDisposable
{
    private readonly KeyboardRouter _router;
    private readonly RemapLayerKey _layerKey;
    private readonly ArrowKeyMappingOptions _options;
    private readonly Action<Action> _runOffHookThread;
    private readonly Action<RemapLayerKey> _synthesizeLayerTap;
    private readonly RemapEnvironment _environment;
    private readonly Lock _gate = new();
    private readonly IDisposable _subscription;

    /// <summary>
    /// Letter keys whose press this remap replaced, so the matching release is consumed
    /// with it instead of reaching the application as a stray key-up.
    /// </summary>
    private readonly HashSet<int> _remappedKeysDown = [];

    /// <summary>Whether the layer key is down, as far as the hook has been told.</summary>
    private bool _layerDown;

    /// <summary>Whether this hold of the layer key has rewritten anything.</summary>
    private bool _layerUsed;

    public ArrowKeyRemapController(
        KeyboardRouter router,
        RemapLayerKey? layerKey = null,
        ArrowKeyMappingOptions? options = null,
        Action<Action>? runOffHookThread = null,
        Action<RemapLayerKey>? synthesizeLayerTap = null,
        RemapEnvironment? environment = null)
    {
        _router = router;
        _layerKey = layerKey ?? RemapLayerKeys.Default;
        _options = options ?? new ArrowKeyMappingOptions();

        // Work that must not happen inside a hook callback: a callback delays
        // everything it injects until it returns, which would put a synthesized
        // modifier behind the key it is meant to modify.
        _runOffHookThread = runOffHookThread ?? (work => ThreadPool.QueueUserWorkItem(_ => work()));
        _synthesizeLayerTap = synthesizeLayerTap ?? SynthesizeLayerTap;
        _environment = environment ?? new RemapEnvironment();

        _subscription = router.Subscribe("arrow-key-remap", KeyboardRouter.RemapPriority, HandleEvent);
    }

    /// <summary>
    /// Raised the first time a remap is passed through because the foreground
    /// window is elevated. Fires at most once per foreground window, so a user who
    /// keeps typing in an elevated app is not bombarded.
    /// </summary>
    /// <remarks>
    /// Raised on the hook thread. A handler that does anything slow — a dialog, a
    /// file write — would stall the hook callback past LowLevelHooksTimeout and
    /// the system would remove the hook without telling anyone, so handlers must
    /// hand off to the UI thread.
    /// </remarks>
    public event Action? RemapSkippedForElevatedWindow;

    private IntPtr _elevatedWarningWindow = IntPtr.Zero;

    public bool IsEnabled { get; private set; }

    public RemapLayerKey LayerKey => _layerKey;

    public ArrowKeyMappingOptions Options => _options;

    /// <summary>How many keystrokes this remap has rewritten.</summary>
    public long RemapCount => Interlocked.Read(ref _remapCount);

    private long _remapCount;

    /// <summary>
    /// How many rewrites were consumed without a replacement reaching the
    /// application, because it would not accept the message.
    /// </summary>
    /// <remarks>
    /// The chord is consumed before the replacement is sent, so a failure here deletes
    /// the keystroke: the user presses the layer key and I and gets nothing at all.
    /// Worth counting rather than discarding, because it is otherwise invisible.
    /// </remarks>
    public long InjectionFailureCount => Interlocked.Read(ref _injectionFailureCount);

    private long _injectionFailureCount;

    /// <summary>Turns the remap on or off. Returns whether it ends up enabled.</summary>
    public bool SetEnabled(bool enabled)
    {
        if (enabled == IsEnabled)
        {
            return IsEnabled;
        }

        if (!enabled)
        {
            IsEnabled = false;

            // Releases of keys whose press was replaced are only worth swallowing while
            // the remap is the one that replaced them, and a layer that is still down
            // must not survive into the next time the feature is switched on.
            lock (_gate)
            {
                _remappedKeysDown.Clear();
                _layerDown = false;
                _layerUsed = false;
            }

            return false;
        }

        // The router is shared, so only start (or stop) the hook when it is not
        // already needed by another feature.
        if (!_router.IsRunning && !_router.Start())
        {
            IsEnabled = false;
            return false;
        }

        lock (_gate)
        {
            _layerDown = false;
            _layerUsed = false;
        }

        IsEnabled = true;
        return true;
    }

    /// <summary>
    /// Test seam: switches the remap on without installing the system-wide hook, so the
    /// decision logic can be driven through <see cref="KeyboardRouter.Route"/> the way
    /// the router's own rules are.
    /// </summary>
    internal void EnableForTesting() => IsEnabled = true;

    public void Dispose()
    {
        _subscription.Dispose();
        IsEnabled = false;
    }

    private bool HandleEvent(KeyboardHookEvent hookEvent)
    {
        if (!IsEnabled)
        {
            return false;
        }

        if (hookEvent.Injected)
        {
            // Never rewrite another tool's synthetic input, and never let it move the
            // layer. The keys this feature sends itself carry a marker that stops them
            // before they reach a subscriber at all.
            return false;
        }

        if (_layerKey.Matches(hookEvent))
        {
            return HandleLayerKey(hookEvent);
        }

        if (!hookEvent.IsKeyDown)
        {
            return ConsumeRemappedKeyUp(hookEvent.VirtualKey);
        }

        var layerDown = LayerIsDown();

        // A layer key that never reports its release arms exactly one key, so the state
        // is dropped again as soon as another key is seen. That is how the firmware on
        // those keyboards behaves, and it keeps a release that never arrives from
        // sticking the layer on and turning ordinary typing into arrows.
        if (!_layerKey.ReportsKeyUp)
        {
            ClearLayer();
        }

        var mapping = ArrowKeyMapping.Map(hookEvent.VirtualKey, layerDown, _options);
        if (mapping is null)
        {
            return false;
        }

        lock (_gate)
        {
            _layerUsed = true;
        }

        if (_environment.IsElevatedForeground())
        {
            // Input cannot be sent into an elevated window — UIPI blocks it — so consuming
            // the chord here would delete the keystroke. Passing it through at least leaves
            // the user with the letter.
            WarnOnceForWindow();
            return false;
        }

        NoteRemappedKeyDown(hookEvent.VirtualKey);

        if (mapping.AddControl)
        {
            // The word-wise jump presses a modifier for real and waits for it, which a hook
            // callback must not do — and the arrow has to be handed over behind the press so
            // the target has Ctrl in its own keyboard state when it handles it.
            _runOffHookThread(() => Record(_environment.PressControlAndSendArrow(mapping.TargetVirtualKey)));
        }
        else
        {
            Record(_environment.SendArrow(mapping.TargetVirtualKey));
        }

        return true;
    }

    /// <summary>
    /// Swallows the layer key while it is held, and gives a plain tap back as itself.
    /// </summary>
    /// <remarks>
    /// The press is always swallowed: letting it through would toggle the caps state on
    /// the way to a chord. The release is swallowed too, except that a hold which armed
    /// no chord was an ordinary CapsLock (or ScrollLock, or menu key) press, so it is
    /// re-sent as one. The re-send happens off the hook thread, like every other key this
    /// feature injects, and it takes two things to be possible at all: the key has to have
    /// a function of its own, and the keyboard has to report its release — a tap whose end
    /// is never seen is not a tap.
    /// </remarks>
    private bool HandleLayerKey(KeyboardHookEvent hookEvent)
    {
        if (_layerKey.HasNativeFunction && _environment.IsElevatedForeground())
        {
            // A layer key that does something on its own is left alone here. Nothing can be
            // delivered to an elevated window, so swallowing it would only cost the user its
            // ordinary function — in an administrator terminal CapsLock would stop working
            // for as long as the remap is on. A key with no function of its own (Fn) is
            // swallowed as usual: doing nothing there would disable the remap without a
            // word, and a chord recognised in an elevated window is handed through with the
            // warning every other chord gets.
            return false;
        }

        if (hookEvent.IsKeyDown)
        {
            lock (_gate)
            {
                // Auto-repeat arrives as repeated presses; only a fresh press opens a new
                // "did this hold arm a chord" window, or holding the key for a moment
                // would forget the chord that was already used.
                if (!_layerDown)
                {
                    _layerDown = true;
                    _layerUsed = false;
                }
            }

            return true;
        }

        bool giveBack;
        lock (_gate)
        {
            _layerDown = false;
            giveBack = !_layerUsed && _layerKey.HasNativeFunction && _layerKey.ReportsKeyUp;
        }

        if (giveBack)
        {
            _runOffHookThread(() => _synthesizeLayerTap(_layerKey));
        }

        return true;
    }

    /// <summary>A press and a release of the layer key, as the ordinary keystroke it is.</summary>
    private static void SynthesizeLayerTap(RemapLayerKey layerKey)
    {
        KeyboardSynthesis.Press(layerKey.VirtualKey);
        KeyboardSynthesis.Release(layerKey.VirtualKey);
    }

    /// <summary>
    /// Whether the layer key is held, reconciled with the keyboard itself when the
    /// recorded state stands on its own.
    /// </summary>
    /// <remarks>
    /// A release can go missing — another hook can swallow it, or it can arrive while
    /// the hook thread is busy with something else — and a layer that sticks down turns
    /// ordinary typing into arrows. That is the one failure this feature must not have,
    /// so where the key is one Windows tracks, the keyboard state is asked rather than
    /// trusted from memory. A vendor key (an Fn key) is not one of those, which is what
    /// <see cref="RemapLayerKey.StateIsPollable"/> decides.
    /// </remarks>
    private bool LayerIsDown()
    {
        lock (_gate)
        {
            if (!_layerDown || !_layerKey.ReportsKeyUp)
            {
                return _layerDown;
            }

            // A key the system's keyboard state does not carry has to be trusted from its
            // own events: asking about it always answers "not down", which would drop the
            // layer on the first chord letter pressed.
            if (!_layerKey.StateIsPollable)
            {
                return true;
            }

            if (_environment.IsKeyDown(_layerKey.VirtualKey))
            {
                return true;
            }

            _layerDown = false;
            return false;
        }
    }

    private void ClearLayer()
    {
        lock (_gate)
        {
            _layerDown = false;
        }
    }

    private void Record(bool delivered)
    {
        if (delivered)
        {
            Interlocked.Increment(ref _remapCount);
        }
        else
        {
            Interlocked.Increment(ref _injectionFailureCount);
        }
    }

    /// <summary>
    /// Raises the warning the first time a remap is skipped for a given window, so
    /// a user who keeps typing in an elevated application is told once rather than
    /// on every keystroke.
    /// </summary>
    private void WarnOnceForWindow()
    {
        var window = _environment.ForegroundHandle();
        if (window == _elevatedWarningWindow)
        {
            return;
        }

        _elevatedWarningWindow = window;
        RemapSkippedForElevatedWindow?.Invoke();
    }

    private void NoteRemappedKeyDown(int virtualKey)
    {
        lock (_gate)
        {
            _remappedKeysDown.Add(virtualKey);
        }
    }

    private bool ConsumeRemappedKeyUp(int virtualKey)
    {
        lock (_gate)
        {
            return _remappedKeysDown.Remove(virtualKey);
        }
    }
}
