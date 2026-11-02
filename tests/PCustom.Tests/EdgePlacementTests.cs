using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class EdgePlacementTests
{
    // The user's real layout, in physical pixels: primary in the middle (taskbar at its bottom),
    // a 1280-wide monitor to the right and a 150% monitor to the left, offset vertically.
    private static readonly MonitorArea Primary = new(@"\\.\DISPLAY5", true, new PixelRect(0, 0, 1920, 1048), 1.0);
    private static readonly MonitorArea RightMon = new(@"\\.\DISPLAY2", false, new PixelRect(1920, 46, 3200, 1038), 1.0);
    private static readonly MonitorArea LeftMon = new(@"\\.\DISPLAY1", false, new PixelRect(-2560, -293, 0, 742), 1.5);
    private static readonly MonitorArea[] Layout = [LeftMon, Primary, RightMon];

    private const double StripThick = 6;
    private const double StripLong = 70;
    private const double PanelW = 320;
    private const double PanelH = 500;

    private static (MonitorArea Monitor, EdgeSide Edge, double Offset) Snap(int x, int y) =>
        EdgePlacement.Snap(new PixelPoint(x, y), Layout, StripLong);

    // ---- Snap ----

    [Fact]
    public void Drop_near_right_edge_of_primary_snaps_right_at_its_height()
    {
        var (mon, edge, offset) = Snap(1910, 524);
        Assert.Same(Primary, mon);
        Assert.Equal(EdgeSide.Right, edge);
        Assert.Equal(524.0 / 1048, offset, 6);
    }

    [Fact]
    public void Drop_near_top_of_right_monitor_snaps_top_there()
    {
        var (mon, edge, offset) = Snap(2500, 50);
        Assert.Same(RightMon, mon);
        Assert.Equal(EdgeSide.Top, edge);
        Assert.Equal((2500.0 - 1920) / 1280, offset, 6);
    }

    [Fact]
    public void Drop_near_left_edge_of_primary_stays_on_primary_not_the_left_monitor()
    {
        var (mon, edge, _) = Snap(3, 400);
        Assert.Same(Primary, mon);
        Assert.Equal(EdgeSide.Left, edge);
    }

    [Fact]
    public void Drop_on_scaled_monitor_snaps_to_its_nearest_edge()
    {
        var (mon, edge, offset) = Snap(-2550, 0);
        Assert.Same(LeftMon, mon);
        Assert.Equal(EdgeSide.Left, edge);
        Assert.Equal(293.0 / 1035, offset, 6);
    }

    [Fact]
    public void Drop_on_primary_taskbar_snaps_to_primary_bottom()
    {
        // y = 1060 is below the primary work area (taskbar) and outside every work area.
        var (mon, edge, offset) = Snap(1000, 1060);
        Assert.Same(Primary, mon);
        Assert.Equal(EdgeSide.Bottom, edge);
        Assert.Equal(1000.0 / 1920, offset, 6);
    }

    [Fact]
    public void Drop_in_gap_outside_all_monitors_uses_nearest_monitor()
    {
        // Above the right monitor's work area (starts at y = 46): 26 px from it, 31 px from the primary.
        var (mon, edge, offset) = Snap(1950, 20);
        Assert.Same(RightMon, mon);
        Assert.Equal(EdgeSide.Top, edge);
        // Raw fraction 30/1280 would push the strip's half-length past the corner; clamped to 35/1280.
        Assert.Equal(35.0 / 1280, offset, 6);
    }

    [Fact]
    public void Drop_far_away_uses_nearest_monitor()
    {
        var (mon, edge, _) = Snap(9000, 500);
        Assert.Same(RightMon, mon);
        Assert.Equal(EdgeSide.Right, edge);
    }

    [Fact]
    public void Offset_is_clamped_near_top_corner_so_strip_stays_inside()
    {
        var (_, edge, offset) = Snap(1918, 5);
        Assert.Equal(EdgeSide.Right, edge);
        Assert.Equal(35.0 / 1048, offset, 6);
    }

    [Fact]
    public void Offset_is_clamped_near_bottom_corner_so_strip_stays_inside()
    {
        var (_, edge, offset) = Snap(5, 1040);
        Assert.Equal(EdgeSide.Left, edge);
        Assert.Equal(1 - 35.0 / 1048, offset, 6);
    }

    [Fact]
    public void Offset_clamp_uses_the_monitor_scale()
    {
        // 70 DIP at 150% is 105 px, so the half-length is 52.5 px of the 1035 px edge.
        var (mon, edge, offset) = Snap(-2558, -290);
        Assert.Same(LeftMon, mon);
        Assert.Equal(EdgeSide.Left, edge);
        Assert.Equal(52.5 / 1035, offset, 6);
    }

    [Fact]
    public void Snapped_strip_lies_where_it_was_dropped()
    {
        var (mon, edge, offset) = Snap(2500, 50);
        var r = EdgePlacement.StripRect(mon, edge, offset, StripThick, StripLong);
        Assert.Equal(new PixelRect(2465, 46, 2535, 52), r);
    }

    [Fact]
    public void Snap_with_no_monitors_throws()
    {
        Assert.Throws<ArgumentException>(() => EdgePlacement.Snap(new PixelPoint(0, 0), [], StripLong));
    }

    // ---- ResolveMonitor ----

    [Fact]
    public void Resolve_returns_saved_monitor_when_present()
    {
        Assert.Same(LeftMon, EdgePlacement.ResolveMonitor(@"\\.\DISPLAY1", Layout));
    }

    [Fact]
    public void Resolve_matches_device_name_ignoring_case()
    {
        Assert.Same(RightMon, EdgePlacement.ResolveMonitor(@"\\.\display2", Layout));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"\\.\DISPLAY9")]
    public void Resolve_falls_back_to_primary(string? saved)
    {
        Assert.Same(Primary, EdgePlacement.ResolveMonitor(saved, Layout));
    }

    [Fact]
    public void Resolve_falls_back_to_first_when_no_primary()
    {
        Assert.Same(LeftMon, EdgePlacement.ResolveMonitor(@"\\.\DISPLAY9", [LeftMon, RightMon]));
    }

    [Fact]
    public void Resolve_with_no_monitors_throws()
    {
        Assert.Throws<ArgumentException>(() => EdgePlacement.ResolveMonitor(null, []));
    }

    // ---- StripRect ----

    [Fact]
    public void Strip_on_primary_right_is_flush_and_centered_at_offset()
    {
        Assert.Equal(new PixelRect(1914, 489, 1920, 559),
            EdgePlacement.StripRect(Primary, EdgeSide.Right, 0.5, StripThick, StripLong));
    }

    [Fact]
    public void Strip_on_primary_bottom_is_rotated_and_flush()
    {
        Assert.Equal(new PixelRect(925, 1042, 995, 1048),
            EdgePlacement.StripRect(Primary, EdgeSide.Bottom, 0.5, StripThick, StripLong));
    }

    [Fact]
    public void Strip_on_scaled_monitor_uses_physical_sizes()
    {
        // 6 x 70 DIP at 150% is 9 x 105 px; center y = -293 + 0.5 * 1035 = 224.5. Halves round away from zero.
        Assert.Equal(new PixelRect(-2560, 172, -2551, 277),
            EdgePlacement.StripRect(LeftMon, EdgeSide.Left, 0.5, StripThick, StripLong));
        Assert.Equal(new PixelRect(-9, 172, 0, 277),
            EdgePlacement.StripRect(LeftMon, EdgeSide.Right, 0.5, StripThick, StripLong));
        Assert.Equal(new PixelRect(-1333, -293, -1228, -284),
            EdgePlacement.StripRect(LeftMon, EdgeSide.Top, 0.5, StripThick, StripLong));
    }

    [Fact]
    public void Strip_is_clamped_at_corners()
    {
        Assert.Equal(new PixelRect(1914, 0, 1920, 70),
            EdgePlacement.StripRect(Primary, EdgeSide.Right, 0, StripThick, StripLong));
        Assert.Equal(new PixelRect(3130, 1032, 3200, 1038),
            EdgePlacement.StripRect(RightMon, EdgeSide.Bottom, 1, StripThick, StripLong));
    }

    public static TheoryData<int, EdgeSide, double> AllPlacements()
    {
        var data = new TheoryData<int, EdgeSide, double>();
        double[] offsets = [0, 0.001, 0.35, 0.5, 0.999, 1, -1, 2, double.NaN, double.PositiveInfinity];
        for (var m = 0; m < Layout.Length; m++)
            foreach (var edge in Enum.GetValues<EdgeSide>())
                foreach (var o in offsets)
                    data.Add(m, edge, o);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllPlacements))]
    public void Strip_never_leaves_the_work_area_and_touches_its_edge(int monitor, EdgeSide edge, double offset)
    {
        var m = Layout[monitor];
        var r = EdgePlacement.StripRect(m, edge, offset, StripThick, StripLong);
        AssertInside(m.WorkArea, r);
        AssertFlush(m.WorkArea, r, edge);
        var thick = (int)Math.Round(StripThick * m.Scale, MidpointRounding.AwayFromZero);
        var len = (int)Math.Round(StripLong * m.Scale, MidpointRounding.AwayFromZero);
        var vertical = edge is EdgeSide.Left or EdgeSide.Right;
        Assert.Equal(vertical ? thick : len, r.Right - r.Left);
        Assert.Equal(vertical ? len : thick, r.Bottom - r.Top);
    }

    // ---- PanelRect ----

    [Fact]
    public void Panel_on_primary_right_is_centered_on_the_strip()
    {
        Assert.Equal(new PixelRect(1600, 274, 1920, 774),
            EdgePlacement.PanelRect(Primary, EdgeSide.Right, 0.5, PanelW, PanelH));
    }

    [Fact]
    public void Panel_on_top_edge_opens_downward()
    {
        Assert.Equal(new PixelRect(2340, 46, 2660, 546),
            EdgePlacement.PanelRect(RightMon, EdgeSide.Top, (2500.0 - 1920) / 1280, PanelW, PanelH));
    }

    [Fact]
    public void Panel_on_bottom_edge_opens_upward()
    {
        Assert.Equal(new PixelRect(800, 548, 1120, 1048),
            EdgePlacement.PanelRect(Primary, EdgeSide.Bottom, 0.5, PanelW, PanelH));
    }

    [Fact]
    public void Panel_is_clamped_near_a_corner()
    {
        Assert.Equal(new PixelRect(0, 0, 320, 500),
            EdgePlacement.PanelRect(Primary, EdgeSide.Left, 35.0 / 1048, PanelW, PanelH));
    }

    [Fact]
    public void Panel_on_scaled_monitor_uses_physical_sizes()
    {
        // 320 x 500 DIP at 150% is 480 x 750 px; center y = 224.5, so top = round(-150.5) = -151.
        Assert.Equal(new PixelRect(-480, -151, 0, 599),
            EdgePlacement.PanelRect(LeftMon, EdgeSide.Right, 0.5, PanelW, PanelH));
    }

    [Fact]
    public void Panel_larger_than_the_work_area_is_cut_to_it()
    {
        Assert.Equal(new PixelRect(2880, 46, 3200, 1038),
            EdgePlacement.PanelRect(RightMon, EdgeSide.Right, 0.9, PanelW, 5000));
    }

    [Theory]
    [MemberData(nameof(AllPlacements))]
    public void Panel_never_leaves_the_work_area_and_touches_its_edge(int monitor, EdgeSide edge, double offset)
    {
        var m = Layout[monitor];
        var r = EdgePlacement.PanelRect(m, edge, offset, PanelW, PanelH);
        AssertInside(m.WorkArea, r);
        AssertFlush(m.WorkArea, r, edge);
    }

    private static void AssertInside(PixelRect wa, PixelRect r)
    {
        Assert.True(r.Left >= wa.Left && r.Top >= wa.Top && r.Right <= wa.Right && r.Bottom <= wa.Bottom,
            $"{r} is not inside {wa}");
        Assert.True(r.Right > r.Left && r.Bottom > r.Top, $"{r} is empty");
    }

    private static void AssertFlush(PixelRect wa, PixelRect r, EdgeSide edge)
    {
        switch (edge)
        {
            case EdgeSide.Left: Assert.Equal(wa.Left, r.Left); break;
            case EdgeSide.Right: Assert.Equal(wa.Right, r.Right); break;
            case EdgeSide.Top: Assert.Equal(wa.Top, r.Top); break;
            case EdgeSide.Bottom: Assert.Equal(wa.Bottom, r.Bottom); break;
        }
    }
}
