using System.Windows.Forms;

namespace JWinTool.App;

/// <summary>
/// Marshals a callback from a background thread onto the UI thread.
/// </summary>
/// <remarks>
/// The hook callbacks run on their own thread and a few of them want to show a
/// dialog. That must never happen inline: the callback is delivered by posting a
/// message to the hook thread, so blocking it past LowLevelHooksTimeout makes the
/// system remove the hook silently, with no error and no way to detect it.
/// </remarks>
internal sealed class UiDispatcher
{
    private readonly Control _control = new();

    public UiDispatcher()
    {
        // Touching Handle forces the window handle into existence, which is what
        // BeginInvoke needs in order to queue work for the UI thread.
        _ = _control.Handle;
    }

    public void Post(Action action)
    {
        if (_control.IsHandleCreated)
        {
            _control.BeginInvoke(action);
        }
    }
}
