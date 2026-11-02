using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class EdgeHitTestTests
{
    // Collapsed strip as observed on the primary monitor: 6 x 70 px flush to x = 1920.
    private static readonly PixelRect RightStrip = new(1914, 314, 1920, 384);
    private static readonly PixelRect LeftStrip = new(0, 314, 6, 384);
    // Rotated strips: 70 x 6 px flush to the top (y = 46) and bottom (y = 1038) of a monitor.
    private static readonly PixelRect TopStrip = new(2300, 46, 2370, 52);
    private static readonly PixelRect BottomStrip = new(2300, 1032, 2370, 1038);
    private const int Inward = 20;
    private const int Pad = 65;

    private static bool Right(int x, int y) => EdgeHitTest.IsInHotZone(x, y, RightStrip, EdgeSide.Right, Inward, Pad);
    private static bool Left(int x, int y) => EdgeHitTest.IsInHotZone(x, y, LeftStrip, EdgeSide.Left, Inward, Pad);
    private static bool Top(int x, int y) => EdgeHitTest.IsInHotZone(x, y, TopStrip, EdgeSide.Top, Inward, Pad);
    private static bool Bottom(int x, int y) => EdgeHitTest.IsInHotZone(x, y, BottomStrip, EdgeSide.Bottom, Inward, Pad);

    [Theory]
    [InlineData(1919, 350, true)]   // inside the strip itself
    [InlineData(1900, 350, true)]   // inner boundary, inclusive (1920 - 20)
    [InlineData(1899, 350, false)]  // one px further in
    [InlineData(1905, 249, true)]   // top boundary, inclusive (314 - 65)
    [InlineData(1905, 248, false)]
    [InlineData(1905, 448, true)]   // last row before bottom boundary (384 + 65 exclusive)
    [InlineData(1905, 449, false)]
    [InlineData(1920, 350, false)]  // neighbouring monitor starts at the strip's right edge
    [InlineData(1925, 300, false)]
    public void Right_edge_zone(int x, int y, bool expected) => Assert.Equal(expected, Right(x, y));

    [Theory]
    [InlineData(0, 350, true)]
    [InlineData(19, 350, true)]     // last column inside (0 + 20 exclusive)
    [InlineData(20, 350, false)]
    [InlineData(-1, 350, false)]    // neighbouring monitor on the left
    [InlineData(-5, 300, false)]
    [InlineData(10, 249, true)]
    [InlineData(10, 248, false)]
    [InlineData(10, 448, true)]
    [InlineData(10, 449, false)]
    public void Left_edge_zone(int x, int y, bool expected) => Assert.Equal(expected, Left(x, y));

    // Expanded panel as observed (content-sized, 115 px tall): its top (294) is below the top of
    // the hot zone (249), so a cursor that opened it from (1905,264) is outside the panel.
    private static readonly PixelRect Panel = new(1620, 294, 1920, 409);

    [Theory]
    [InlineData(1905, 264, true, true)]    // hot zone above the panel still counts while shown
    [InlineData(1700, 350, true, true)]    // anywhere in the panel
    [InlineData(1700, 350, false, false)]  // panel area does not count while collapsed
    [InlineData(1925, 264, true, false)]   // neighbouring monitor
    [InlineData(1700, 264, true, false)]   // above the panel, outside the hot zone
    public void Hovering(int x, int y, bool panelShown, bool expected) =>
        Assert.Equal(expected, EdgeHitTest.IsHovering(x, y, Panel, RightStrip, panelShown, EdgeSide.Right, Inward, Pad));

    // Tick sequence from the live log: the cursor rests at (1905,264), the panel opens and is laid
    // out at 1620,294-1920,409. Testing only the panel rect made it close after the 400 ms grace and
    // reopen on the next resting tick, flickering for as long as the cursor stayed there.
    [Fact]
    public void Cursor_resting_where_it_opened_the_panel_keeps_it_open()
    {
        var hover = new HoverController(TimeSpan.Zero, TimeSpan.FromMilliseconds(400));
        var collapsed = RightStrip;
        for (var t = 0; t <= 1500; t += 16)
        {
            var shown = hover.State == HoverState.Expanded;
            var inside = EdgeHitTest.IsHovering(1905, 264, shown ? Panel : collapsed, RightStrip, shown,
                EdgeSide.Right, Inward, Pad);
            hover.Update(inside, 0, 12, TimeSpan.FromMilliseconds(t));
            if (t > 0) Assert.Equal(HoverState.Expanded, hover.State);
        }
    }

    [Theory]
    [InlineData(2330, 46, true)]    // inside the strip itself
    [InlineData(2330, 65, true)]    // last row inside (46 + 20 exclusive)
    [InlineData(2330, 66, false)]
    [InlineData(2330, 45, false)]   // above the edge: neighbouring monitor
    [InlineData(2235, 50, true)]    // left padding boundary, inclusive (2300 - 65)
    [InlineData(2234, 50, false)]
    [InlineData(2434, 50, true)]    // last column before right padding boundary (2370 + 65 exclusive)
    [InlineData(2435, 50, false)]
    public void Top_edge_zone(int x, int y, bool expected) => Assert.Equal(expected, Top(x, y));

    [Theory]
    [InlineData(2330, 1037, true)]
    [InlineData(2330, 1018, true)]  // inner boundary, inclusive (1038 - 20)
    [InlineData(2330, 1017, false)]
    [InlineData(2330, 1038, false)] // below the edge: taskbar or neighbouring monitor
    [InlineData(2235, 1030, true)]
    [InlineData(2234, 1030, false)]
    [InlineData(2434, 1030, true)]
    [InlineData(2435, 1030, false)]
    public void Bottom_edge_zone(int x, int y, bool expected) => Assert.Equal(expected, Bottom(x, y));
}
