using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class EdgeHitTestTests
{
    // Collapsed strip as observed on the primary monitor: 6 x 70 px flush to x = 1920.
    private static readonly PixelRect RightStrip = new(1914, 314, 1920, 384);
    private static readonly PixelRect LeftStrip = new(0, 314, 6, 384);
    private const int Inward = 20;
    private const int Pad = 65;

    private static bool Right(int x, int y) => EdgeHitTest.IsInHotZone(x, y, RightStrip, EdgeSide.Right, Inward, Pad);
    private static bool Left(int x, int y) => EdgeHitTest.IsInHotZone(x, y, LeftStrip, EdgeSide.Left, Inward, Pad);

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
}
