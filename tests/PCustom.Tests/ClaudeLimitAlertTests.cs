using PCustom.Core.Launcher;

namespace PCustom.Tests;

public class ClaudeLimitAlertTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 18, 0, 0, TimeSpan.Zero);

    private static ClaudeLimits Limits(double fiveHour, double week, double hoursToReset = 2) =>
        new(new LimitWindow(fiveHour, Now.AddHours(hoursToReset)), new LimitWindow(week, Now.AddDays(3)), Now);

    [Fact]
    public void Below_the_warning_line_there_is_no_alert()
    {
        var t = new LimitAlertTracker();
        Assert.Equal((false, false), t.Apply(Limits(79, 50), Now));
        Assert.Null(t.Current);
    }

    [Fact]
    public void Warning_then_critical_each_raise_once()
    {
        var t = new LimitAlertTracker();
        Assert.Equal((true, true), t.Apply(Limits(82, 10), Now));
        Assert.Equal(LimitLevel.Warning, t.Current!.Level);
        Assert.Equal("5 horas", t.Current.Window);
        Assert.Equal((true, false), t.Apply(Limits(85, 10), Now));
        Assert.Equal((true, true), t.Apply(Limits(96, 10), Now));
        Assert.Equal(LimitLevel.Critical, t.Current!.Level);
    }

    [Fact]
    public void The_most_used_limit_is_the_one_shown()
    {
        var alert = LimitAlertTracker.Evaluate(Limits(81, 97), Now);
        Assert.Equal("Semana", alert!.Window);
        Assert.Equal(LimitLevel.Critical, alert.Level);
    }

    [Fact]
    public void Dismissed_alert_stays_quiet_until_it_gets_worse()
    {
        var t = new LimitAlertTracker();
        t.Apply(Limits(85, 10), Now);
        Assert.True(t.Dismiss());
        Assert.Equal((false, false), t.Apply(Limits(90, 10), Now));
        Assert.Null(t.Current);
        Assert.Equal((true, true), t.Apply(Limits(95, 10), Now));
    }

    [Fact]
    public void A_window_past_its_reset_clears_the_alert()
    {
        var t = new LimitAlertTracker();
        t.Apply(Limits(99, 10, hoursToReset: 1), Now);
        Assert.Equal((true, false), t.Apply(Limits(99, 10, hoursToReset: 1), Now.AddHours(2)));
        Assert.Null(t.Current);
    }
}
