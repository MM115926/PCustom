using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCustom.App.Alarms;
using PCustom.App.Interop;
using PCustom.Core.Tasks;

namespace PCustom.App.Launcher;

/// <summary>
/// The task list: add with Enter, tick off with the circle (a repeating task moves to its next
/// date), and a click on a task opens its details: date, time, reminder, repetition, colour, notes.
/// </summary>
public partial class LauncherPanel
{
    private static readonly int[] QuickHours = { 9, 13, 18, 21 };
    private TodoFilter _todoFilter = TodoFilter.Pending;
    private Guid? _todoOpen;
    private bool _todosWired;
    private TextBox? _todoInput;

    private static TodoService? Todos => TodoService.Current;

    private void WireTodos()
    {
        if (_todosWired || Todos is null) return;
        _todosWired = true;
        Todos.Changed += () =>
        {
            RenderTasksRow();
            if (_shown && _category == TasksRow) RenderTasks();
        };
        RenderTasksRow();
    }

    private void RenderTasksRow()
    {
        if (Todos is null) return;
        var now = DateTimeOffset.Now;
        var today = TodoSchedule.View(Todos.Items, TodoFilter.Today, now).Count;
        TasksRowText.Text = today > 0 ? $"Tareas · {today} hoy" : "Tareas";
    }

    private void ShowTasks()
    {
        WireTodos();
        RenderTasks();
    }

    private void RenderTasks()
    {
        TasksPanel.Children.Clear();
        if (Todos is null) return;
        var now = DateTimeOffset.Now;

        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (f, label) in new[] { (TodoFilter.Pending, "Pendientes"), (TodoFilter.Today, "Hoy"), (TodoFilter.Done, "Hechas") })
        {
            var count = TodoSchedule.View(Todos.Items, f, now).Count;
            var chip = Chip($"{label}{(count > 0 ? $" {count}" : "")}", f == _todoFilter, () =>
            {
                _todoFilter = f;
                RenderTasks();
            });
            filters.Children.Add(chip);
        }
        TasksPanel.Children.Add(filters);

