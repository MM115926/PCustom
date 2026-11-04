using PCustom.Core.Shell;

namespace PCustom.Core.Dock;

/// <summary>
/// Where the dock sits on the primary monitor. Sizes come in DIPs and are scaled to physical pixels;
/// rectangles are physical pixels, right/bottom exclusive.
/// </summary>
public static class DockGeometry
{
    /// <summary>
    /// The dock rectangle, centered horizontally in <paramref name="workArea"/>.
    /// <paramref name="reveal"/> 1 puts it <paramref name="marginDip"/> above the work-area bottom;
    /// 0 puts its top at <paramref name="monitorBottom"/>, entirely below the visible screen.
    /// Values in between interpolate linearly (the caller applies easing).
    /// The width is capped so the dock keeps the margin on both sides.
    /// </summary>
    public static PixelRect Place(PixelRect workArea, int monitorBottom, double widthDip, double heightDip,
        double marginDip, double scale, double reveal)
    {
        var margin = Px(marginDip, scale);
        var maxWidth = Math.Max(0, workArea.Right - workArea.Left - 2 * margin);
        var width = Math.Min(Px(widthDip, scale), maxWidth);
        var height = Px(heightDip, scale);
        var left = workArea.Left + (workArea.Right - workArea.Left - width) / 2;
        var shownTop = workArea.Bottom - margin - height;
        var t = double.IsNaN(reveal) ? 0 : Math.Clamp(reveal, 0, 1);
        var top = (int)Math.Round(monitorBottom + (shownTop - monitorBottom) * t, MidpointRounding.AwayFromZero);
        return new PixelRect(left, top, left + width, top + height);
    }

    /// <summary>
    /// True when the cursor is in the bottom <paramref name="depthPx"/> rows of the monitor. The
    /// primary's bottom edge has no monitor below it, so a cursor pushed down stops there.
    /// </summary>
    public static bool IsInRevealZone(int x, int y, PixelRect monitor, int depthPx) =>
        x >= monitor.Left && x < monitor.Right && y >= monitor.Bottom - depthPx && y < monitor.Bottom;

    /// <summary>
    /// True when the cursor counts as hovering the shown dock: inside it, or in the gap between it
    /// and the bottom of the monitor (crossing that gap must not start the hide grace).
    /// </summary>
    public static bool IsOverShownDock(int x, int y, PixelRect dock, PixelRect monitor) =>
        x >= dock.Left && x < dock.Right && y >= dock.Top && y < monitor.Bottom;

    private static int Px(double dip, double scale) =>
        Math.Max(0, (int)Math.Round(dip * scale, MidpointRounding.AwayFromZero));
}
