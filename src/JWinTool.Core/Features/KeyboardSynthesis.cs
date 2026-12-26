using System.Runtime.InteropServices;

using JWinTool.Core.Interop;

namespace JWinTool.Core.Features;

/// <summary>
/// Presses and releases single keys through <c>SendInput</c>.
/// </summary>
/// <remarks>
/// Only modifier presses go through here — see <see cref="ArrowKeyDelivery"/> for why
/// the remapped key itself cannot be synthesized — and only from a thread that is not
/// the hook's, so the press is delivered before whatever depends on it.
/// </remarks>
internal static class KeyboardSynthesis
{
    /// <summary>Presses a key and holds it. Returns whether the system accepted it.</summary>
    public static bool Press(int virtualKey) => Send(virtualKey, keyUp: false);

    /// <summary>Releases a key. Returns whether the system accepted it.</summary>
    public static bool Release(int virtualKey) => Send(virtualKey, keyUp: true);

    private static bool Send(int virtualKey, bool keyUp)
    {
        var inputs = new[]
        {
            new NativeMethods.Input
            {
                Type = NativeMethods.InputKeyboard,
                Union = new NativeMethods.InputUnion
                {
                    Ki = new NativeMethods.KeyBdInput
                    {
                        Wvk = (ushort)virtualKey,
                        Wscan = 0,
                        DwFlags = keyUp ? NativeMethods.KeyEventKeyUp : 0,
                        // Stamped as ours so the hook that is running this remap passes
                        // its own output through instead of rewriting it.
                        DwExtraInfo = KeyboardHookHost.InjectionMarker,
                    },
                },
            },
        };

        var accepted = NativeMethods.SendInput(
            (uint)inputs.Length,
            inputs,
            Marshal.SizeOf<NativeMethods.Input>());

        return accepted == inputs.Length;
    }
}
