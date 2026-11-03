namespace PCustom.Core.Alarms;

public enum AlarmKind { Alarm, Timer }

/// <summary>What happens when it goes off.</summary>
public enum AlarmAction { Toast, Center, Lock, Sleep, Shutdown, Restart }

public sealed class AlarmItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public AlarmKind Kind { get; set; }
    public AlarmAction Action { get; set; } = AlarmAction.Toast;
    public bool Enabled { get; set; } = true;

    /// <summary>Alarm: time of day it rings (local), in minutes after midnight.</summary>
    public int MinuteOfDay { get; set; }

    /// <summary>Alarm: rings every day instead of once.</summary>
    public bool Daily { get; set; }

    /// <summary>Timer: its length, for showing and restarting it.</summary>
    public TimeSpan Duration { get; set; }

    /// <summary>When it next goes off; null while disabled.</summary>
    public DateTimeOffset? DueAt { get; set; }
}

public enum FireOutcome { Fire, Missed }

/// <summary>Scheduling rules for alarms and timers; the clock is passed in so they can be tested.</summary>
public static class AlarmSchedule
{
    public const int MaxItems = 20;

    /// <summary>Power actions run only this close to their time: a shutdown hours late (the PC was off) would surprise.</summary>
    public static readonly TimeSpan PowerGrace = TimeSpan.FromMinutes(2);

    public static bool IsPower(AlarmAction a) => a is AlarmAction.Sleep or AlarmAction.Shutdown or AlarmAction.Restart;

    /// <summary>The next time the clock reads <paramref name="minuteOfDay"/>, strictly after <paramref name="now"/>.</summary>
    public static DateTimeOffset NextAt(int minuteOfDay, DateTimeOffset now)
    {
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset).AddMinutes(minuteOfDay);
        return today > now ? today : today.AddDays(1);
    }

    public static AlarmItem NewAlarm(int minuteOfDay, bool daily, AlarmAction action, DateTimeOffset now) => new()
    {
        Kind = AlarmKind.Alarm, MinuteOfDay = Math.Clamp(minuteOfDay, 0, 24 * 60 - 1), Daily = daily, Action = action,
        DueAt = NextAt(Math.Clamp(minuteOfDay, 0, 24 * 60 - 1), now),
    };

    public static AlarmItem NewTimer(TimeSpan duration, AlarmAction action, DateTimeOffset now) => new()
    {
        Kind = AlarmKind.Timer, Duration = duration, Action = action, DueAt = now + duration,
    };

    /// <summary>Turns an item on or off; an alarm turned on goes to its next time, a timer starts over.</summary>
    public static void SetEnabled(AlarmItem item, bool on, DateTimeOffset now)
    {
        item.Enabled = on;
        item.DueAt = !on ? null
            : item.Kind == AlarmKind.Alarm ? NextAt(item.MinuteOfDay, now)
            : now + item.Duration;
    }

    /// <summary>The items due now, earliest first.</summary>
    public static List<AlarmItem> Due(IEnumerable<AlarmItem> items, DateTimeOffset now) =>
        items.Where(i => i.Enabled && i.DueAt is { } at && at <= now).OrderBy(i => i.DueAt).ToList();

    /// <summary>
    /// Records that a due item went off (or was missed) and returns whether its action should run.
    /// A timer leaves the list; a daily alarm moves to tomorrow; a one-time alarm is switched off.
    /// </summary>
    public static FireOutcome Fire(List<AlarmItem> items, AlarmItem item, DateTimeOffset now)
    {
        var late = item.DueAt is { } at ? now - at : TimeSpan.Zero;
        var outcome = IsPower(item.Action) && late > PowerGrace ? FireOutcome.Missed : FireOutcome.Fire;
        if (item.Kind == AlarmKind.Timer) items.Remove(item);
        else if (item.Daily) item.DueAt = NextAt(item.MinuteOfDay, now);
        else
        {
            item.Enabled = false;
            item.DueAt = null;
        }
        return outcome;
    }

    /// <summary>Puts a fired notice back for <paramref name="snooze"/> as a one-off timer with the same action.</summary>
    public static AlarmItem Snooze(List<AlarmItem> items, AlarmAction action, TimeSpan snooze, DateTimeOffset now)
    {
        var timer = NewTimer(snooze, action, now);
        items.Add(timer);
        return timer;
    }

    /// <summary>Repairs hand-edited or corrupt lists in place.</summary>
    public static void Normalize(List<AlarmItem> items, DateTimeOffset now)
    {
        items.RemoveAll(i => i is null || (i.Kind == AlarmKind.Timer && i.Duration <= TimeSpan.Zero));
        foreach (var i in items)
        {
            i.MinuteOfDay = Math.Clamp(i.MinuteOfDay, 0, 24 * 60 - 1);
            if (!Enum.IsDefined(i.Action)) i.Action = AlarmAction.Toast;
            if (i.Kind == AlarmKind.Alarm && i.Enabled && i.DueAt is null) i.DueAt = NextAt(i.MinuteOfDay, now);
        }
        if (items.Count > MaxItems) items.RemoveRange(MaxItems, items.Count - MaxItems);
    }

    /// <summary>"4:05" under an hour, "1:02:30" above.</summary>
    public static string FormatLeft(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        var seconds = (int)Math.Ceiling(left.TotalSeconds);
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    public static string ActionName(AlarmAction a) => a switch
    {
        AlarmAction.Toast => "Aviso pequeño",
        AlarmAction.Center => "Aviso en el centro",
        AlarmAction.Lock => "Bloquear",
        AlarmAction.Sleep => "Suspender",
        AlarmAction.Shutdown => "Apagar",
        AlarmAction.Restart => "Reiniciar",
        _ => a.ToString(),
    };
}
