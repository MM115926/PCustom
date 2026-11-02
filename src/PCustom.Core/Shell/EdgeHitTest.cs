using PCustom.Core.Settings;

namespace PCustom.Core.Shell;

/// <summary>Physical-pixel rectangle, right/bottom exclusive (same convention as Win32 RECT).</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom);

public static class EdgeHitTest
{
    /// <summary>
    /// True when the cursor is in the zone that counts as hovering the collapsed strip: a band
    /// <paramref name="inwardPx"/> deep measured from the screen-edge side of the strip, padded by
    /// <paramref name="padPx"/> along the edge. It never extends past the strip's screen edge, so a
    /// cursor that has crossed onto a neighbouring monitor is outside.
    /// </summary>
    public static bool IsInHotZone(int x, int y, PixelRect strip, EdgeSide edge, int inwardPx, int padPx)
    {
        return edge switch
        {
            EdgeSide.Right => Within(x, strip.Right - inwardPx, strip.Right) && Within(y, strip.Top - padPx, strip.Bottom + padPx),
            EdgeSide.Left => Within(x, strip.Left, strip.Left + inwardPx) && Within(y, strip.Top - padPx, strip.Bottom + padPx),
            EdgeSide.Top => Within(y, strip.Top, strip.Top + inwardPx) && Within(x, strip.Left - padPx, strip.Right + padPx),
            EdgeSide.Bottom => Within(y, strip.Bottom - inwardPx, strip.Bottom) && Within(x, strip.Left - padPx, strip.Right + padPx),
            _ => false,
        };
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

    private static bool Within(int v, int from, int toExclusive) => v >= from && v < toExclusive;
}
