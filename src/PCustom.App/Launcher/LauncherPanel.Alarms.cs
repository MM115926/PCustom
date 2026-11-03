using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PCustom.App.Alarms;
using PCustom.Core.Alarms;

namespace PCustom.App.Launcher;

internal sealed record AlarmVm(AlarmItem Item, string Big, string Detail, double RowOpacity, string ToggleGlyph, string ToggleTip);

/// <summary>The alarms card: the list with live countdowns, and an editor driven by the wheel and arrows.</summary>
public partial class LauncherPanel
{
    private static readonly int[] QuickMinutes = { 5, 10, 15, 30, 45, 60, 90 };
    private static readonly AlarmAction[] Actions =
    {
        AlarmAction.Toast, AlarmAction.Center, AlarmAction.Lock, AlarmAction.Sleep, AlarmAction.Shutdown, AlarmAction.Restart,
    };

    private readonly DispatcherTimer _alarmClock = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _alarmsWired;
    private AlarmItem? _editing;
    private AlarmKind _editKind;
    private int _editHours;
    private int _editMinutes;
    private AlarmAction _editAction;

    private static AlarmService? Alarms => AlarmService.Current;

    private void WireAlarms()
    {
        if (_alarmsWired || Alarms is null) return;
        _alarmsWired = true;
        Alarms.Changed += () =>
        {
            RenderAlarmsRow();
            if (_shown && _category == AlarmsRow && AlarmEditor.Visibility != Visibility.Visible) RenderAlarms();
        };
        _alarmClock.Tick += (_, _) =>
        {
            if (_shown && _category == AlarmsRow && AlarmEditor.Visibility != Visibility.Visible) RenderAlarms();
            else _alarmClock.Stop();
        };
        foreach (var m in QuickMinutes)
        {
            var chip = new Button { Style = (Style)FindResource("UsageTab"), Content = m < 60 ? $"{m} min" : m % 60 == 0 ? $"{m / 60} h" : $"{m / 60} h {m % 60}", Tag = m };
            chip.Click += (_, _) =>
            {
                _editHours = m / 60;
                _editMinutes = m % 60;
                RenderEditor();
            };
            QuickTimes.Children.Add(chip);
        }
        foreach (var a in Actions)
        {
            var chip = new Button { Style = (Style)FindResource("UsageTab"), Content = AlarmSchedule.ActionName(a), Tag = a, Margin = new Thickness(0, 0, 4, 4) };
            chip.Click += (_, _) =>
            {
                _editAction = a;
                RenderEditor();
            };
            ActionChips.Children.Add(chip);
        }
        DailyCheck.Click += (_, _) => RenderEditor();
    }

    /// <summary>The category row says when the next one goes off.</summary>
    private void RenderAlarmsRow()
    {
        var next = Alarms?.Items.Where(i => i.Enabled && i.DueAt is not null).MinBy(i => i.DueAt);
        AlarmsRowText.Text = next?.DueAt is not { } at ? "Alarmas"
            : next.Kind == AlarmKind.Timer ? $"Alarmas · {AlarmSchedule.FormatLeft(at - DateTimeOffset.Now)}"
            : $"Alarmas · {at.ToLocalTime():HH:mm}";
    }

    private void ShowAlarms()
    {
        WireAlarms();
        AlarmEditor.Visibility = Visibility.Collapsed;
        AlarmListView.Visibility = Visibility.Visible;
        RenderAlarms();
        _alarmClock.Start();
    }

    private void RenderAlarms()
    {
        var now = DateTimeOffset.Now;
        var items = (Alarms?.Items ?? Array.Empty<AlarmItem>())
            .OrderBy(i => i.Enabled ? 0 : 1).ThenBy(i => i.DueAt ?? DateTimeOffset.MaxValue)
            .Select(i => new AlarmVm(i, Big(i, now), Detail(i, now), i.Enabled ? 1 : 0.5,
                i.Enabled ? "" : "", i.Enabled ? "Desactivar" : "Activar"))
            .ToList();
        AlarmList.ItemsSource = items;
        AlarmsEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var full = Alarms?.IsFull ?? true;
        NewAlarmButton.IsEnabled = !full;
        NewTimerButton.IsEnabled = !full;
        RenderAlarmsRow();
    }

