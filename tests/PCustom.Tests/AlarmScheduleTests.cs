using PCustom.Core.Alarms;

namespace PCustom.Tests;

public class AlarmScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 18, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Next_time_is_today_when_still_ahead_else_tomorrow()
    {
        Assert.Equal(Now.AddMinutes(30), AlarmSchedule.NextAt(18 * 60 + 30, Now));
        Assert.Equal(Now.AddDays(1).AddHours(-11), AlarmSchedule.NextAt(7 * 60, Now));
        Assert.Equal(Now.AddDays(1), AlarmSchedule.NextAt(18 * 60, Now));
    }

    [Fact]
    public void Timer_fires_once_and_leaves_the_list()
    {
        var items = new List<AlarmItem>();
        var t = AlarmSchedule.NewTimer(TimeSpan.FromMinutes(10), AlarmAction.Toast, Now);
        items.Add(t);
        Assert.Empty(AlarmSchedule.Due(items, Now.AddMinutes(9)));
        var due = AlarmSchedule.Due(items, Now.AddMinutes(10));
        Assert.Single(due);
        Assert.Equal(FireOutcome.Fire, AlarmSchedule.Fire(items, due[0], Now.AddMinutes(10)));
        Assert.Empty(items);
    }

    [Fact]
    public void Daily_alarm_moves_to_tomorrow_and_one_time_alarm_switches_off()
    {
        var daily = AlarmSchedule.NewAlarm(18 * 60 + 5, daily: true, AlarmAction.Center, Now);
        var once = AlarmSchedule.NewAlarm(18 * 60 + 5, daily: false, AlarmAction.Center, Now);
        var items = new List<AlarmItem> { daily, once };
        var at = Now.AddMinutes(5);
        foreach (var i in AlarmSchedule.Due(items, at)) AlarmSchedule.Fire(items, i, at);
        Assert.Equal(at.AddDays(1), daily.DueAt);
        Assert.False(once.Enabled);
        Assert.Null(once.DueAt);
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public void A_power_action_long_overdue_is_missed_but_a_notice_still_fires()
    {
        var items = new List<AlarmItem>
        {
            AlarmSchedule.NewTimer(TimeSpan.FromMinutes(1), AlarmAction.Shutdown, Now),
            AlarmSchedule.NewTimer(TimeSpan.FromMinutes(1), AlarmAction.Toast, Now),
        };
        var late = Now.AddHours(3);
        var due = AlarmSchedule.Due(items, late);
        Assert.Equal(FireOutcome.Missed, AlarmSchedule.Fire(items, due[0], late));
        Assert.Equal(FireOutcome.Fire, AlarmSchedule.Fire(items, due[1], late));

        var onTime = AlarmSchedule.NewTimer(TimeSpan.FromMinutes(1), AlarmAction.Shutdown, Now);
        items.Add(onTime);
        Assert.Equal(FireOutcome.Fire, AlarmSchedule.Fire(items, onTime, Now.AddMinutes(2)));
    }

    [Fact]
    public void Disabling_clears_the_time_and_enabling_rearms_it()
    {
        var t = AlarmSchedule.NewTimer(TimeSpan.FromMinutes(20), AlarmAction.Lock, Now);
        AlarmSchedule.SetEnabled(t, false, Now.AddMinutes(5));
        Assert.Null(t.DueAt);
        Assert.Empty(AlarmSchedule.Due(new[] { t }, Now.AddHours(1)));
        AlarmSchedule.SetEnabled(t, true, Now.AddMinutes(30));
        Assert.Equal(Now.AddMinutes(50), t.DueAt);
    }

    [Fact]
    public void Normalize_keeps_paused_timers_and_repairs_bad_values()
    {
        var paused = AlarmSchedule.NewTimer(TimeSpan.FromMinutes(5), AlarmAction.Toast, Now);
        AlarmSchedule.SetEnabled(paused, false, Now);
        var items = new List<AlarmItem>
        {
            paused,
            new() { Kind = AlarmKind.Timer, Duration = TimeSpan.Zero },
            new() { Kind = AlarmKind.Alarm, MinuteOfDay = 5000, Action = (AlarmAction)99, Enabled = true },
        };
        AlarmSchedule.Normalize(items, Now);
        Assert.Equal(2, items.Count);
        Assert.Equal(24 * 60 - 1, items[1].MinuteOfDay);
        Assert.Equal(AlarmAction.Toast, items[1].Action);
        Assert.NotNull(items[1].DueAt);
    }

    [Fact]
    public void Time_left_reads_like_a_clock()
    {
        Assert.Equal("4:05", AlarmSchedule.FormatLeft(TimeSpan.FromSeconds(244.2)));
        Assert.Equal("1:02:30", AlarmSchedule.FormatLeft(new TimeSpan(1, 2, 30)));
        Assert.Equal("0:00", AlarmSchedule.FormatLeft(TimeSpan.FromSeconds(-3)));
    }
}
