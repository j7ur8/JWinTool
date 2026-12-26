namespace JWinTool.Core.Features;

/// <summary>
/// A monitor rectangle in physical screen coordinates.
/// </summary>
public sealed record MonitorBounds(int Left, int Top, int Width, int Height, bool IsPrimary);

/// <summary>One curtain window to create.</summary>
public sealed record CleaningOverlay(MonitorBounds Bounds, bool ShowsExitButton);

/// <summary>
/// Decides which curtain windows to create and which one carries the exit button.
/// </summary>
/// <remarks>
/// Split out from the window code so the multi-monitor rules are testable without
/// creating any windows. Mirrors the macOS controller's rule: one curtain per
/// screen, and exactly one of them — the primary — offers the way out, so there is
/// never a second, ambiguous exit affordance on another display.
/// </remarks>
public static class CleaningOverlayPlan
{
    public static IReadOnlyList<CleaningOverlay> Build(IReadOnlyList<MonitorBounds> monitors)
    {
        if (monitors.Count == 0)
        {
            return [];
        }

        // Fall back to the first monitor when the system reports no primary (it
        // can happen while displays are being reconfigured), otherwise the user
        // would have no way out at all.
        var control = monitors.FirstOrDefault(monitor => monitor.IsPrimary) ?? monitors[0];

        return monitors
            .Select(monitor => new CleaningOverlay(
                monitor,
                ShowsExitButton: ReferenceEquals(monitor, control) || monitor == control))
            .ToList();
    }
}

/// <summary>
/// What the curtain swallows while it is up.
/// </summary>
/// <remarks>
/// Everything, and only while it is up. There is deliberately no keyboard escape:
/// the whole point of the feature is that the user can wipe the keyboard and
/// screen without input reaching anything. The exits are the on-screen button, the
/// tray menu, and the system's own secure attention sequence, which no user-mode
/// process can intercept — the same escape hatch macOS leaves in the power button.
/// </remarks>
public static class CleaningInputPolicy
{
    public const string EscapeHatches =
        "Exit with the Restore System button, the tray menu, or Ctrl+Alt+Del.";

    /// <summary>
    /// Consumes the event, but only while the curtain is up.
    /// </summary>
    /// <remarks>
    /// The <paramref name="isRunning"/> gate is load-bearing rather than a
    /// convenience. The keyboard hook is shared, and this handler runs at the
    /// highest priority, so a subscriber that consumed unconditionally would
    /// swallow the entire keyboard — letters, modifiers, Alt+Tab — from the moment
    /// any other feature installed the hook, curtain or no curtain.
    /// </remarks>
    public static bool ShouldSwallow(KeyboardHookEvent hookEvent, bool isRunning)
    {
        _ = hookEvent;
        return isRunning;
    }

    /// <summary>
    /// The predicate the curtain subscribes with, reading the curtain state as it
    /// runs.
    /// </summary>
    /// <remarks>
    /// Composed here rather than at the subscription site so the gate cannot be
    /// dropped by accident: a subscriber that consumes unconditionally is the one
    /// way this policy can take the whole keyboard down.
    /// </remarks>
    public static Func<KeyboardHookEvent, bool> Handler(Func<bool> isRunning) =>
        hookEvent => ShouldSwallow(hookEvent, isRunning());
}
