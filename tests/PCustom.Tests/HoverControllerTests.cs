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
}
