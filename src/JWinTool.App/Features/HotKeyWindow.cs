using System.Windows.Forms;

using JWinTool.Core.Features;

namespace JWinTool.App.Features;

/// <summary>
/// Receives <c>WM_HOTKEY</c> for the hotkeys the engine registers.
/// </summary>
internal sealed class HotKeyWindow : NativeWindow, IDisposable
{
    private readonly Action _onPressed;

    public HotKeyWindow(Action onPressed)
    {
        _onPressed = onPressed;
        CreateHandle(new CreateParams { Caption = "JWinTool.HotKeyWindow" });
    }

    public bool Register() => GlobalHotKey.RegisterExitHotKey(Handle);

    public void Dispose()
    {
        GlobalHotKey.UnregisterExitHotKey(Handle);
        DestroyHandle();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == GlobalHotKey.MessageId)
        {
            _onPressed();
        }

        base.WndProc(ref message);
    }
}
