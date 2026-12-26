using System.Runtime.InteropServices;

namespace JWinTool.Core.Interop;

/// <summary>
/// The Win32 surface used by the engine. Everything is declared here rather than
/// scattered across call sites so the native dependencies of the whole project
/// are visible in one file.
/// </summary>
internal static class NativeMethods
{
    // ---------------------------------------------------------------- wininet

    internal const int InternetOptionRefresh = 37;

    internal const int InternetOptionSettingsChanged = 39;

    /// <summary>
    /// Alerts every live WinINET instance that the proxy settings changed. This
    /// is the one that reaches already-running browsers; 39 and 37 only affect
    /// handles created afterwards.
    /// </summary>
    internal const int InternetOptionProxySettingsChanged = 95;

    [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    // ----------------------------------------------------------------- user32

    internal const uint WmSettingChange = 0x001A;

    internal const uint WmKeyDown = 0x0100;

    internal const uint WmKeyUp = 0x0101;

    internal const uint WmSysKeyDown = 0x0104;

    internal const uint WmSysKeyUp = 0x0105;

    internal const uint WmQuit = 0x0012;

    internal static readonly IntPtr HwndBroadcast = new(0xFFFF);

    internal const uint SmtoAbortIfHung = 0x0002;

    internal const uint SmtoNormal = 0x0000;

    /// <summary>
    /// SendMessageTimeout rather than SendMessage: broadcasting to every
    /// top-level window with SendMessage would block this process forever behind
    /// any single hung window.
    /// </summary>
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        string? lParam,
        uint fuFlags,
        uint uTimeout,
        out IntPtr lpdwResult);

    // ----------------------------------------------------- low-level kb hook

    internal const int WhKeyboardLl = 13;

    /// <summary>Extended key: the scan code is prefixed with 0xE0.</summary>
    internal const uint LlkhfExtended = 0x01;

    /// <summary>Injected by any process, at any integrity level.</summary>
    internal const uint LlkhfInjected = 0x10;

    /// <summary>Context code: Alt was down when the event was generated.</summary>
    internal const uint LlkhfAltDown = 0x20;

    /// <summary>Key-up rather than key-down.</summary>
    internal const uint LlkhfUp = 0x80;

    internal delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    internal struct KbdLlHookStruct
    {
        internal uint VkCode;

        internal uint ScanCode;

        internal uint Flags;

        internal uint Time;

        internal IntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Msg
    {
        internal IntPtr Hwnd;

        internal uint Message;

        internal IntPtr WParam;

        internal IntPtr LParam;

        internal uint Time;

        internal int PointX;

        internal int PointY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetWindowsHookEx(
        int idHook,
        LowLevelKeyboardProc lpfn,
        IntPtr hMod,
        uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnhookWindowsHookEx(IntPtr hhk);

    /// <summary>
    /// Always call this for events you do not handle: skipping it stops the rest
    /// of the hook chain from ever seeing the event.
    /// </summary>
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    // ---------------------------------------------------------- global hotkey

    internal const int WmHotKey = 0x0312;

    internal const uint ModAlt = 0x0001;

    internal const uint ModControl = 0x0002;

    internal const uint ModShift = 0x0004;

    internal const uint VkJ = 0x4A;

    /// <summary>
    /// Registered with the shell rather than handled in the keyboard hook, so it
    /// keeps working when the hook has been silently removed.
    /// </summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentThreadId();

    // ------------------------------------------------------------- SendInput

    internal const uint InputKeyboard = 1;

    internal const uint KeyEventExtendedKey = 0x0001;

    internal const uint KeyEventKeyUp = 0x0002;

    internal const uint KeyEventScancode = 0x0008;

    internal const uint MapVkToVsc = 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyBdInput
    {
        internal ushort Wvk;

        internal ushort Wscan;

        internal uint DwFlags;

        internal uint Time;

        internal IntPtr DwExtraInfo;
    }

    /// <summary>
    /// The mouse arm of the INPUT union. Nothing here sends mouse input: it exists
    /// to give the union its native size, which is what <c>SendInput</c> validates.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        internal int Dx;

        internal int Dy;

        internal uint MouseData;

        internal uint DwFlags;

        internal uint Time;

        internal IntPtr DwExtraInfo;
    }

    /// <summary>
    /// The union inside the native INPUT.
    /// </summary>
    /// <remarks>
    /// Explicit, and carrying the mouse arm, because the native union is sized by
    /// its <em>largest</em> member — MOUSEINPUT, 32 bytes on x64 — not by the
    /// keyboard arm that is actually sent. A keyboard-only declaration is 8 bytes
    /// short (4 on x86) and <c>SendInput</c> then rejects the entire call, because
    /// it fails whenever cbSize is not exactly <c>sizeof(INPUT)</c>. That rejection
    /// surfaces only through the return value, so this has to be exactly right
    /// rather than merely close.
    /// </remarks>
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        [FieldOffset(0)]
        internal MouseInput Mi;

        [FieldOffset(0)]
        internal KeyBdInput Ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        internal uint Type;

        internal InputUnion Union;
    }

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint MapVirtualKey(uint uCode, uint uMapType);

    // ----------------------------------------------------- foreground window

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>
    /// The asynchronous state of a key, which is what a synthesized modifier press has
    /// to show up in before the keystroke that depends on it is delivered.
    /// </summary>
    [DllImport("user32.dll")]
    internal static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    // ---------------------------------------------------- process elevation

    internal const uint ProcessQueryLimitedInformation = 0x1000;

    internal const uint TokenQuery = 0x0008;

    internal const int TokenElevation = 20;

    [StructLayout(LayoutKind.Sequential)]
    internal struct TokenElevationInfo
    {
        internal int TokenIsElevated;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        ref TokenElevationInfo tokenInformation,
        int tokenInformationLength,
        out int returnLength);
}
