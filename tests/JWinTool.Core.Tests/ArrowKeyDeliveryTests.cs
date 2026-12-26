using System.Runtime.InteropServices;

using JWinTool.Core.Features;
using JWinTool.Core.Interop;

namespace JWinTool.Core.Tests;

/// <summary>
/// What can be asserted about the delivery without a desktop to measure on, and nothing
/// more.
/// </summary>
/// <remarks>
/// <para>
/// The arrows this code sends are <em>input</em>, so they land in whatever window the
/// machine's user has focused, and whether the system has reflected a synthesized press yet
/// is timing rather than correctness — an assertion on that is a flake waiting to happen,
/// which is how these tests started out. What is left is the invariant that has to hold
/// whatever the machine is doing: Ctrl is never left behind, and the input is shaped the way
/// <c>SendInput</c> validates.
/// </para>
/// <para>
/// The behaviour that actually matters — a word-wise jump moving by a word, in a real
/// application — is measured with a probe that owns the foreground and reads the caret of a
/// stock edit control. A test window cannot do that without taking the foreground from the
/// machine's user.
/// </para>
/// </remarks>
public class ArrowKeyDeliveryTests
{
    [Fact]
    public void TheWordJumpNeverLeavesControlDown()
    {
        // One real arrow and one real Ctrl press, into whatever is focused: the price of
        // exercising the path that actually runs.
        _ = ArrowKeyDelivery.PressControlAndSendArrow(VirtualKeys.Left);

        Assert.True(WaitForControlReleased(), "Ctrl was left down");
    }

    [Fact]
    public void TheInputStructIsTheSizeSendInputValidates()
    {
        // A wrong size here is accepted by nothing: SendInput returns 0 and every delivery
        // silently does nothing, which is the failure that looks like "the remap stopped
        // working" with no error anywhere.
        Assert.Equal(40, Marshal.SizeOf<NativeMethods.Input>());
    }

    /// <summary>The release is synthesized after a settle, so give it a moment to land.</summary>
    private static bool WaitForControlReleased()
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (!IsControlDown())
            {
                return true;
            }

            Thread.Sleep(25);
        }

        return !IsControlDown();
    }

    private static bool IsControlDown() =>
        (NativeMethods.GetAsyncKeyState(VirtualKeys.Control) & 0x8000) != 0
        || (NativeMethods.GetAsyncKeyState(VirtualKeys.LeftControl) & 0x8000) != 0;
}
