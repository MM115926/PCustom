using PCustom.Core.Tasks;
using Xunit;

namespace PCustom.Tests;

public class TodoTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(1);
    private static DateTimeOffset At(int day, int hour = 9, int minute = 0) => new(2026, 11, day, hour, minute, 0, Offset);

    [Fact]
    public void A_one_off_task_finishes()
    {
        var t = new TodoItem { Title = "x", Due = At(5) };
        Assert.False(TodoSchedule.Complete(t, At(5, 10)));
        Assert.True(t.Done);
        Assert.Equal(At(5, 10), t.DoneAt);
    }

    [Fact]
    public void A_daily_task_moves_past_now_and_rearms()
    {
        var t = new TodoItem { Title = "x", Due = At(1, 8), HasTime = true, Remind = true, Reminded = true, Repeat = Repeat.Daily };
        Assert.True(TodoSchedule.Complete(t, At(5, 10)));
        Assert.False(t.Done);
        Assert.Equal(At(6, 8), t.Due);
        Assert.False(t.Reminded);
    }

    [Fact]
    public void Weekdays_skip_the_weekend()
    {
        // 2026-11-06 is a Friday.
        Assert.Equal(DayOfWeek.Friday, At(6).DayOfWeek);
        Assert.Equal(At(9), TodoSchedule.Next(At(6), Repeat.Weekdays));
        Assert.Equal(At(10), TodoSchedule.Next(At(9), Repeat.Weekdays));
    }

    [Fact]
    public void Monthly_keeps_the_day_when_it_can()
    {
        var jan31 = new DateTimeOffset(2027, 1, 31, 9, 0, 0, Offset);
        Assert.Equal(new DateTimeOffset(2027, 2, 28, 9, 0, 0, Offset), TodoSchedule.Next(jan31, Repeat.Monthly));
    }

    [Fact]
    public void Reminders_fire_once_and_only_with_a_time()
    {
        var items = new List<TodoItem>
        {
            new() { Title = "a", Due = At(5, 9), HasTime = true, Remind = true },
            new() { Title = "b", Due = At(5, 9), HasTime = false, Remind = true },
            new() { Title = "c", Due = At(5, 9), HasTime = true, Remind = true, Reminded = true },
            new() { Title = "d", Due = At(5, 11), HasTime = true, Remind = true },
            new() { Title = "e", Due = At(5, 8), HasTime = true, Remind = true, Done = true },
        };
        Assert.Equal(new[] { "a" }, TodoSchedule.DueReminders(items, At(5, 10)).Select(i => i.Title));
    }

    [Fact]
    public void Views_filter_and_order()
    {
        var items = new List<TodoItem>
        {
            new() { Title = "sin fecha", Created = At(1) },
            new() { Title = "mañana", Due = At(6) },
            new() { Title = "hoy", Due = At(5, 18), HasTime = true },
            new() { Title = "atrasada", Due = At(3) },
            new() { Title = "hecha", Done = true, DoneAt = At(4) },
        };
        Assert.Equal(new[] { "atrasada", "hoy", "mañana", "sin fecha" }, TodoSchedule.View(items, TodoFilter.Pending, At(5, 10)).Select(i => i.Title));
        Assert.Equal(new[] { "atrasada", "hoy" }, TodoSchedule.View(items, TodoFilter.Today, At(5, 10)).Select(i => i.Title));
        Assert.Equal(new[] { "hecha" }, TodoSchedule.View(items, TodoFilter.Done, At(5, 10)).Select(i => i.Title));
    }

    [Fact]
    public void Overdue_depends_on_whether_the_time_matters()
    {
        Assert.True(TodoSchedule.IsOverdue(new TodoItem { Due = At(5, 9), HasTime = true }, At(5, 10)));
        Assert.False(TodoSchedule.IsOverdue(new TodoItem { Due = At(5, 9), HasTime = false }, At(5, 23)));
        Assert.True(TodoSchedule.IsOverdue(new TodoItem { Due = At(4) }, At(5, 0, 1)));
    }

    [Fact]
    public void Due_reads_naturally()
    {
        Assert.Equal("Hoy 18:30", TodoSchedule.DescribeDue(new TodoItem { Due = At(5, 18, 30), HasTime = true }, At(5, 10)));
        Assert.Equal("Mañana", TodoSchedule.DescribeDue(new TodoItem { Due = At(6) }, At(5, 10)));
        Assert.Equal("Ayer", TodoSchedule.DescribeDue(new TodoItem { Due = At(4) }, At(5, 10)));
    }

    [Fact]
    public void Normalize_repairs_items()
    {
        var items = new List<TodoItem>
        {
            new() { Title = "  " },
            new() { Title = " ok ", Color = "#123456", Remind = true, HasTime = true },
        };
        TodoSchedule.Normalize(items);
        var only = Assert.Single(items);
        Assert.Equal("ok", only.Title);
        Assert.Null(only.Color);
        Assert.False(only.Remind);
    }
}
