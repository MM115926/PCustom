using PCustom.Core.Settings;

namespace PCustom.Core.Shell;

public static class DockCoexistence
{
    /// <summary>
    /// The dock owns the bottom edge of the primary monitor (its reveal zone and its surface). While
    /// it is enabled, an edge widget asked to sit there goes to the right edge instead; every other
    /// placement is kept.
    /// </summary>
    public static EdgeSide WidgetEdge(EdgeSide requested, bool onPrimary, bool dockEnabled) =>
        dockEnabled && onPrimary && requested == EdgeSide.Bottom ? EdgeSide.Right : requested;
}
