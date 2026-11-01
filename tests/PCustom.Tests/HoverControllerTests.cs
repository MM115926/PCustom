using PCustom.Core.Shell;

namespace PCustom.Tests;

public class HoverControllerTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);
    private static HoverController New() => new(Ms(250), Ms(400));

    [Fact]
    public void Expands_only_after_dwell()
    {
        var h = New();
        Assert.False(h.Update(true, Ms(0)));
        Assert.False(h.Update(true, Ms(240)));
        Assert.True(h.Update(true, Ms(250)));
        Assert.Equal(HoverState.Expanded, h.State);
    }

    [Fact]
    public void Brief_pass_does_not_expand()
    {
        var h = New();
        h.Update(true, Ms(0));
        h.Update(false, Ms(100));
        Assert.False(h.Update(true, Ms(300)));
        Assert.Equal(HoverState.Collapsed, h.State);
    }

    [Fact]
    public void Collapses_after_grace_and_reentry_cancels()
    {
        var h = New();
        h.Update(true, Ms(0));
        h.Update(true, Ms(250));
        Assert.False(h.Update(false, Ms(300)));
        Assert.False(h.Update(true, Ms(600)));
        Assert.False(h.Update(false, Ms(700)));
        Assert.False(h.Update(false, Ms(1000)));
        Assert.True(h.Update(false, Ms(1100)));
        Assert.Equal(HoverState.Collapsed, h.State);
    }

    [Fact]
    public void ForceCollapse_resets()
    {
        var h = New();
        h.Update(true, Ms(0));
        h.Update(true, Ms(250));
        h.ForceCollapse();
        Assert.Equal(HoverState.Collapsed, h.State);
        Assert.False(h.Update(true, Ms(300)));
    }

    private const double Rest = 12;

    [Fact]
    public void Zero_dwell_resting_pointer_expands_on_first_sample()
    {
        var h = new HoverController(TimeSpan.Zero, Ms(400));
        Assert.True(h.Update(true, 0, Rest, Ms(0)));
        Assert.Equal(HoverState.Expanded, h.State);
    }

    [Fact]
    public void Fast_pointer_in_zone_does_not_expand_until_it_rests()
    {
        var h = new HoverController(TimeSpan.Zero, Ms(400));
        Assert.False(h.Update(true, 35, Rest, Ms(0)));
        Assert.False(h.Update(true, 12.5, Rest, Ms(16)));
        Assert.Equal(HoverState.Collapsed, h.State);
        Assert.True(h.Update(true, 12, Rest, Ms(32))); // threshold is inclusive
    }

    [Fact]
    public void Fast_movement_inside_expanded_panel_keeps_it_open()
    {
        var h = new HoverController(TimeSpan.Zero, Ms(400));
        h.Update(true, 0, Rest, Ms(0));
        Assert.False(h.Update(true, 80, Rest, Ms(16)));
        Assert.False(h.Update(true, 80, Rest, Ms(1000)));
        Assert.Equal(HoverState.Expanded, h.State);
    }

    [Fact]
    public void Speed_gate_still_respects_dwell_when_configured()
    {
        var h = New();
        h.Update(true, 0, Rest, Ms(0));
        h.Update(true, 50, Rest, Ms(100)); // a fast sample restarts the dwell
        Assert.False(h.Update(true, 0, Rest, Ms(300)));
        Assert.True(h.Update(true, 0, Rest, Ms(550)));
    }
}