    private static string Big(AlarmItem i, DateTimeOffset now) =>
        i.Kind == AlarmKind.Alarm ? AlarmService.TimeOf(i.MinuteOfDay)
        : i.Enabled && i.DueAt is { } at ? AlarmSchedule.FormatLeft(at - now)
        : AlarmService.FormatDuration(i.Duration);

    private static string Detail(AlarmItem i, DateTimeOffset now)
    {
        var action = AlarmSchedule.ActionName(i.Action);
        if (i.Kind == AlarmKind.Timer)
            return $"Temporizador de {AlarmService.FormatDuration(i.Duration)} · {action}";
        var when = i.Daily ? "Cada día" : !i.Enabled ? "Una vez · apagada"
            : i.DueAt is { } at && at.ToLocalTime().Date == now.ToLocalTime().Date ? "Hoy" : "Mañana";
        return $"{when} · {action}";
    }

    private void OnAlarmToggleClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AlarmVm vm) Alarms?.SetEnabled(vm.Item, !vm.Item.Enabled);
    }

    private void OnAlarmDeleteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AlarmVm vm) Alarms?.Remove(vm.Item);
    }

    private void OnAlarmEditClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AlarmVm vm) return;
        var i = vm.Item;
        _editing = i;
        _editKind = i.Kind;
        if (i.Kind == AlarmKind.Alarm)
        {
            _editHours = i.MinuteOfDay / 60;
            _editMinutes = i.MinuteOfDay % 60;
        }
        else
        {
            // A running timer is edited from what is left of it.
            var left = i.Enabled && i.DueAt is { } at ? at - DateTimeOffset.Now : i.Duration;
            var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
            _editHours = minutes / 60;
            _editMinutes = minutes % 60;
        }
        DailyCheck.IsChecked = i.Daily;
        _editAction = i.Action;
        OpenEditor();
    }

    private void OnNewAlarmClick(object sender, RoutedEventArgs e) => NewItem(AlarmKind.Alarm);

    private void OnNewTimerClick(object sender, RoutedEventArgs e) => NewItem(AlarmKind.Timer);

    private void NewItem(AlarmKind kind)
    {
        _editing = null;
        _editKind = kind;
        var soon = DateTime.Now.AddMinutes(60);
        (_editHours, _editMinutes) = kind == AlarmKind.Alarm ? (soon.Hour, 0) : (0, 10);
        DailyCheck.IsChecked = false;
        _editAction = AlarmAction.Toast;
        OpenEditor();
    }

    private void OpenEditor()
    {
        WireAlarms();
        _alarmClock.Stop();
        AlarmListView.Visibility = Visibility.Collapsed;
        AlarmEditor.Visibility = Visibility.Visible;
        // Kind is fixed once saved: an alarm stays an alarm.
        EditAlarmTab.IsEnabled = _editing is null;
        EditTimerTab.IsEnabled = _editing is null;
        RenderEditor();
    }

    private void OnEditKindClick(object sender, RoutedEventArgs e)
    {
        var kind = sender == EditTimerTab ? AlarmKind.Timer : AlarmKind.Alarm;
        if (kind == _editKind) return;
        NewItem(kind);
    }

    private void RenderEditor()
    {
        var timer = _editKind == AlarmKind.Timer;
        foreach (var (tab, on) in new[] { (EditAlarmTab, !timer), (EditTimerTab, timer) })
        {
            tab.Background = on ? SelectedFill : Brushes.Transparent;
            tab.Foreground = on ? (Brush)FindResource("TextPrimary") : (Brush)FindResource("TextSubtle");
        }
        SpinHours.Text = $"{_editHours:00}";
        SpinMinutes.Text = $"{_editMinutes:00}";
        SpinHoursUnit.Text = timer ? "horas" : "hora";
        SpinMinutesUnit.Text = "min";
        QuickTimes.Visibility = timer ? Visibility.Visible : Visibility.Collapsed;
        DailyCheck.Visibility = timer ? Visibility.Collapsed : Visibility.Visible;
        var now = DateTimeOffset.Now;
        if (timer)
        {
            var d = EditDuration();
            EditWhen.Text = d <= TimeSpan.Zero ? "Elige cuánto tiempo" : $"Sonará a las {now.Add(d):HH:mm}";
        }
        else
        {
            var at = AlarmSchedule.NextAt(_editHours * 60 + _editMinutes, now);
            var gap = at - now;
            EditWhen.Text = $"{(at.Date == now.Date ? "Hoy" : "Mañana")}, dentro de "
                            + (gap.TotalHours >= 1 ? $"{(int)gap.TotalHours} h {gap.Minutes} min" : $"{Math.Max(1, (int)Math.Ceiling(gap.TotalMinutes))} min");
        }
        foreach (Button chip in QuickTimes.Children)
        {
            var on = timer && (int)chip.Tag == _editHours * 60 + _editMinutes;
            chip.Background = on ? SelectedFill : Brushes.Transparent;
        }
        foreach (Button chip in ActionChips.Children)
        {
            var on = (AlarmAction)chip.Tag == _editAction;
            chip.Background = on ? SelectedFill : Brushes.Transparent;
            chip.Foreground = on ? (Brush)FindResource("TextPrimary") : (Brush)FindResource("TextSubtle");
        }
        PowerNote.Visibility = AlarmSchedule.IsPower(_editAction) ? Visibility.Visible : Visibility.Collapsed;
    }

    private TimeSpan EditDuration() => TimeSpan.FromMinutes(_editHours * 60 + _editMinutes);

    private void OnSpinUp(object sender, RoutedEventArgs e) => Spin((string)((FrameworkElement)sender).Tag, +1);

    private void OnSpinDown(object sender, RoutedEventArgs e) => Spin((string)((FrameworkElement)sender).Tag, -1);

    private void OnSpinWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        Spin((string)((FrameworkElement)sender).Tag, e.Delta > 0 ? +1 : -1);
    }

    // Hours wrap at 24; minutes wrap at 60 (a timer's minutes carry into its hours).
    private void Spin(string part, int step)
    {
        if (part == "h") _editHours = (_editHours + step + 24) % 24;
        else if (_editKind == AlarmKind.Timer)
        {
            var total = Math.Clamp(_editHours * 60 + _editMinutes + step, 0, 24 * 60 - 1);
            _editHours = total / 60;
            _editMinutes = total % 60;
        }
        else _editMinutes = (_editMinutes + step + 60) % 60;
        RenderEditor();
    }

    private void OnEditCancelClick(object sender, RoutedEventArgs e) => ShowAlarms();

    private void OnEditSaveClick(object sender, RoutedEventArgs e)
    {
        if (Alarms is null) return;
        var now = DateTimeOffset.Now;
        if (_editKind == AlarmKind.Timer && EditDuration() <= TimeSpan.Zero) return;
        if (_editing is { } item)
        {
            item.Action = _editAction;
            if (item.Kind == AlarmKind.Alarm)
            {
                item.MinuteOfDay = _editHours * 60 + _editMinutes;
                item.Daily = DailyCheck.IsChecked == true;
            }
            else item.Duration = EditDuration();
            // Saving an edit arms it again from the new values.
            AlarmSchedule.SetEnabled(item, true, now);
            Alarms.Update(item);
        }
        else
        {
            Alarms.Add(_editKind == AlarmKind.Timer
                ? AlarmSchedule.NewTimer(EditDuration(), _editAction, now)
                : AlarmSchedule.NewAlarm(_editHours * 60 + _editMinutes, DailyCheck.IsChecked == true, _editAction, now));
        }
        ShowAlarms();
    }
}
