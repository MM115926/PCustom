using PCustom.Core.Settings;

namespace PCustom.Core.Shell;

/// <summary>Physical-pixel rectangle, right/bottom exclusive (same convention as Win32 RECT).</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom);

public static class EdgeHitTest
{
    /// <summary>
    /// True when the cursor is in the zone that counts as hovering the collapsed strip: a band
    /// <paramref name="inwardPx"/> wide measured from the screen-edge side of the strip, padded
    /// vertically. It never extends past the strip's screen edge, so a cursor that has crossed
    /// onto a neighbouring monitor is outside.
    /// </summary>
    public static bool IsInHotZone(int x, int y, PixelRect strip, EdgeSide edge, int inwardPx, int padPx)
    {
        var (left, right) = edge == EdgeSide.Right
            ? (strip.Right - inwardPx, strip.Right)
            : (strip.Left, strip.Left + inwardPx);
        return x >= left && x < right && y >= strip.Top - padPx && y < strip.Bottom + padPx;
    }

    /// <summary>
    /// True when the cursor counts as hovering the widget. The hot zone always counts: it is taller
    /// than the strip and the expanded panel is sized to its content, so the panel need not cover
    /// the spot that opened it, and a cursor resting there must keep it open. While the panel is
    /// shown (expanded or closing), anywhere in <paramref name="window"/> counts as well.
    /// </summary>
    public static bool IsHovering(int x, int y, PixelRect window, PixelRect strip, bool panelShown,
        EdgeSide edge, int inwardPx, int padPx) =>
        IsInHotZone(x, y, strip, edge, inwardPx, padPx)
        || (panelShown && x >= window.Left && x < window.Right && y >= window.Top && y < window.Bottom);
}
