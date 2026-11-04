using PCustom.Core.Dock;
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class DockGeometryTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect AutoHideWorkArea = new(0, 0, 1920, 1080);
    private static readonly PixelRect TaskbarWorkArea = new(0, 0, 1920, 1032);

    [Fact]
    public void Shown_dock_is_centered_above_the_bottom_with_margin()
    {
        var r = DockGeometry.Place(AutoHideWorkArea, Monitor.Bottom, 600, 56, 8, 1.0, 1);
        Assert.Equal(new PixelRect(660, 1016, 1260, 1072), r);
    }

    [Fact]
    public void Hidden_dock_starts_at_the_monitor_bottom()
    {
        var r = DockGeometry.Place(AutoHideWorkArea, Monitor.Bottom, 600, 56, 8, 1.0, 0);
        Assert.Equal(1080, r.Top);
        Assert.Equal(1136, r.Bottom);
    }

    [Fact]
    public void Half_reveal_interpolates_the_top()
    {
        var r = DockGeometry.Place(AutoHideWorkArea, Monitor.Bottom, 600, 56, 8, 1.0, 0.5);
        Assert.Equal(1048, r.Top);
    }

    [Fact]
    public void Scales_sizes_and_follows_the_work_area_when_the_native_taskbar_is_shown()
    {
        var r = DockGeometry.Place(TaskbarWorkArea, Monitor.Bottom, 600, 56, 8, 1.5, 1);
        Assert.Equal(900, r.Right - r.Left);
        Assert.Equal(84, r.Bottom - r.Top);
        Assert.Equal(1032 - 12, r.Bottom);
    }

    [Fact]
    public void Width_is_capped_to_keep_the_side_margins()
    {
        var r = DockGeometry.Place(AutoHideWorkArea, Monitor.Bottom, 5000, 56, 8, 1.0, 1);
        Assert.Equal(8, r.Left);
        Assert.Equal(1912, r.Right);
    }

    [Fact]
    public void Reveal_is_clamped()
    {
        Assert.Equal(1016, DockGeometry.Place(AutoHideWorkArea, 1080, 600, 56, 8, 1.0, 3).Top);
        Assert.Equal(1080, DockGeometry.Place(AutoHideWorkArea, 1080, 600, 56, 8, 1.0, -1).Top);
        Assert.Equal(1080, DockGeometry.Place(AutoHideWorkArea, 1080, 600, 56, 8, 1.0, double.NaN).Top);
    }

    [Theory]
    [InlineData(500, 1079, true)]
    [InlineData(500, 1078, true)]
    [InlineData(500, 1077, false)]
    [InlineData(0, 1079, true)]
    [InlineData(1919, 1079, true)]
    [InlineData(1920, 1079, false)] // right-hand monitor
    [InlineData(-1, 1079, false)]   // left-hand monitor
    public void Reveal_zone_is_the_bottom_rows_of_the_monitor(int x, int y, bool expected) =>
        Assert.Equal(expected, DockGeometry.IsInRevealZone(x, y, Monitor, 2));

    [Theory]
    [InlineData(700, 1020, true)]
    [InlineData(700, 1075, true)]  // gap below the dock
    [InlineData(700, 1010, false)] // above
    [InlineData(650, 1040, false)] // left of it
    public void Shown_dock_hover_includes_the_gap_below(int x, int y, bool expected)
    {
        var dock = new PixelRect(660, 1016, 1260, 1072);
        Assert.Equal(expected, DockGeometry.IsOverShownDock(x, y, dock, Monitor));
    }
}
