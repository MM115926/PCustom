using PCustom.Core.Shell;
using Xunit;

namespace PCustom.Tests;

public class WellbeingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Ping_summary_counts_losses_and_ignores_them_in_the_times()
    {
        var s = PingSummary.Of(new long?[] { 20, null, 30, 10 });
        Assert.Equal(20, s.Average);
        Assert.Equal(10, s.Best);
        Assert.Equal(30, s.Worst);
        Assert.Equal(25, s.LossPercent);
        Assert.Equal(4, s.Count);
    }

    [Fact]
    public void Ping_summary_of_nothing_or_all_lost()
    {
        Assert.Equal(0, PingSummary.Of(Array.Empty<long?>()).Count);
        var lost = PingSummary.Of(new long?[] { null, null });
        Assert.Null(lost.Average);
        Assert.Equal(100, lost.LossPercent);
    }

    [Fact]
    public void Eye_break_after_twenty_minutes_of_use_then_again_twenty_later()
    {
        var e = new EyeBreak();
        Assert.False(e.Next(T0, TimeSpan.Zero));
        Assert.False(e.Next(T0.AddMinutes(19), TimeSpan.FromSeconds(10)));
        Assert.True(e.Next(T0.AddMinutes(20), TimeSpan.FromSeconds(10)));
        Assert.False(e.Next(T0.AddMinutes(39), TimeSpan.Zero));
        Assert.True(e.Next(T0.AddMinutes(40), TimeSpan.Zero));
    }

    [Fact]
    public void Eye_break_count_starts_again_after_time_away()
    {
        var e = new EyeBreak();
        e.Next(T0, TimeSpan.Zero);
        Assert.False(e.Next(T0.AddMinutes(15), TimeSpan.FromMinutes(6)));
        Assert.False(e.Next(T0.AddMinutes(25), TimeSpan.Zero));
        Assert.True(e.Next(T0.AddMinutes(35), TimeSpan.Zero));
    }

    [Fact]
    public void Eye_break_restart_postpones()
    {
        var e = new EyeBreak();
        e.Next(T0, TimeSpan.Zero);
        e.Restart(T0.AddMinutes(19));
        Assert.False(e.Next(T0.AddMinutes(21), TimeSpan.Zero));
    }
}
