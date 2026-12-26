using System.Runtime.InteropServices;

using JWinTool.Core.Interop;

namespace JWinTool.Core.Tests;

/// <summary>
/// Pins the size of the interop structs whose layout decides whether the input
/// features work at all.
/// </summary>
/// <remarks>
/// The native side validates sizes rather than offsets and reports a mismatch only
/// through a return value, so a struct that is merely close fails silently:
/// <c>SendInput</c> rejects the whole call, and the caller sees "nothing happened".
/// </remarks>
public class NativeMethodsTests
{
    /// <summary>
    /// <c>sizeof(INPUT)</c>: four bytes of type, then the union — which is sized by
    /// its largest member, MOUSEINPUT, not by the keyboard arm that is sent.
    /// </summary>
    private static int NativeInputSize => IntPtr.Size == 8 ? 40 : 28;

    /// <summary>
    /// <c>sizeof(KBDLLHOOKSTRUCT)</c>: four DWORDs, then the ULONG_PTR.
    /// </summary>
    private static int NativeKeyboardHookStructSize => IntPtr.Size == 8 ? 24 : 20;

    [Fact]
    public void TheInputStructMatchesTheNativeSize()
    {
        Assert.Equal(NativeInputSize, Marshal.SizeOf<NativeMethods.Input>());
    }

    [Fact]
    public void TheUnionInTheInputStructCarriesTheMouseArm()
    {
        // A keyboard-only union is 8 bytes short on x64, which is the whole defect:
        // the size has to come from MOUSEINPUT rather than from what is sent.
        Assert.Equal(
            Marshal.SizeOf<NativeMethods.MouseInput>(),
            Marshal.SizeOf<NativeMethods.InputUnion>());
    }

    [Fact]
    public void TheKeyboardHookStructMatchesTheNativeSize()
    {
        Assert.Equal(NativeKeyboardHookStructSize, Marshal.SizeOf<NativeMethods.KbdLlHookStruct>());
    }
}
