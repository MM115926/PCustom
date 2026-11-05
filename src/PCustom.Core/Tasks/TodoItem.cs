namespace PCustom.Core.Tasks;

public enum Repeat { Never, Daily, Weekdays, Weekly, Monthly }

public enum TodoFilter { Pending, Today, Done }

public sealed class TodoItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = "";

    public string Notes { get; set; } = "";

    /// <summary>When it is due (local); null: no date.</summary>
    public DateTimeOffset? Due { get; set; }

    /// <summary>The due time matters (otherwise only the day).</summary>
    public bool HasTime { get; set; }

    /// <summary>A notice pops up at the due time (needs <see cref="HasTime"/>).</summary>
    public bool Remind { get; set; }

    /// <summary>The notice for the current due time already showed.</summary>
    public bool Reminded { get; set; }

    public Repeat Repeat { get; set; } = Repeat.Never;

    /// <summary>A colour marker, "#RRGGBB", or null.</summary>
    public string? Color { get; set; }

    public bool Done { get; set; }

    public DateTimeOffset? DoneAt { get; set; }

    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
}

/// <summary>Rules for the task list; the clock is passed in so they can be tested.</summary>
public static class TodoSchedule
{
    public const int MaxItems = 200;
    public const int MaxTitle = 200;

    public static readonly IReadOnlyList<string> Colors = new[] { "#E5534B", "#E0A030", "#57AB5A", "#539BF5", "#B083F0" };

    /// <summary>
    /// Ticks a task off. A repeating one does not finish: it moves to its next date after now
    /// (keeping the time of day) and its reminder arms again. Returns whether it stays pending.
    /// </summary>
    public static bool Complete(TodoItem item, DateTimeOffset now)
    {
        if (item.Repeat == Repeat.Never || item.Due is null)
        {
            item.Done = true;
            item.DoneAt = now;
            return false;
        }
        var next = item.Due.Value;
        var limit = 0;
        do next = Next(next, item.Repeat);
        while (next <= now && ++limit < 5000);
        item.Due = next;
        item.Reminded = false;
        return true;
    }

    public static void Reopen(TodoItem item)
    {
        item.Done = false;
        item.DoneAt = null;
    }

    public static DateTimeOffset Next(DateTimeOffset from, Repeat repeat) => repeat switch
    {
        Repeat.Daily => from.AddDays(1),
        Repeat.Weekly => from.AddDays(7),
        Repeat.Monthly => from.AddMonths(1),
        Repeat.Weekdays => from.DayOfWeek switch
        {
            DayOfWeek.Friday => from.AddDays(3),
            DayOfWeek.Saturday => from.AddDays(2),
            _ => from.AddDays(1),
        },
        _ => from,
    };

    /// <summary>Tasks whose reminder is due now and has not shown yet.</summary>
    public static List<TodoItem> DueReminders(IEnumerable<TodoItem> items, DateTimeOffset now) =>
        items.Where(i => !i.Done && i.Remind && i.HasTime && !i.Reminded && i.Due is { } d && d <= now).OrderBy(i => i.Due).ToList();

    /// <summary>The list for a filter: pending by date (dated first, earliest first), done newest first.</summary>
    public static List<TodoItem> View(IEnumerable<TodoItem> items, TodoFilter filter, DateTimeOffset now)
    {
        var endOfToday = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset).AddDays(1);
        return filter switch
        {
            TodoFilter.Done => items.Where(i => i.Done).OrderByDescending(i => i.DoneAt).ToList(),
            TodoFilter.Today => items.Where(i => !i.Done && i.Due is { } d && d < endOfToday).OrderBy(i => i.Due).ToList(),
            _ => items.Where(i => !i.Done).OrderBy(i => i.Due is null).ThenBy(i => i.Due).ThenBy(i => i.Created).ToList(),
        };
    }

    public static bool IsOverdue(TodoItem item, DateTimeOffset now)
    {
        if (item.Done || item.Due is not { } d) return false;
        if (item.HasTime) return d < now;
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        return d < today;
    }

    /// <summary>"Hoy 18:30", "Mañana", "lun 12 nov", "Ayer"…</summary>
    public static string DescribeDue(TodoItem item, DateTimeOffset now)
    {
        if (item.Due is not { } d) return "";
        var day = (d.Date - now.Date).Days;
        var name = day switch
        {
            0 => "Hoy",
            1 => "Mañana",
            -1 => "Ayer",
            > 1 and < 7 => d.ToString("dddd", System.Globalization.CultureInfo.GetCultureInfo("es-ES")),
            _ => d.ToString(d.Year == now.Year ? "d MMM" : "d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-ES")),
        };
        name = char.ToUpper(name[0]) + name[1..];
        return item.HasTime ? $"{name} {d:HH:mm}" : name;
    }

    public static string RepeatName(Repeat r) => r switch
    {
        Repeat.Daily => "Cada día",
        Repeat.Weekdays => "De lunes a viernes",
        Repeat.Weekly => "Cada semana",
        Repeat.Monthly => "Cada mes",
        _ => "No se repite",
    };

    /// <summary>Repairs hand-edited or corrupt lists in place.</summary>
    public static void Normalize(List<TodoItem> items)
    {
        items.RemoveAll(i => i is null || string.IsNullOrWhiteSpace(i.Title));
        foreach (var i in items)
        {
            i.Title = i.Title.Trim();
            if (i.Title.Length > MaxTitle) i.Title = i.Title[..MaxTitle];
            i.Notes ??= "";
            if (!Enum.IsDefined(i.Repeat)) i.Repeat = Repeat.Never;
            if (i.Color is not null && !Colors.Contains(i.Color)) i.Color = null;
            if (i.Due is null) i.HasTime = i.Remind = false;
        }
        if (items.Count > MaxItems) items.RemoveRange(MaxItems, items.Count - MaxItems);
    }
}
