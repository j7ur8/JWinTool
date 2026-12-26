using JWinTool.Core.Features;

namespace JWinTool.Core.Tests;

/// <summary>
/// Covers the tray-menu placement rule, including flipping when an edge has no
/// room.
/// </summary>
public class TrayMenuPlacementTests
{
    // Representative values: a 251×176 menu at 100% scaling on a 1920×1080
    // screen whose taskbar is at the top.
    private const int MenuWidth = 251;
    private const int MenuHeight = 176;

    private static readonly ScreenRect BelowATopTaskbar = new(0, 32, 1920, 1048);
    private static readonly ScreenRect AboveABottomTaskbar = new(0, 0, 1920, 1052);

    [Fact]
    public void TheMenuOpensToTheRightOfTheCursor()
    {
        Assert.Equal(
            new ScreenPoint(1500, 32),
            TrayMenuPlacement.Place(new ScreenPoint(1500, 16), MenuWidth, MenuHeight, BelowATopTaskbar));
    }

    [Fact]
    public void ItCrossesToTheLeftWhereTheScreenEndsFirst()
    {
        // 1800 + 251 runs past the right edge at 1920, so the menu ends at the
        // cursor instead of starting there.
        Assert.Equal(
            new ScreenPoint(1549, 32),
            TrayMenuPlacement.Place(new ScreenPoint(1800, 16), MenuWidth, MenuHeight, BelowATopTaskbar));
    }

    [Fact]
    public void AMenuThatJustFitsStaysOnTheRight()
    {
        Assert.Equal(
            new ScreenPoint(1669, 32),
            TrayMenuPlacement.Place(new ScreenPoint(1669, 16), MenuWidth, MenuHeight, BelowATopTaskbar));
    }

    [Fact]
    public void AMenuThatJustFitsBelowStaysBelow()
    {
        var fullScreen = new ScreenRect(0, 0, 1920, 1080);

        Assert.Equal(
            new ScreenPoint(600, 904),
            TrayMenuPlacement.Place(new ScreenPoint(600, 904), MenuWidth, MenuHeight, fullScreen));
    }

    [Fact]
    public void TheCursorInMidScreenIsTheTopLeftCorner()
    {
        Assert.Equal(
            new ScreenPoint(600, 500),
            TrayMenuPlacement.Place(new ScreenPoint(600, 500), MenuWidth, MenuHeight, BelowATopTaskbar));
    }

    [Fact]
    public void ItCrossesUpwardsWhereTheScreenEndsFirst()
    {
        // 1000 + 176 runs past the bottom at 1080: the menu ends above the
        // cursor rather than sliding up underneath it.
        Assert.Equal(
            new ScreenPoint(600, 824),
            TrayMenuPlacement.Place(new ScreenPoint(600, 1000), MenuWidth, MenuHeight, BelowATopTaskbar));
    }

    [Fact]
    public void ItHangsFromABottomTaskbar()
    {
        // The cursor is inside the taskbar, below the working area, so the
        // menu's bottom edge meets the taskbar and its left edge the cursor.
        Assert.Equal(
            new ScreenPoint(1500, 876),
            TrayMenuPlacement.Place(new ScreenPoint(1500, 1064), MenuWidth, MenuHeight, AboveABottomTaskbar));
    }

    [Fact]
    public void AMenuTooWideForEitherSideIsHeldInsideTheWorkingArea()
    {
        var narrow = new ScreenRect(0, 32, 200, 1048);

        Assert.Equal(
            new ScreenPoint(0, 32),
            TrayMenuPlacement.Place(new ScreenPoint(100, 16), MenuWidth, MenuHeight, narrow));
    }

    [Fact]
    public void AMenuTallerThanTheWorkingAreaStartsAtItsTop()
    {
        Assert.Equal(
            new ScreenPoint(1500, 32),
            TrayMenuPlacement.Place(new ScreenPoint(1500, 16), MenuWidth, 2000, BelowATopTaskbar));
    }

    [Fact]
    public void AMonitorToTheLeftIsPlacedInItsOwnCoordinates()
    {
        // A display to the left sits at negative coordinates, e.g. x=-1600..0,
        // so its right edge is 0: a menu that would cross it flips instead of
        // spilling onto the primary display.
        var leftDisplay = new ScreenRect(-1600, 32, 1600, 1048);

        Assert.Equal(
            new ScreenPoint(-800, 32),
            TrayMenuPlacement.Place(new ScreenPoint(-800, 16), MenuWidth, MenuHeight, leftDisplay));
        Assert.Equal(
            new ScreenPoint(-351, 32),
            TrayMenuPlacement.Place(new ScreenPoint(-100, 16), MenuWidth, MenuHeight, leftDisplay));
    }
}
