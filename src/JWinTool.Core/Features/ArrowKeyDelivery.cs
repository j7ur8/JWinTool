using JWinTool.Core.Interop;

namespace JWinTool.Core.Features;

/// <summary>
/// Delivers the arrow a remapped key stands for.
/// </summary>
/// <remarks>
/// <para>
/// The arrow is sent as <em>input</em>, through the same call a keyboard goes through,
/// rather than posted to the focused window as a message. That was measured:
/// a posted message is retrieved by the target <em>ahead</em> of injected input, so a
/// word-wise jump arrived while the target's own keyboard state still had no Ctrl in it — a
/// stock edit control moved the caret one character, while Ctrl and the arrow injected in
/// order moved it a whole word. Posting was the right call while Alt armed the chords,
/// because an application that had already been given an Alt key-down was in menu mode and
/// dropped a synthesized key-down; the layer key is swallowed and never reaches the
/// application, so that reason is gone with it.
/// </para>
/// <para>
/// What replaces it is the ordering the word-wise jump needs: the modifier is pressed for
/// real, the arrow is sent behind it, and the release waits — see
/// <see cref="PressControlAndSendArrow"/>.
/// </para>
/// </remarks>
internal static class ArrowKeyDelivery
{
    /// <summary>Sends one arrow press and release. Returns whether the system accepted both.</summary>
    public static bool SendArrow(int arrowVirtualKey) =>
        KeyboardSynthesis.Press(arrowVirtualKey) && KeyboardSynthesis.Release(arrowVirtualKey);

    /// <summary>
    /// The word-wise jump: holds Ctrl down for real while the arrow is sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ctrl has to be a genuine press, because the target reads modifier state from the
    /// keyboard rather than from the keystroke — and the arrow has to travel the input path
    /// <em>behind</em> that press, or the target handles it before its own state has Ctrl in
    /// it, which is exactly how a word-wise jump degenerates into a one-character move.
    /// </para>
    /// <list type="bullet">
    /// <item>
    /// It must not run on the hook thread, which is where the controller calls it from: it
    /// waits on purpose, and a callback that waits holds up every keystroke on the machine.
    /// </item>
    /// <item>
    /// The release waits for the target to have had its chance. The keyboard state is the
    /// answer to "is Ctrl down", but a target whose UI thread is busy can handle the arrow
    /// after the release, and then the jump is a character move again.
    /// </item>
    /// </list>
    /// </remarks>
    public static bool PressControlAndSendArrow(int arrowVirtualKey)
    {
        var pressed = KeyboardSynthesis.Press(VirtualKeys.LeftControl);
        var held = WaitForControl(held: true);

        var sent = SendArrow(arrowVirtualKey);

        Thread.Sleep(ArrowSettleMilliseconds);

        var released = KeyboardSynthesis.Release(VirtualKeys.LeftControl);
        var up = WaitForControl(held: false);

        return pressed && held && sent && released && up;
    }

    /// <summary>How long the arrow is given before Ctrl is let go.</summary>
    private const int ArrowSettleMilliseconds = 50;

    /// <summary>
    /// Waits for the synthesized Ctrl to appear in the keyboard state — and, on the way
    /// out, for it to disappear again, so a failed release is reported instead of
    /// leaving Ctrl logically down.
    /// </summary>
    /// <remarks>
    /// A fixed delay would be a guess about how long injection takes; the state itself
    /// is the answer, and the application reads exactly that state when it decides
    /// whether the arrow moves by a word.
    /// </remarks>
    private static bool WaitForControl(bool held)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            if (IsControlDown() == held)
            {
                return true;
            }

            Thread.Sleep(5);
        }

        return false;
    }

    /// <summary>
    /// Either side of Ctrl counts: the press is synthesized as the left key, but the
    /// generic key is what applications and the state both reflect.
    /// </summary>
    private static bool IsControlDown() =>
        (NativeMethods.GetAsyncKeyState(VirtualKeys.Control) & 0x8000) != 0
        || (NativeMethods.GetAsyncKeyState(VirtualKeys.LeftControl) & 0x8000) != 0;
}