        if (_todoFilter != TodoFilter.Done)
        {
            _todoInput = new TextBox
            {
                Background = (Brush)new BrushConverter().ConvertFrom("#14FFFFFF")!, Foreground = (Brush)FindResource("TextPrimary"),
                CaretBrush = (Brush)FindResource("TextPrimary"), BorderThickness = new Thickness(0), Padding = new Thickness(8, 5, 8, 5),
                FontSize = 12.5, FocusVisualStyle = null, Margin = new Thickness(0, 0, 0, 6),
            };
            var hint = new TextBlock
            {
                Text = "Nueva tarea… (Enter para añadir)", Style = (Style)FindResource("SubtleText"), FontSize = 12,
                Margin = new Thickness(9, 5, 0, 0), IsHitTestVisible = false,
            };
            _todoInput.TextChanged += (_, _) => hint.Visibility = _todoInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _todoInput.PreviewMouseLeftButtonDown += (_, _) => BeginTyping(_todoInput);
            _todoInput.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                var item = Todos.Add(_todoInput.Text);
                if (item is null) return;
                if (_todoFilter == TodoFilter.Today) item.Due = new DateTimeOffset(now.Date, now.Offset);
                Todos.Update(item);
                Dispatcher.InvokeAsync(() =>
                {
                    _todoInput?.Focus();
                    Keyboard.Focus(_todoInput);
                });
            };
            var input = new Grid();
            input.Children.Add(_todoInput);
            input.Children.Add(hint);
            TasksPanel.Children.Add(input);
        }

        var items = TodoSchedule.View(Todos.Items, _todoFilter, now);
        if (items.Count == 0)
        {
            TasksPanel.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("SubtleText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 6),
                Text = _todoFilter == TodoFilter.Done ? "Aún no has terminado ninguna." : _todoFilter == TodoFilter.Today ? "Nada para hoy." : "No hay tareas pendientes.",
            });
        }
        var list = new StackPanel();
        foreach (var item in items.Take(40)) list.Children.Add(TaskRow(item, now));
        TasksPanel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        if (_todoFilter == TodoFilter.Done && items.Count > 0)
            TasksPanel.Children.Add(Link("Borrar las hechas", () => Todos.ClearDone()));
    }

    private FrameworkElement TaskRow(TodoItem item, DateTimeOffset now)
    {
        var check = new Button
        {
            Style = (Style)FindResource("IconButton"), FontSize = 15, Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Top,
            Content = item.Done ? "" : "", ToolTip = item.Done ? "Volver a pendiente" : item.Repeat == Repeat.Never ? "Hecha" : "Hecha (pasa a la próxima fecha)",
            Foreground = item.Color is { } c ? (Brush)new BrushConverter().ConvertFrom(c)! : (Brush)FindResource("TextSubtle"),
        };
        check.Click += (_, e) =>
        {
            e.Handled = true;
            Todos!.Toggle(item);
        };
        var title = new TextBlock
        {
            Text = item.Title, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("TextPrimary"),
            TextDecorations = item.Done ? TextDecorations.Strikethrough : null, Opacity = item.Done ? 0.55 : 1,
        };
        var meta = new List<string>();
        if (item.Due is not null) meta.Add(TodoSchedule.DescribeDue(item, now));
        if (item.Repeat != Repeat.Never) meta.Add("↻");
        if (item.Remind) meta.Add("🔔");
        if (item.Notes.Length > 0) meta.Add("✎");
        var text = new StackPanel { Margin = new Thickness(4, 2, 0, 0) };
        text.Children.Add(title);
        if (meta.Count > 0)
            text.Children.Add(new TextBlock
            {
                Text = string.Join("  ", meta), FontSize = 10.5,
                Foreground = TodoSchedule.IsOverdue(item, now) ? new SolidColorBrush(Color.FromRgb(0xFF, 0x7B, 0x72)) : (Brush)FindResource("TextSubtle"),
            });
        var head = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        DockPanel.SetDock(check, System.Windows.Controls.Dock.Left);
        head.Children.Add(check);
        head.Children.Add(text);
        head.MouseLeftButtonUp += (_, _) =>
        {
            _todoOpen = _todoOpen == item.Id ? null : item.Id;
            RenderTasks();
        };
        var row = new StackPanel { Margin = new Thickness(0, 1, 0, 3) };
        row.Children.Add(head);
        if (_todoOpen == item.Id) row.Children.Add(TaskEditor(item, now));
        return new Border
        {
            Child = row, CornerRadius = new CornerRadius(6), Padding = new Thickness(2, 2, 4, 2),
            Background = _todoOpen == item.Id ? (Brush)new BrushConverter().ConvertFrom("#10FFFFFF")! : Brushes.Transparent,
        };
    }

    private FrameworkElement TaskEditor(TodoItem item, DateTimeOffset now)
    {
        var panel = new StackPanel { Margin = new Thickness(28, 4, 0, 4) };
        var today = new DateTimeOffset(now.Date, now.Offset);
        var day = item.Due is { } d0 ? new DateTimeOffset(d0.Date, d0.Offset) : (DateTimeOffset?)null;
        var minutes = item.Due is { } d1 && item.HasTime ? (int)d1.TimeOfDay.TotalMinutes : -1;

        void SetDay(DateTimeOffset? newDay)
        {
            item.Due = newDay is { } nd ? (minutes >= 0 ? nd.AddMinutes(minutes) : nd) : null;
            if (newDay is null) item.HasTime = item.Remind = false;
            Todos!.Update(item);
        }

        void SetTime(int m)
        {
            var baseDay = day ?? today;
            item.Due = m >= 0 ? baseDay.AddMinutes(m) : baseDay;
            item.HasTime = m >= 0;
            if (m < 0) item.Remind = false;
            Todos!.Update(item);
        }

        var days = new WrapPanel();
        days.Children.Add(Chip("Sin fecha", day is null, () => SetDay(null)));
        days.Children.Add(Chip("Hoy", day == today, () => SetDay(today)));
        days.Children.Add(Chip("Mañana", day == today.AddDays(1), () => SetDay(today.AddDays(1))));
        days.Children.Add(Chip("En una semana", day == today.AddDays(7), () => SetDay(today.AddDays(7))));
        if (day is { } shown && shown != today && shown != today.AddDays(1) && shown != today.AddDays(7))
            days.Children.Add(Chip(TodoSchedule.DescribeDue(new TodoItem { Due = shown }, now), true, () => { }));
        var other = Chip("‹ ›", false, () => { });
        other.ToolTip = "Rueda: otro día";
        other.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            SetDay((day ?? today).AddDays(e.Delta > 0 ? 1 : -1));
        };
        days.Children.Add(other);
        panel.Children.Add(days);

        var times = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        times.Children.Add(Chip("Sin hora", minutes < 0, () => SetTime(-1)));
        foreach (var h in QuickHours) times.Children.Add(Chip($"{h}:00", minutes == h * 60, () => SetTime(h * 60)));
        var exact = Chip(minutes >= 0 ? $"{minutes / 60:00}:{minutes % 60:00}" : "--:--", minutes >= 0 && QuickHours.All(h => h * 60 != minutes), () => { });
        exact.ToolTip = "Rueda: cada 15 minutos";
        exact.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            var start = minutes >= 0 ? minutes : (int)Math.Ceiling(now.TimeOfDay.TotalMinutes / 15) * 15;
            SetTime(((start + (e.Delta > 0 ? 15 : -15)) % 1440 + 1440) % 1440);
        };
        times.Children.Add(exact);
        panel.Children.Add(times);

        var options = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        var remind = Chip(item.Remind ? "🔔 Avisar" : "Avisar", item.Remind, () =>
        {
            if (!item.HasTime) SetTime((int)Math.Ceiling(now.TimeOfDay.TotalMinutes / 15) * 15 % 1440);
            item.Remind = !item.Remind;
            Todos!.Update(item);
        });
        remind.ToolTip = "Sale un aviso a esa hora (como las alarmas)";
        options.Children.Add(remind);
        options.Children.Add(Chip(TodoSchedule.RepeatName(item.Repeat), item.Repeat != Repeat.Never, () =>
        {
            item.Repeat = (Repeat)(((int)item.Repeat + 1) % Enum.GetValues<Repeat>().Length);
            if (item.Repeat != Repeat.Never && item.Due is null) item.Due = today;
            Todos!.Update(item);
        }));
        panel.Children.Add(options);

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        foreach (var hex in new string?[] { null }.Concat(TodoSchedule.Colors))
        {
            var dot = new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                Background = hex is null ? Brushes.Transparent : (Brush)new BrushConverter().ConvertFrom(hex)!,
                BorderBrush = (Brush)FindResource("TextSubtle"), BorderThickness = new Thickness(item.Color == hex ? 2 : hex is null ? 1 : 0),
                ToolTip = hex is null ? "Sin color" : null,
            };
            dot.MouseLeftButtonUp += (_, _) =>
            {
                item.Color = hex;
                Todos!.Update(item);
            };
            colors.Children.Add(dot);
        }
        panel.Children.Add(colors);

        var notes = new TextBox
        {
            Text = item.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, MaxHeight = 120,
            Background = (Brush)new BrushConverter().ConvertFrom("#14FFFFFF")!, Foreground = (Brush)FindResource("TextPrimary"),
            CaretBrush = (Brush)FindResource("TextPrimary"), BorderThickness = new Thickness(0), Padding = new Thickness(6, 4, 6, 4),
            FontSize = 11.5, FocusVisualStyle = null, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ToolTip = "Notas",
        };
        notes.PreviewMouseLeftButtonDown += (_, _) => BeginTyping(notes);
        notes.LostKeyboardFocus += (_, _) =>
        {
            if (notes.Text == item.Notes) return;
            item.Notes = notes.Text;
            Todos!.Commit();
        };
        panel.Children.Add(notes);
        panel.Children.Add(Link("Borrar la tarea", () =>
        {
            _todoOpen = null;
            Todos!.Remove(item);
        }));
        return panel;
    }

    private Button Chip(string text, bool on, Action click)
    {
        var chip = new Button { Style = (Style)FindResource("UsageTab"), Content = text, Margin = new Thickness(0, 0, 4, 4), Opacity = on ? 1 : 0.7 };
        if (on) chip.FontWeight = FontWeights.SemiBold;
        chip.Click += (_, e) =>
        {
            e.Handled = true;
            click();
        };
        return chip;
    }

    private Button Link(string text, Action click)
    {
        var link = new Button { Style = (Style)FindResource("LinkButton"), Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        link.Click += (_, _) => click();
        return link;
    }

    internal void DebugCategory(string what)
    {
        if (what == "tasks-open" && Todos is not null)
        {
            _todoOpen = TodoSchedule.View(Todos.Items, TodoFilter.Pending, DateTimeOffset.Now).Skip(1).FirstOrDefault()?.Id;
            if (_category == TasksRow) RenderTasks();
        }
        ShowCategory(what.StartsWith("tasks") ? TasksRow : SpotifyRow);
    }

    // The panel takes no focus normally; typing needs it, like the quick note.
    private void BeginTyping(TextBox box)
    {
        if (!_typing)
        {
            _typing = true;
            _keys.Stop();
            var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex & ~Native.WS_EX_NOACTIVATE));
            Activate();
        }
        box.Focus();
    }
}
