using JWinTool.Core.Interop;

namespace JWinTool.Core.Features;

/// <summary>
/// The registered hotkey used as an exit that does not depend on the keyboard
/// hook.
/// </summary>
/// <remarks>
/// A low-level hook can be removed by the system without any notification (see
/// <see cref="KeyboardHookHost"/>). If that happened while the Clear Screen
/// curtain was up, a hook-based escape would be gone too, so the exit is
/// registered with the shell instead, through a completely separate mechanism.
/// </remarks>
public static class GlobalHotKey
{
    /// <summary>Arbitrary but stable, so a stale registration can be released.</summary>
    public const int ExitHotKeyId = 0x4A57;

    /// <summary><c>WM_HOTKEY</c>.</summary>
    public const int MessageId = 0x0312;

    public const string ExitHotKeyLabel = "Ctrl+Alt+Shift+J";

    public static bool RegisterExitHotKey(IntPtr windowHandle) =>
        NativeMethods.RegisterHotKey(
            windowHandle,
            ExitHotKeyId,
            NativeMethods.ModControl | NativeMethods.ModAlt | NativeMethods.ModShift,
            NativeMethods.VkJ);

    public static void UnregisterExitHotKey(IntPtr windowHandle) =>
        NativeMethods.UnregisterHotKey(windowHandle, ExitHotKeyId);
}
