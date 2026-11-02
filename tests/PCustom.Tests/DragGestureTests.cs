using PCustom.Core.Shell;

namespace PCustom.Tests;

public class DragGestureTests
{
    private static readonly PixelRect Handle = new(100, 200, 112, 290);

    private static DragGesture Pressed(int x = 106, int y = 245)
    {
        var g = new DragGesture(4);
        g.Begin(new PixelPoint(x, y), Handle);
        return g;
    }

    [Fact]
    public void Release_without_moving_is_a_click()
    {
        var g = Pressed();
        Assert.False(g.End(new PixelPoint(106, 245)));
        Assert.False(g.IsActive);
    }

    [Fact]
    public void Jitter_within_the_threshold_is_still_a_click()
    {
        var g = Pressed();
        Assert.False(g.Move(new PixelPoint(109, 247)));
        Assert.False(g.End(new PixelPoint(104, 248)));
    }

    [Fact]
    public void Exactly_the_threshold_is_not_a_drag()
    {
        var g = Pressed();
        Assert.False(g.End(new PixelPoint(110, 245)));
    }

    [Fact]
    public void Moving_past_the_threshold_is_a_drag()
    {
        var g = Pressed();
        Assert.True(g.Move(new PixelPoint(111, 245)));
        Assert.True(g.IsDragging);
    }

    [Fact]
    public void Diagonal_distance_counts_not_each_axis_alone()
    {
        var g = Pressed();
        Assert.True(g.Move(new PixelPoint(109, 249)));
    }

    [Fact]
    public void A_drag_stays_a_drag_after_coming_back_to_the_start()
    {
        var g = Pressed();
        g.Move(new PixelPoint(160, 245));
        Assert.True(g.End(new PixelPoint(106, 245)));
    }

    [Fact]
    public void Release_far_away_without_move_samples_is_a_drag()
    {
        var g = Pressed();
        Assert.True(g.End(new PixelPoint(900, 30)));
    }

    [Fact]
    public void Without_begin_nothing_is_a_drag()
    {
        var g = new DragGesture(4);
        Assert.False(g.Move(new PixelPoint(500, 500)));
        Assert.False(g.End(new PixelPoint(500, 500)));
    }

    [Fact]
    public void Cancel_resets_the_gesture()
    {
        var g = Pressed();
        g.Move(new PixelPoint(160, 245));
        g.Cancel();
        Assert.False(g.IsActive);
        Assert.False(g.IsDragging);
        Assert.False(g.End(new PixelPoint(160, 245)));
    }

    [Fact]
    public void Handle_keeps_the_grabbed_point_under_the_cursor()
    {
        var g = Pressed(106, 245);
        var r = g.HandleAt(new PixelPoint(500, 600), 12, 90);
        Assert.Equal(new PixelRect(494, 555, 506, 645), r);
    }

    [Fact]
    public void Handle_scales_the_grab_point_with_a_new_size()
    {
        // Grabbed at the middle of the width and half-way down: same fractions at 1.5x.
        var g = Pressed(106, 245);
        var r = g.HandleAt(new PixelPoint(0, 0), 18, 135);
        Assert.Equal(new PixelRect(-9, -68, 9, 67), r);
    }

    [Fact]
    public void Handle_grabbed_at_its_corner_hangs_off_the_cursor()
    {
        var g = Pressed(100, 200);
        Assert.Equal(new PixelRect(50, 60, 62, 150), g.HandleAt(new PixelPoint(50, 60), 12, 90));
    }
}
