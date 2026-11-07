using PCustom.Core.Dock;
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class SnapGroupTests
{
    private static readonly PixelRect Work = new(0, 0, 1920, 1032);

    [Fact]
    public void Two_halves_make_a_group()
    {
        var windows = new List<(nint, PixelRect)> { (1, new(0, 0, 960, 1032)), (2, new(960, 0, 1920, 1032)) };
        Assert.Equal(new nint[] { 1, 2 }, SnapGroups.GroupOf(2, Work, windows));
        Assert.Equal(new nint[] { 1, 2 }, SnapGroups.GroupOf(1, Work, windows));
    }

    [Fact]
    public void Three_columns_and_quarters_with_border_slack()
    {
        var thirds = new List<(nint, PixelRect)> { (1, new(0, 0, 640, 1032)), (2, new(644, 2, 1280, 1030)), (3, new(1278, 0, 1920, 1032)) };
        Assert.Equal(3, SnapGroups.GroupOf(3, Work, thirds)!.Count);
        var quarters = new List<(nint, PixelRect)>
        {
            (1, new(0, 0, 960, 516)), (2, new(960, 0, 1920, 516)), (3, new(0, 516, 960, 1032)), (4, new(960, 516, 1920, 1032)),
        };
        Assert.Equal(4, SnapGroups.GroupOf(4, Work, quarters)!.Count);
    }

    [Fact]
    public void Overlapping_maximized_or_partial_layouts_are_not_groups()
    {
        // One half alone with an empty side.
        Assert.Null(SnapGroups.GroupOf(1, Work, new List<(nint, PixelRect)> { (1, new(0, 0, 960, 1032)), (2, new(1200, 200, 1600, 600)) }));
        // A maximized window is not a tile.
        Assert.Null(SnapGroups.GroupOf(1, Work, new List<(nint, PixelRect)> { (1, new(-8, -8, 1928, 1040)), (2, new(960, 0, 1920, 1032)) }));
        // Two floating windows that overlap.
        Assert.Null(SnapGroups.GroupOf(1, Work, new List<(nint, PixelRect)> { (1, new(0, 0, 1200, 1032)), (2, new(700, 0, 1920, 1032)) }));
        // Not in the list.
        Assert.Null(SnapGroups.GroupOf(9, Work, new List<(nint, PixelRect)> { (1, new(0, 0, 960, 1032)), (2, new(960, 0, 1920, 1032)) }));
    }

    [Fact]
    public void A_window_covered_by_the_group_is_left_out()
    {
        var windows = new List<(nint, PixelRect)>
        {
            (1, new(0, 0, 960, 1032)), (5, new(300, 300, 1500, 900)), (2, new(960, 0, 1920, 1032)),
        };
        // 5 sits on top of both halves: the halves are the group when asked from either of them.
        Assert.Equal(new nint[] { 1, 2 }, SnapGroups.GroupOf(1, Work, windows));
        Assert.Null(SnapGroups.GroupOf(5, Work, windows));
    }
}
