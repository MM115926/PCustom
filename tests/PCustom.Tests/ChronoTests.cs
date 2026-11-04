using PCustom.Core.Shell;
using Xunit;

namespace PCustom.Tests;

public class ChronoTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Counts_only_while_running()
    {
        var c = new Chrono();
        Assert.False(c.Used);
        c.Start(S(10));
        Assert.Equal(S(5), c.Elapsed(S(15)));
        c.Pause(S(15));
        Assert.Equal(S(5), c.Elapsed(S(100)));
        c.Start(S(100));
        Assert.Equal(S(7), c.Elapsed(S(102)));
        Assert.True(c.Running);
    }

    [Fact]
    public void Start_twice_keeps_the_first_start_and_pause_twice_is_harmless()
    {
        var c = new Chrono();
        c.Start(S(0));
        c.Start(S(5));
        c.Pause(S(10));
        c.Pause(S(20));
        Assert.Equal(S(10), c.Elapsed(S(30)));
    }

    [Fact]
    public void Laps_keep_totals_and_splits_and_only_while_running()
    {
        var c = new Chrono();
        c.Lap(S(1));
        Assert.Empty(c.Laps);
        c.Start(S(0));
        c.Lap(S(4));
        c.Lap(S(10));
        c.Pause(S(12));
        c.Lap(S(13));
        Assert.Equal(new[] { S(4), S(10) }, c.Laps);
        Assert.Equal(S(4), c.Split(0));
        Assert.Equal(S(6), c.Split(1));
    }

    [Fact]
    public void Reset_clears_everything()
    {
        var c = new Chrono();
        c.Start(S(0));
        c.Lap(S(3));
        c.Reset();
        Assert.False(c.Used);
        Assert.False(c.Running);
        Assert.Empty(c.Laps);
        Assert.Equal(TimeSpan.Zero, c.Elapsed(S(50)));
    }

    [Fact]
    public void Formats_minutes_hours_and_tenths()
    {
        Assert.Equal("00:00,0", Chrono.Format(TimeSpan.Zero));
        Assert.Equal("03:12,4", Chrono.Format(new TimeSpan(0, 0, 3, 12, 480)));
        Assert.Equal("1:03:12,9", Chrono.Format(new TimeSpan(0, 1, 3, 12, 950)));
        Assert.Equal("03:12", Chrono.Format(new TimeSpan(0, 0, 3, 12, 480), tenths: false));
        Assert.Equal("00:00,0", Chrono.Format(S(-1)));
    }
}
