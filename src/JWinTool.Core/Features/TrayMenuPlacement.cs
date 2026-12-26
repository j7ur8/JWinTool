namespace JWinTool.Core.Features;

/// <summary>
/// A point in physical screen coordinates.
/// </summary>
public readonly record struct ScreenPoint(int X, int Y);

/// <summary>
/// A rectangle in physical screen coordinates.
/// </summary>
public readonly record struct ScreenRect(int Left, int Top, int Width, int Height);

/// <summary>
/// Decides where the tray menu opens relative to the cursor.
/// </summary>
/// <remarks>
/// Split out from the menu code so the rule is testable without showing a menu.
/// WinForms opens a tray menu with its bottom-right corner on the cursor, so it
/// always spreads up and to the left of the pointer; this rule spreads it the
/// other way, which is what the user asked for.
/// </remarks>
public static class TrayMenuPlacement
{
    /// <summary>
    /// Returns the top-left corner for a menu of the given size opened at the
    /// cursor, kept inside the monitor's working area.
    /// </summary>
    /// <remarks>
    /// The menu opens below and to the right of the cursor, and crosses over to
    /// its other side — the left, or above — only where the screen ends first.
    /// Crossing rather than sliding keeps the cursor off the menu whenever one
    /// side has room, instead of on an item it did not aim at. The working area
    /// excludes the taskbar, so holding the menu inside it also keeps the menu
    /// clear of the bar the icon sits on. A menu too large for either side is
    /// held inside the working area even where that covers the cursor.
    /// </remarks>
    public static ScreenPoint Place(ScreenPoint cursor, int menuWidth, int menuHeight, ScreenRect workingArea)
    {
        var right = workingArea.Left + workingArea.Width;
        var bottom = workingArea.Top + workingArea.Height;

        // The inner Max keeps each clamp range valid when the menu is larger
        // than the working area: the menu then starts at the working area's edge.
        var x = cursor.X + menuWidth <= right ? cursor.X : cursor.X - menuWidth;
        x = Math.Clamp(x, workingArea.Left, Math.Max(workingArea.Left, right - menuWidth));

        var y = cursor.Y + menuHeight <= bottom ? cursor.Y : cursor.Y - menuHeight;
        y = Math.Clamp(y, workingArea.Top, Math.Max(workingArea.Top, bottom - menuHeight));

        return new ScreenPoint(x, y);
    }
}
