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
}
