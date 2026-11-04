using System.Globalization;
using PCustom.Core.Dock;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.Tests;

public class DockTextTests
{
    [Fact]
    public void Formats_do_not_depend_on_the_current_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            var t = new DateTime(2026, 11, 2, 7, 5, 9);
            Assert.Equal("07:05", DockText.Time(t));
            Assert.Equal("02/11/2026", DockText.Date(t));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Next_minute_delay()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), DockText.UntilNextMinute(new DateTime(2026, 1, 1, 10, 0, 59, 500)));
        Assert.Equal(TimeSpan.FromSeconds(60), DockText.UntilNextMinute(new DateTime(2026, 1, 1, 10, 0, 0)));
    }
}

public class DockCoexistenceTests
{
    [Fact]
    public void Bottom_of_the_primary_goes_right_while_the_dock_is_on()
    {
        Assert.Equal(EdgeSide.Right, DockCoexistence.WidgetEdge(EdgeSide.Bottom, onPrimary: true, dockEnabled: true));
    }

    [Theory]
    [InlineData(EdgeSide.Bottom, false, true)]
    [InlineData(EdgeSide.Bottom, true, false)]
    [InlineData(EdgeSide.Top, true, true)]
    [InlineData(EdgeSide.Left, true, true)]
    [InlineData(EdgeSide.Right, true, true)]
    public void Everything_else_is_kept(EdgeSide edge, bool onPrimary, bool dockEnabled) =>
        Assert.Equal(edge, DockCoexistence.WidgetEdge(edge, onPrimary, dockEnabled));
}
