using System.ComponentModel;
using System.Runtime.InteropServices;

using JWinTool.Core.Interop;

namespace JWinTool.Core.Features;

/// <summary>One keyboard event, as seen by the low-level hook.</summary>
/// <param name="ScanCode">
/// The key's scan code, which is what tells apart the keys that share a virtual key
/// code — an Fn key on some keyboards, most of all.
/// </param>
public sealed record KeyboardHookEvent(
    int VirtualKey,
    bool IsKeyDown,
    bool AltDown,
    bool Extended,
    bool Injected,
    int ScanCode = 0);

/// <summary>
/// Owns a global <c>WH_KEYBOARD_LL</c> hook.
/// </summary>
/// <remarks>
/// The hook runs on a dedicated thread with its own message loop, not on the UI
/// thread. Documented behaviour: the callback is delivered by <em>posting a
/// message to the thread that installed the hook</em>, so a busy or blocked
/// installing thread starves it — and once the callback exceeds the
/// LowLevelHooksTimeout the system removes the hook silently, with no error and
/// no way to detect it. Keeping it off the UI thread is what stops a modal
/// dialog or a long-running menu from disarming the remap.
/// </remarks>
public sealed class KeyboardHookHost : IDisposable
{
    /// <summary>
    /// Stamped on injected events so the hook can tell its own output from
    /// another tool's, which is what keeps the remap from re-entering itself.
    /// </summary>
    internal static readonly IntPtr InjectionMarker = new(0x4A57544E4F4F4C);

    private readonly Func<KeyboardHookEvent, bool> _handler;

    // Rooted for the hook's lifetime: a callback that the GC moves crashes the
    // process, and a collected one stops firing.
    private readonly NativeMethods.LowLevelKeyboardProc _callback;

    private readonly ManualResetEventSlim _ready = new(false);

    private Thread? _thread;

    private volatile uint _threadId;

    private IntPtr _hook = IntPtr.Zero;

    private volatile string? _failure;

    public KeyboardHookHost(Func<KeyboardHookEvent, bool> handler)
    {
        _handler = handler;
        _callback = OnHook;
    }

    public bool IsRunning => _hook != IntPtr.Zero;

    /// <summary>Why the hook could not be installed, if it could not be.</summary>
    public string? Failure => _failure;

    /// <summary>Installs the hook. Returns false and sets <see cref="Failure"/> on error.</summary>
    public bool Start()
    {
        if (_thread is not null)
        {
            return IsRunning;
        }

        _failure = null;
        _ready.Reset();
        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "JWinTool.KeyboardHook",
        };
        _thread.Start();

        // Wait for the install attempt so callers learn immediately whether it
        // worked rather than discovering it later from a dead feature.
        _ready.Wait(TimeSpan.FromSeconds(5));
        return IsRunning;
    }

    public void Stop()
    {
        var thread = _thread;
        if (thread is null)
        {
            return;
        }

        if (_threadId != 0)
        {
            NativeMethods.PostThreadMessage(_threadId, NativeMethods.WmQuit, IntPtr.Zero, IntPtr.Zero);
        }

        if (!thread.Join(TimeSpan.FromSeconds(5)))
        {
            // The pump is wedged; leave the background thread to die with the
            // process rather than blocking shutdown.
        }

        _thread = null;
        _threadId = 0;
        _hook = IntPtr.Zero;
    }

    public void Dispose() => Stop();

    private void ThreadMain()
    {
        _threadId = NativeMethods.GetCurrentThreadId();

        try
        {
            _hook = NativeMethods.SetWindowsHookEx(
                NativeMethods.WhKeyboardLl,
                _callback,
                IntPtr.Zero,
                0);
        }
        catch (Exception error)
        {
            _failure = error.Message;
        }

        if (_hook == IntPtr.Zero)
        {
            _failure ??= new Win32Exception(Marshal.GetLastWin32Error()).Message;
            _ready.Set();
            return;
        }

        _ready.Set();

        // A bare message pump: the hook is driven by messages delivered to this
        // thread, and nothing needs translating or dispatching.
        while (NativeMethods.GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
        {
        }

        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private IntPtr OnHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        var message = (uint)wParam.ToInt64();
        if (message is not (NativeMethods.WmKeyDown
            or NativeMethods.WmKeyUp
            or NativeMethods.WmSysKeyDown
            or NativeMethods.WmSysKeyUp))
        {
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        var data = Marshal.PtrToStructure<NativeMethods.KbdLlHookStruct>(lParam);

        if (data.DwExtraInfo == InjectionMarker)
        {
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        var handled = false;
        try
        {
            handled = _handler(new KeyboardHookEvent(
                (int)data.VkCode,
                message is NativeMethods.WmKeyDown or NativeMethods.WmSysKeyDown,
                (data.Flags & NativeMethods.LlkhfAltDown) != 0,
                (data.Flags & NativeMethods.LlkhfExtended) != 0,
                (data.Flags & NativeMethods.LlkhfInjected) != 0,
                (int)data.ScanCode));
        }
        catch (Exception)
        {
            // An exception escaping a native callback would take the process
            // down; a passthrough is always the safe answer.
            handled = false;
        }

        return handled
            ? new IntPtr(1)
            : NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }
}
