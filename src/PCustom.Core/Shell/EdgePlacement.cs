using PCustom.Core.Settings;

namespace PCustom.Core.Shell;

/// <summary>
/// Where the strip and its panel go: which monitor, which edge of its work area, and where along
/// that edge. All rectangles are physical pixels; sizes come in DIPs and are scaled per monitor.
/// The offset is the strip's center along the edge as a fraction of the work-area edge length
/// (y for Left/Right, x for Top/Bottom).
/// </summary>
public static class EdgePlacement
{
    /// <summary>
    /// Snaps a drop point to the nearest edge of the monitor it landed on (or, if it landed outside
    /// every work area, of the nearest monitor). The returned offset keeps a strip
    /// <paramref name="stripLengthDip"/> long entirely inside that edge.
    /// </summary>
    public static (MonitorArea Monitor, EdgeSide Edge, double Offset) Snap(
        PixelPoint drop, IReadOnlyList<MonitorArea> monitors, double stripLengthDip)
    {
        if (monitors.Count == 0) throw new ArgumentException("At least one monitor is required.", nameof(monitors));

        var monitor = monitors[0];
        var best = long.MaxValue;
        foreach (var m in monitors)
        {
            var d = DistanceSquared(drop, m.WorkArea);
            if (d < best)
            {
                best = d;
                monitor = m;
            }
        }

        var wa = monitor.WorkArea;
        // Points outside the work area (taskbar, gaps between monitors) are pulled onto it first.
        var x = Math.Clamp(drop.X, wa.Left, Math.Max(wa.Left, wa.Right - 1));
        var y = Math.Clamp(drop.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - 1));

        var edge = EdgeSide.Right;
        var nearest = wa.Right - 1 - x;
        if (x - wa.Left < nearest) (edge, nearest) = (EdgeSide.Left, x - wa.Left);
        if (y - wa.Top < nearest) (edge, nearest) = (EdgeSide.Top, y - wa.Top);
        if (wa.Bottom - 1 - y < nearest) edge = EdgeSide.Bottom;

        var vertical = IsVertical(edge);
        var edgeLength = vertical ? wa.Bottom - wa.Top : wa.Right - wa.Left;
        if (edgeLength <= 0) return (monitor, edge, 0.5);

        var raw = vertical ? (double)(y - wa.Top) / edgeLength : (double)(x - wa.Left) / edgeLength;
        var half = Math.Min(ToPx(stripLengthDip, monitor.Scale), edgeLength) / 2.0 / edgeLength;
        return (monitor, edge, Math.Clamp(raw, half, 1 - half));
    }

    /// <summary>The saved monitor if it is still connected, else the primary, else the first one.</summary>
    public static MonitorArea ResolveMonitor(string? deviceName, IReadOnlyList<MonitorArea> monitors)
    {
        if (monitors.Count == 0) throw new ArgumentException("At least one monitor is required.", nameof(monitors));
        if (!string.IsNullOrEmpty(deviceName))
        {
            foreach (var m in monitors)
                if (string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase)) return m;
        }
        foreach (var m in monitors)
            if (m.IsPrimary) return m;
        return monitors[0];
    }

    /// <summary>
    /// The collapsed strip: <paramref name="thicknessDip"/> deep from the edge and
    /// <paramref name="lengthDip"/> along it, centered at <paramref name="offset"/> and kept inside the work area.
    /// </summary>
    public static PixelRect StripRect(MonitorArea m, EdgeSide edge, double offset, double thicknessDip, double lengthDip) =>
        Flush(m, edge, offset, ToPx(thicknessDip, m.Scale), ToPx(lengthDip, m.Scale));

    /// <summary>
    /// The expanded panel, flush to the same edge and centered on the strip along it, kept inside the
    /// work area. Width is horizontal and height vertical for every edge, so on Top it opens downward
    /// and on Bottom upward.
    /// </summary>
    public static PixelRect PanelRect(MonitorArea m, EdgeSide edge, double offset, double panelWidthDip, double panelHeightDip)
    {
        var w = ToPx(panelWidthDip, m.Scale);
        var h = ToPx(panelHeightDip, m.Scale);
        return IsVertical(edge) ? Flush(m, edge, offset, w, h) : Flush(m, edge, offset, h, w);
    }

    private static PixelRect Flush(MonitorArea m, EdgeSide edge, double offset, int depthPx, int alongPx)
    {
        var wa = m.WorkArea;
        var vertical = IsVertical(edge);
        var edgeStart = vertical ? wa.Top : wa.Left;
        var edgeLength = Math.Max(0, vertical ? wa.Bottom - wa.Top : wa.Right - wa.Left);
        var depthRoom = Math.Max(0, vertical ? wa.Right - wa.Left : wa.Bottom - wa.Top);

        var along = Math.Min(alongPx, edgeLength);
        var depth = Math.Min(depthPx, depthRoom);
        var fraction = double.IsNaN(offset) ? 0.5 : Math.Clamp(offset, 0, 1);
        var start = Round(edgeStart + fraction * edgeLength - along / 2.0);
        start = Math.Clamp(start, edgeStart, edgeStart + edgeLength - along);

        return edge switch
        {
            EdgeSide.Left => new PixelRect(wa.Left, start, wa.Left + depth, start + along),
            EdgeSide.Right => new PixelRect(wa.Right - depth, start, wa.Right, start + along),
            EdgeSide.Top => new PixelRect(start, wa.Top, start + along, wa.Top + depth),
            EdgeSide.Bottom => new PixelRect(start, wa.Bottom - depth, start + along, wa.Bottom),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null),
        };
    }

    private static bool IsVertical(EdgeSide edge) => edge is EdgeSide.Left or EdgeSide.Right;

    private static int ToPx(double dip, double scale) => Math.Max(0, Round(dip * scale));

    private static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    private static long DistanceSquared(PixelPoint p, PixelRect r)
    {
        long dx = p.X < r.Left ? r.Left - p.X : p.X >= r.Right ? p.X - (r.Right - 1) : 0;
        long dy = p.Y < r.Top ? r.Top - p.Y : p.Y >= r.Bottom ? p.Y - (r.Bottom - 1) : 0;
        return dx * dx + dy * dy;
    }
}
