using JWinTool.Core.Interop;

namespace JWinTool.Core.Features;

/// <summary>
/// Facts about the foreground window that the input features need.
/// </summary>
public static class ForegroundWindow
{
    private static readonly Lock Gate = new();

    private static IntPtr _cachedWindow = IntPtr.Zero;

    private static bool _cachedIsElevated;

    public static IntPtr Handle => NativeMethods.GetForegroundWindow();

    /// <summary>
    /// Whether the process owning the foreground window runs elevated.
    /// </summary>
    /// <remarks>
    /// This matters for the remap: a low-level hook still <em>sees and can
    /// swallow</em> keys aimed at an elevated window (the hook is not injected
    /// into the target), but <c>SendInput</c> is subject to UIPI, so the
    /// replacement would be dropped. Swallowing a key that cannot be replaced
    /// loses the user's keystroke, so the remap passes such keys through
    /// untouched instead.
    /// </remarks>
    public static bool IsElevatedForeground()
    {
        var window = NativeMethods.GetForegroundWindow();
        if (window == IntPtr.Zero)
        {
            return false;
        }

        lock (Gate)
        {
            // Cached per window: the query opens a process handle, which is far
            // too much work to repeat for every keystroke.
            if (window == _cachedWindow)
            {
                return _cachedIsElevated;
            }

            _cachedIsElevated = QueryElevation(window);
            _cachedWindow = window;
            return _cachedIsElevated;
        }
    }

    private static bool QueryElevation(IntPtr window)
    {
        _ = NativeMethods.GetWindowThreadProcessId(window, out var processId);
        if (processId == 0)
        {
            return false;
        }

        var process = NativeMethods.OpenProcess(
            NativeMethods.ProcessQueryLimitedInformation,
            bInheritHandle: false,
            processId);

        if (process == IntPtr.Zero)
        {
            // Not even a query handle: the process is above our integrity level.
            return true;
        }

        var token = IntPtr.Zero;
        try
        {
            if (!NativeMethods.OpenProcessToken(process, NativeMethods.TokenQuery, out token))
            {
                return true;
            }

            var elevation = default(NativeMethods.TokenElevationInfo);
            if (!NativeMethods.GetTokenInformation(
                token,
                NativeMethods.TokenElevation,
                ref elevation,
                System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.TokenElevationInfo>(),
                out _))
            {
                return true;
            }

            return elevation.TokenIsElevated != 0;
        }
        finally
        {
            if (token != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(token);
            }

            NativeMethods.CloseHandle(process);
        }
    }

    /// <summary>Test seam: forgets the cached foreground window.</summary>
    internal static void ResetCache()
    {
        lock (Gate)
        {
            _cachedWindow = IntPtr.Zero;
            _cachedIsElevated = false;
        }
    }
}
