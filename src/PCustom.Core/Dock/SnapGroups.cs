using PCustom.Core.Shell;

namespace PCustom.Core.Dock;

/// <summary>
/// Windows laid out side by side on one screen (half and half, thirds, quarters...): together they fill the
/// work area without covering each other. The dock shows such a set as one more preview, and a click on it
/// brings all of them back at once.
/// </summary>
public static class SnapGroups
{
    /// <summary>Slack for borders and rounding, in pixels.</summary>
    public const int Slack = 16;

    /// <summary>The share of the work area the set has to fill.</summary>
    public const double Fill = 0.9;

    /// <summary>
    /// The set <paramref name="target"/> is part of, top of the z-order first, or null when it is not laid out
    /// with others. <paramref name="windows"/> are the visible, not minimized windows on the work area's
    /// monitor, top of the z-order first, with their visible frames.
    /// </summary>
    public static IReadOnlyList<nint>? GroupOf(nint target, PixelRect work, IReadOnlyList<(nint Handle, PixelRect Bounds)> windows)
    {
        var workArea = Area(work);
        if (workArea <= 0) return null;
        var tiles = windows.Where(w => Tiles(w.Bounds, work, workArea)).ToList();
        var first = tiles.FindIndex(w => w.Handle == target);
        if (first < 0) return null;

        var group = new List<(nint Handle, PixelRect Bounds)> { tiles[first] };
        foreach (var w in tiles)
            if (w.Handle != target && group.All(g => !Covers(g.Bounds, w.Bounds))) group.Add(w);
        if (group.Count < 2) return null;
        var filled = group.Sum(g => Area(Clip(g.Bounds, work)));
        if (filled < workArea * Fill) return null;
        return tiles.Where(t => group.Any(g => g.Handle == t.Handle)).Select(t => t.Handle).ToList();
    }

    // Inside the work area, and neither a sliver nor (nearly) the whole of it.
    private static bool Tiles(PixelRect r, PixelRect work, long workArea)
    {
        if (r.Left < work.Left - Slack || r.Top < work.Top - Slack || r.Right > work.Right + Slack || r.Bottom > work.Bottom + Slack) return false;
        var area = Area(Clip(r, work));
        return area >= workArea * 0.1 && area <= workArea * 0.95;
    }

    private static bool Covers(PixelRect a, PixelRect b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > Slack
        && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > Slack;

    private static PixelRect Clip(PixelRect r, PixelRect work) => new(
        Math.Max(r.Left, work.Left), Math.Max(r.Top, work.Top), Math.Min(r.Right, work.Right), Math.Min(r.Bottom, work.Bottom));

    private static long Area(PixelRect r) => (long)Math.Max(0, r.Right - r.Left) * Math.Max(0, r.Bottom - r.Top);
}
