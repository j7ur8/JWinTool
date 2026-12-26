using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace JWinTool.App;

/// <summary>
/// Draws the notification-area icon in code. macOS gets an adaptive template
/// image from an SF Symbol; Windows tray icons are not recoloured by the shell,
/// so the glyph is a filled dark tile with a white outline inside, which stays
/// legible against both light and dark taskbars.
/// </summary>
internal static class TrayIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon Create()
    {
        const int size = 32;

        using var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);

            using var background = new SolidBrush(Color.FromArgb(31, 41, 55));
            using var tile = RoundedRectangle(new Rectangle(1, 1, 30, 30), 7);
            graphics.FillPath(background, tile);

            using var pen = new Pen(Color.White, 2f);
            graphics.DrawRectangle(pen, 7, 8, 18, 12);
            graphics.DrawLine(pen, 16, 20, 16, 24);
            graphics.DrawLine(pen, 11, 24, 21, 24);
        }

        var handle = bitmap.GetHicon();
        try
        {
            // FromHandle does not own the HICON, so clone an independent icon
            // before releasing it.
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();

        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        return path;
    }
}
