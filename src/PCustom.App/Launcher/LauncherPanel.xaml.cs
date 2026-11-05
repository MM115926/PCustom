using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.ShellFolders;
using PCustom.App.Diagnostics;
using PCustom.App.Dock;
using PCustom.App.Interop;
using PCustom.Core.Launcher;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Launcher;

internal sealed record SessionVm(ClaudeSession Session, string Title, string Detail, Visibility OpenDot, string Tip,
    double RowOpacity, string PinGlyph, string PinTip, ClaudeRunning? Running);

internal sealed record UsageSliceVm(string Name, long Tokens, Brush Brush, string Share, string Detail);

internal sealed record CryptoVm(string Name, string Symbol, string Letter, Brush CoinBrush, string Price, string Change,
    Brush ChangeBrush);

internal sealed record ProjectVm(string Cwd, string Name, string Detail);

internal sealed record AppVm(RecentApp App, string Name, string When, ShellItem Item, string PinGlyph, string PinTip,
    string Key, string Tip);

/// <summary>
/// The launcher's menu: a card of categories next to the square; hovering one unfolds its list
/// (Claude Code sessions or recent apps) in a second card on the far side.
/// </summary>
public partial class LauncherPanel : Window
{
    private const string PinGlyph = "\uE718";
    private const string UnpinGlyph = "\uE77A";
    private const string PlayGlyph = "\uE768";
    private const string PauseGlyph = "\uE769";
    private const int AppCount = 8;
    private const int ProjectCount = 8;
    private const double GapDip = 6;
    private const double SlideDip = 10;
    private static readonly Duration InDuration = TimeSpan.FromMilliseconds(140);
    private static readonly Duration OutDuration = TimeSpan.FromMilliseconds(160);
    private static readonly Brush SelectedFill = Frozen(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));

    private readonly LauncherSettings _settings;
    private readonly AppHistory _history;
    private readonly Action _save;
    private readonly Func<Native.POINT, bool> _isOverSquare;
    private readonly DispatcherTimer _clickWatch = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Dictionary<string, ShellItem> _icons = new(StringComparer.OrdinalIgnoreCase);
    private IntPtr _hwnd;
    private PixelRect _square;
    private bool _openLeft;
    private bool _shown;
    private bool _anyButtonWasDown;
    private Button? _category;
    private int _loadVersion;
    private readonly SpotifyMedia _spotify;
    private readonly SongChange _song = new();
    private SongToast? _songToast;
    private LyricsWindow? _lyrics;
    private readonly DigitKeyHook _keys;
    // Moves the progress bar between Spotify's own position updates while the song plays.
    private readonly DispatcherTimer _spotifyClock = new() { Interval = TimeSpan.FromMilliseconds(500) };

    internal LauncherPanel(LauncherSettings settings, AppHistory history, Action save, Func<Native.POINT, bool> isOverSquare)
    {
        InitializeComponent();
        _settings = settings;
        _history = history;
        _save = save;
        _isOverSquare = isOverSquare;
        if (Edition.Lite)
        {
            foreach (var row in new UIElement[] { ClaudeRow, ProjectsRow, CryptoRow, UsageFooter })
                row.Visibility = Visibility.Collapsed;
        }
        ClaudeRow.MouseEnter += (_, _) => ShowCategory(ClaudeRow);
        AppsRow.MouseEnter += (_, _) => ShowCategory(AppsRow);
        SpotifyRow.MouseEnter += (_, _) => ShowCategory(SpotifyRow);
        ProjectsRow.MouseEnter += (_, _) => ShowCategory(ProjectsRow);
        UsageRow.MouseEnter += (_, _) => ShowCategory(UsageRow);
        ScreenRow.MouseEnter += (_, _) => ShowCategory(ScreenRow);
        CryptoRow.MouseEnter += (_, _) => ShowCategory(CryptoRow);
        AlarmsRow.MouseEnter += (_, _) => ShowCategory(AlarmsRow);
        NoteRow.MouseEnter += (_, _) => ShowCategory(NoteRow);
        ChronoRow.MouseEnter += (_, _) => ShowCategory(ChronoRow);
        TasksRow.MouseEnter += (_, _) => ShowCategory(TasksRow);
        _chronoTick.Tick += (_, _) => RenderChronoTime();
        ChronoClock.Changed += ShowChronoRow;
        _noteSave.Tick += (_, _) =>
        {
            _noteSave.Stop();
            _save();
        };
        _keys = new DigitKeyHook(OnDigit);
        _spotify = new SpotifyMedia(Dispatcher);
        _spotify.Changed += () =>
        {
            if (_shown && _category == SpotifyRow) RenderSpotify();
            ShowSongChange();
        };
        _ = _spotify.StartAsync();
        _spotifyClock.Tick += (_, _) => RenderSpotifyProgress();
        _clickWatch.Tick += (_, _) => WatchOutsideClick();
        _history.Changed += () =>
        {
            if (_shown && _category == AppsRow) RenderApps();
        };
        SizeChanged += (_, _) =>
        {
            if (_shown) Reposition();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE,
            (IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        HwndSource.FromHwnd(_hwnd)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg != Native.WM_MOUSEACTIVATE || _typing) return IntPtr.Zero;
            handled = true;
            return (IntPtr)Native.MA_NOACTIVATE;
        });
    }

    /// <summary>Raised when a click outside closed the menu, so the square's hover state can follow.</summary>
    public event Action? Dismissed;

    public bool IsOpen => _shown;

    /// <summary>Opens next to the square; does nothing while already open.</summary>
    public void Open(PixelRect square)
    {
        if (_shown) return;
        _square = square;
        _shown = true;
        var monitor = MonitorOf(square);
        var middle = (monitor.WorkArea.Left + monitor.WorkArea.Right) / 2;
        // Opens toward the middle of the screen: categories next to the square, the list beyond.
        _openLeft = (square.Left + square.Right) / 2 > middle;
        Grid.SetColumn(MainCard, _openLeft ? 2 : 0);
        Grid.SetColumn(SubCard, _openLeft ? 0 : 2);
        SubCard.Visibility = Visibility.Hidden;
        SetCategory(null);

        Root.BeginAnimation(OpacityProperty, null);
        Root.Opacity = 0;
        if (!IsVisible) Show();
        Reposition();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(1, InDuration) { EasingFunction = ease });
        Slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(_openLeft ? SlideDip : -SlideDip, 0, InDuration) { EasingFunction = ease });
        _anyButtonWasDown = true;
        _clickWatch.Start();
        _keys.Start();
        WireAlarms();
        RenderAlarmsRow();
        WireTodos();
        RefreshUsage();
    }

    // ---- Claude Code usage: footer under the categories, details in the second card ----

    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");
    private static readonly Brush[] SliceBrushes =
    {
        Frozen(Color.FromRgb(0xD9, 0x77, 0x57)), Frozen(Color.FromRgb(0x4F, 0xC3, 0xF7)),
        Frozen(Color.FromRgb(0xB3, 0x9D, 0xDB)), Frozen(Color.FromRgb(0x81, 0xC7, 0x84)),
        Frozen(Color.FromRgb(0xFF, 0xD5, 0x4F)), Frozen(Color.FromRgb(0xF0, 0x62, 0x92)),
        Frozen(Color.FromRgb(0x4D, 0xB6, 0xAC)), Frozen(Color.FromRgb(0xFF, 0x8A, 0x65)),
        Frozen(Color.FromRgb(0x79, 0x86, 0xCB)), Frozen(Color.FromRgb(0xAE, 0xD5, 0x81)),
        Frozen(Color.FromRgb(0xBA, 0x68, 0xC8)), Frozen(Color.FromRgb(0x90, 0xA4, 0xAE)),
    };

    private bool _usageLoading;
    private UsageReport? _usage;
    private ClaudeLimits? _limits;
    private Button? _usageTab;

    private async void RefreshUsage()
    {
        if (Edition.Lite) return;
        _limits = ClaudeUsageReader.ReadLimits();
        var now = DateTimeOffset.Now;
        ShowLeft(FiveHourBar, FiveHourLeft, _limits?.FiveHour, now);
        ShowLeft(WeekBar, WeekLeft, _limits?.Week, now);
        UsageFooter.Visibility = Visibility.Visible;
        if (_category == UsageRow) RenderUsage();
        if (_usageLoading) return;
        _usageLoading = true;
        try
        {
            _usage = await Task.Run(ClaudeUsageReader.Shared.Refresh);
            var today = _usage.Summary.Today;
            UsageToday.Text = $"Hoy {ClaudeUsage.FormatTokens(today.Tokens, Es)} tokens · {Sessions(today.Sessions)}";
            if (_category == UsageRow) RenderUsage();
        }
        catch (Exception ex)
        {
            Log.Error("launcher: claude usage", ex);
        }
        finally
        {
            _usageLoading = false;
        }
    }

    private static string Sessions(int n) => n == 1 ? "1 sesión" : $"{n} sesiones";

    private static string Projects(int n) => n == 1 ? "1 proyecto" : $"{n} proyectos";

    private static void ShowLeft(ProgressBar bar, TextBlock text, LimitWindow? window, DateTimeOffset now)
    {
        if (window is null)
        {
            bar.Value = 0;
            text.Text = "—";
            return;
        }
        var used = 100 - window.LeftPercent(now);
        bar.Value = used;
        bar.Foreground = ClaudeUsageReader.UsedBrush(used);
        text.Text = string.Format(Es, "{0:0}%", used);
    }

    private void OnUsageTabClick(object sender, RoutedEventArgs e)
    {
        _usageTab = (Button)sender;
        RenderUsage();
    }

    private void RenderUsage()
    {
        var tab = _usageTab ?? UsageWeekTab;
        foreach (var t in new[] { UsageTodayTab, UsageWeekTab, UsageTotalTab })
        {
            t.Background = t == tab ? SelectedFill : Brushes.Transparent;
            t.Foreground = t == tab ? (Brush)FindResource("TextPrimary") : (Brush)FindResource("TextSubtle");
        }

        var now = DateTimeOffset.Now;
        (FiveHourDetail.Text, FiveHourRenew.Text) = LimitLines("5 horas", _limits?.FiveHour, now);
        (WeekDetail.Text, WeekRenew.Text) = LimitLines("Semana", _limits?.Week, now);

        if (_usage is not { } usage)
        {
            ClaudeChart.Show(Array.Empty<UsageSliceVm>(), "…", "leyendo");
            UsageLegend.ItemsSource = null;
            UsageEmpty.Visibility = Visibility.Collapsed;
            UsageSessions.Text = "";
            return;
        }

        var (projects, period, label) = tab == UsageTodayTab ? (usage.Breakdown.Today, usage.Summary.Today, "hoy")
            : tab == UsageTotalTab ? (usage.Breakdown.Total, usage.Summary.Total, "en total")
            : (usage.Breakdown.Week, usage.Summary.Week, "esta semana");
        var slices = Slices(projects);
        ClaudeChart.Show(slices, ClaudeUsage.FormatTokens(period.Tokens, Es), "tokens");
        UsageLegend.ItemsSource = slices;
        UsageEmpty.Visibility = slices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UsageSessions.Text = $"{Sessions(period.Sessions)} {label} · {Projects(slices.Count)}";
    }

    // Every project gets its own slice, largest first; colours repeat after a dozen.
    private static List<UsageSliceVm> Slices(IReadOnlyList<ProjectTokens> projects)
    {
        var total = projects.Sum(p => p.Tokens);
        if (total == 0) return new List<UsageSliceVm>();
        return projects.Select((p, i) => new UsageSliceVm(p.Project, p.Tokens, SliceBrushes[i % SliceBrushes.Length],
            Share(p.Tokens, total), ClaudeUsage.FormatTokens(p.Tokens, Es))).ToList();
    }

    private static string Share(long part, long total)
    {
        var pct = 100.0 * part / total;
        return pct < 1 ? "<1 %" : string.Format(Es, "{0:0} %", pct);
    }

    private DonutChart? _claudeChart;
    private DonutChart? _screenChart;

    private DonutChart ClaudeChart => _claudeChart ??=
        new DonutChart(Donut, DonutTotal, DonutCaption, (Brush)FindResource("Divider"), (Brush)FindResource("TextSubtle"));

    private DonutChart ScreenChart => _screenChart ??=
        new DonutChart(ScreenDonut, ScreenTotal, ScreenCaption, (Brush)FindResource("Divider"), (Brush)FindResource("TextSubtle"));

    // Legend rows of either card: the row lights its own chart's slice.
    private void OnLegendEnter(object sender, MouseEventArgs e)
    {
        if (sender is Border row) row.Background = SelectedFill;
        if ((sender as FrameworkElement)?.DataContext is UsageSliceVm slice) ChartOf(slice).Focus(slice);
    }

    private void OnLegendLeave(object sender, MouseEventArgs e)
    {
        if (sender is Border row) row.Background = Brushes.Transparent;
        if ((sender as FrameworkElement)?.DataContext is UsageSliceVm slice) ChartOf(slice).Focus(null);
    }

    private DonutChart ChartOf(UsageSliceVm slice) => ScreenChart.Owns(slice) ? ScreenChart : ClaudeChart;

    private static (string Line, string Renew) LimitLines(string name, LimitWindow? window, DateTimeOffset now)
    {
        if (window is null) return ($"{name}: sin datos", "");
        var line = string.Format(Es, "{0}: {1:0} % gastado", name, 100 - window.LeftPercent(now));
        if (window.ResetsAt is not { } at || at <= now) return (line, "");
        var local = at.ToLocalTime();
        return (line, local.Date == now.ToLocalTime().Date
            ? $"se renueva a las {local:HH:mm}"
            : $"se renueva el {local.ToString("dddd", Es)} a las {local:HH:mm}");
    }

    public void HideMenu()
    {
        if (!_shown) return;
        _shown = false;
        EndTyping();
        _clickWatch.Stop();
        _keys.Stop();
        _alarmClock.Stop();
        _crypto?.Stop();
        _spotifyClock.Stop();
        _chronoTick.Stop();
        // The opening in reverse: fades while sliding back toward the square.
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var fade = new DoubleAnimation(0, OutDuration) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (!_shown) Hide();
        };
        Root.BeginAnimation(OpacityProperty, fade);
        Slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(_openLeft ? SlideDip : -SlideDip, OutDuration) { EasingFunction = ease });
    }

    // Next to the square on the open side, top-aligned with it; kept inside the work area as the
    // list grows. The window's transparent margin may hang off screen.
    private void Reposition()
    {
        if (_hwnd == IntPtr.Zero) return;
        var monitor = MonitorOf(_square);
        var scale = monitor.Scale;
        var wa = monitor.WorkArea;
        Native.GetWindowRect(_hwnd, out var r);
        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        var margin = (int)Math.Round(Root.Margin.Left * scale);
        var gap = (int)Math.Round(GapDip * scale);
        var left = _openLeft ? _square.Left - gap + margin - w : _square.Right + gap - margin;
        var top = _square.Top - margin;
        top = Math.Min(top, wa.Bottom + margin - h);
        top = Math.Max(top, wa.Top - margin);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, left, top, 0, 0,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | 0x0001 /* SWP_NOSIZE */);
    }

    private static MonitorArea MonitorOf(PixelRect r)
    {
        var monitors = Monitors.Enumerate();
        var cx = (r.Left + r.Right) / 2;
        var cy = (r.Top + r.Bottom) / 2;
        return monitors.FirstOrDefault(m => cx >= m.WorkArea.Left && cx < m.WorkArea.Right
                                            && cy >= m.WorkArea.Top && cy < m.WorkArea.Bottom)
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? new MonitorArea("", true, new PixelRect(0, 0, 1920, 1080), 1.0);
    }

    // The window never takes focus, so it cannot learn of clicks elsewhere: a press of any button
    // outside the cards and the square closes it (the square's own click toggles it).
    private void WatchOutsideClick()
    {
        var down = IsDown(TaskbarNative.VK_LBUTTON) || IsDown(TaskbarNative.VK_RBUTTON) || IsDown(TaskbarNative.VK_MBUTTON);
        var pressed = down && !_anyButtonWasDown;
        _anyButtonWasDown = down;
        if (!pressed) return;
        Native.GetCursorPos(out var p);
        if (IsOverCards(p) || _isOverSquare(p)) return;
        HideMenu();
        Dismissed?.Invoke();
    }

    /// <summary>Whether the cursor is on the visible cards (the transparent rest of the window does not count).</summary>
    internal bool IsOverCards(Native.POINT p) =>
        _shown && (IsOver(MainCard, p) || (SubCard.Visibility == Visibility.Visible && IsOver(SubCard, p)));

    private static bool IsDown(int vk) => (TaskbarNative.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static bool IsOver(FrameworkElement e, Native.POINT p)
    {
        if (!e.IsVisible) return false;
        var tl = e.PointToScreen(new Point(0, 0));
        var br = e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight));
        return p.X >= tl.X && p.X < br.X && p.Y >= tl.Y && p.Y < br.Y;
    }

    // ---- Categories ----

    private void OnCategoryClick(object sender, RoutedEventArgs e) => ShowCategory((Button)sender);

    private void ShowCategory(Button row)
    {
        if (!_shown || _category == row) return;
        SetCategory(row);
        var claude = row == ClaudeRow;
        var spotify = row == SpotifyRow;
        var projects = row == ProjectsRow;
        var apps = row == AppsRow;
        var usage = row == UsageRow;
        var screen = row == ScreenRow;
        var crypto = row == CryptoRow;
        var alarms = row == AlarmsRow;
        var note = row == NoteRow;
        var chrono = row == ChronoRow;
        var tasks = row == TasksRow;
        SubHeader.Text = claude ? "Sesiones de Claude" : spotify ? "Música" : projects ? "Proyectos"
            : usage ? "Uso de Claude Code" : screen ? "Tiempo de pantalla" : crypto ? "Cripto · últimas 24 h" : alarms ? "Alarmas y temporizadores" : note ? "Nota rápida" : chrono ? "Cronómetro" : tasks ? "Tareas" : "Apps más usadas";
        UsagePanel.Visibility = usage ? Visibility.Visible : Visibility.Collapsed;
        ScreenPanel.Visibility = screen ? Visibility.Visible : Visibility.Collapsed;
        CryptoPanel.Visibility = crypto ? Visibility.Visible : Visibility.Collapsed;
        AlarmsPanel.Visibility = alarms ? Visibility.Visible : Visibility.Collapsed;
        NotePanel.Visibility = note ? Visibility.Visible : Visibility.Collapsed;
        ChronoPanel.Visibility = chrono ? Visibility.Visible : Visibility.Collapsed;
        TasksPanel.Visibility = tasks ? Visibility.Visible : Visibility.Collapsed;
        SessionsPanel.Visibility = claude ? Visibility.Visible : Visibility.Collapsed;
        SpotifyPanel.Visibility = spotify ? Visibility.Visible : Visibility.Collapsed;
        ProjectsPanel.Visibility = projects ? Visibility.Visible : Visibility.Collapsed;
        AppsPanel.Visibility = apps ? Visibility.Visible : Visibility.Collapsed;
        _spotifyClock.IsEnabled = spotify;
        _chronoTick.IsEnabled = chrono && ChronoClock.Current.Running;
        if (claude) LoadSessions();
        else if (spotify) RenderSpotify();
        else if (projects) LoadProjects();
        else if (usage) RenderUsage();
        else if (screen) RenderScreenTime();
        else if (crypto) LoadCrypto();
        else if (alarms) ShowAlarms();
        else if (note) ShowNote();
        else if (chrono) RenderChrono();
        else if (tasks) ShowTasks();
        else RenderApps();
        if (!crypto) _crypto?.Stop();

        SubCard.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        SubCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, InDuration) { EasingFunction = ease });
        SubSlide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(_openLeft ? SlideDip : -SlideDip, 0, InDuration) { EasingFunction = ease });
    }

    private void SetCategory(Button? row)
    {
        _category = row;
        ClaudeRow.Background = row == ClaudeRow ? SelectedFill : Brushes.Transparent;
        AppsRow.Background = row == AppsRow ? SelectedFill : Brushes.Transparent;
        SpotifyRow.Background = row == SpotifyRow ? SelectedFill : Brushes.Transparent;
        ProjectsRow.Background = row == ProjectsRow ? SelectedFill : Brushes.Transparent;
        UsageRow.Background = row == UsageRow ? SelectedFill : Brushes.Transparent;
        ScreenRow.Background = row == ScreenRow ? SelectedFill : Brushes.Transparent;
        CryptoRow.Background = row == CryptoRow ? SelectedFill : Brushes.Transparent;
        AlarmsRow.Background = row == AlarmsRow ? SelectedFill : Brushes.Transparent;
        NoteRow.Background = row == NoteRow ? SelectedFill : Brushes.Transparent;
        ChronoRow.Background = row == ChronoRow ? SelectedFill : Brushes.Transparent;
        TasksRow.Background = row == TasksRow ? SelectedFill : Brushes.Transparent;
    }

    // ---- Stopwatch ----

    private readonly DispatcherTimer _chronoTick = new() { Interval = TimeSpan.FromMilliseconds(50) };

    private void OnChronoStartClick(object sender, RoutedEventArgs e)
    {
        var c = ChronoClock.Current;
        if (c.Running) c.Pause(ChronoClock.Now);
        else c.Start(ChronoClock.Now);
        ChronoClock.Notify();
        RenderChrono();
    }

    private void OnChronoLapClick(object sender, RoutedEventArgs e)
    {
        ChronoClock.Current.Lap(ChronoClock.Now);
        ChronoClock.Notify();
        RenderChrono();
    }

    private void OnChronoResetClick(object sender, RoutedEventArgs e)
    {
        ChronoClock.Current.Reset();
        ChronoClock.Notify();
        RenderChrono();
    }

    private void RenderChrono()
    {
        var c = ChronoClock.Current;
        RenderChronoTime();
        ChronoStartButton.Content = c.Running ? "Pausar" : c.Used ? "Seguir" : "Iniciar";
        ChronoLapButton.Visibility = c.Running ? Visibility.Visible : Visibility.Collapsed;
        ChronoResetButton.Visibility = c.Used && !c.Running ? Visibility.Visible : Visibility.Collapsed;
        _chronoTick.IsEnabled = c.Running && ChronoPanel.Visibility == Visibility.Visible;

        ChronoLaps.Children.Clear();
        for (var i = c.Laps.Count - 1; i >= 0; i--)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var total = new TextBlock { Text = Chrono.Format(c.Laps[i]), Foreground = (Brush)FindResource("TextPrimary") };
            DockPanel.SetDock(total, System.Windows.Controls.Dock.Right);
            row.Children.Add(total);
            row.Children.Add(new TextBlock
            {
                Text = $"Vuelta {i + 1}   +{Chrono.Format(c.Split(i))}", Style = (Style)FindResource("SubtleText"),
            });
            ChronoLaps.Children.Add(row);
        }
    }

    private void RenderChronoTime() => ChronoTime.Text = Chrono.Format(ChronoClock.Current.Elapsed(ChronoClock.Now));

    // The row says the stopwatch is going even with another category open.
    // Also when paused from the clock's pill while this panel is open.
    private void ShowChronoRow()
    {
        ChronoRowText.Text = ChronoClock.Current.Running ? "Cronómetro · en marcha" : "Cronómetro";
        if (ChronoPanel.Visibility == Visibility.Visible && _shown) RenderChrono();
    }

    // ---- Quick note: typed here, kept in the settings ----

    // The menu never takes the focus (it would steal it from the app below); typing needs it, so a
    // click in the note makes the window activatable until the menu closes.
    private bool _typing;
    private readonly DispatcherTimer _noteSave = new() { Interval = TimeSpan.FromSeconds(1) };

    private void ShowNote()
    {
        if (NoteBox.Text != _settings.Note) NoteBox.Text = _settings.Note;
    }

    private void OnNoteMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_typing) return;
        _typing = true;
        _keys.Stop();
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex & ~Native.WS_EX_NOACTIVATE));
        Activate();
        NoteBox.Focus();
    }

    private void OnNoteChanged(object sender, TextChangedEventArgs e)
    {
        if (NoteBox.Text == _settings.Note) return;
        _settings.Note = NoteBox.Text;
        _noteSave.Stop();
        _noteSave.Start();
    }

    private void EndTyping()
    {
        if (_noteSave.IsEnabled)
        {
            _noteSave.Stop();
            _save();
        }
        if (!_typing) return;
        _typing = false;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_NOACTIVATE));
    }

    // ---- Projects: the folders Claude Code has worked in ----

    private async void LoadProjects()
    {
        var version = ++_loadVersion;
        try
        {
            var projects = await Task.Run(() => ClaudeLauncher.Projects(ProjectCount));
            if (version != _loadVersion) return;
            var now = DateTimeOffset.Now;
            var items = projects.Select(p => new ProjectVm(p.Cwd,
                System.IO.Path.GetFileName(p.Cwd.TrimEnd('\\')) is { Length: > 0 } n ? n : p.Cwd,
                $"{RelativeTime.Format(p.LastActive, now)} · {p.Cwd}")).ToList();
            ProjectList.ItemsSource = items;
            ProjectsEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log.Error("launcher: projects", ex);
        }
    }

    private void OnProjectClick(object sender, RoutedEventArgs e) =>
        OnProject(sender, e, ClaudeLauncher.NewSession, handled: false);

    private void OnProjectCodeClick(object sender, RoutedEventArgs e) => OnProject(sender, e, ClaudeLauncher.OpenVsCode);

    private void OnProjectFolderClick(object sender, RoutedEventArgs e) => OnProject(sender, e, ClaudeLauncher.OpenExplorer);

    private void OnProjectTerminalClick(object sender, RoutedEventArgs e) => OnProject(sender, e, ClaudeLauncher.OpenTerminal);

    // Row actions sit inside the row button: they mark the click handled so the row does not run too.
    private void OnProject(object sender, RoutedEventArgs e, Action<string> open, bool handled = true)
    {
        e.Handled = handled;
        if ((sender as FrameworkElement)?.DataContext is not ProjectVm vm) return;
        Log.Info($"launcher: project {open.Method.Name} {vm.Cwd}");
        open(vm.Cwd);
        HideMenu();
    }

    // ---- Spotify ----

    private void ShowLyrics()
    {
        _lyrics ??= new LyricsWindow(_spotify, _settings, _save);
        _lyrics.Present();
    }

    private void OnLyricsClick(object sender, RoutedEventArgs e)
    {
        HideMenu();
        ShowLyrics();
    }

    private bool? _wasPlaying;

    // A skipped or finished song pops up in the corner, and so do pause and play (seeking does not).
    private void ShowSongChange()
    {
        var state = _spotify.State;
        var playing = state?.IsPlaying;
        var toggled = _wasPlaying is { } was && playing is { } now && was != now;
        _wasPlaying = playing;
        if (_song.IsNew(state?.Title, state?.Artist))
        {
            Toast(null);
            Log.Info($"spotify: song toast (cover {(state?.Cover is null ? "pending" : "shown")})");
        }
        else if (toggled)
        {
            Toast(playing == true ? "▶ Reproduciendo" : "⏸ En pausa");
        }
        else if (state is not null && _songToast?.ShownTitle == state.Title)
        {
            _songToast.UpdateCover(state.Cover);
        }
    }

    private void Toast(string? status)
    {
        var state = _spotify.State;
        if (state is null || !SongToast.Enabled || PCustom.App.Osd.Quiet.Now) return;
        if (_songToast is null)
        {
            _songToast = new SongToast();
            _songToast.LyricsRequested += ShowLyrics;
        }
        _songToast.Present(state.Title, state.Artist, state.Cover, status);
    }

    private static readonly Brush SpotifyGreen = new SolidColorBrush(Color.FromRgb(0x1D, 0xB9, 0x54));

    private void RenderSpotify()
    {
        var state = _spotify.State;
        SpotifyIdle.Visibility = state is null ? Visibility.Visible : Visibility.Collapsed;
        SpotifyNow.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        if (state is null) return;
        SpotifyTitle.Text = state.Title;
        SpotifyTitle.ToolTip = state.Title;
        SpotifyArtist.Text = state.Source is "Spotify" or "" ? state.Artist
            : state.Artist.Length == 0 ? state.Source : $"{state.Artist} · {state.Source}";
        SpotifyFill.Background = state.Ambient is { } ambient ? new SolidColorBrush(ambient) : SpotifyGreen;
        SpotifyCover.Source = state.Cover;
        SpotifyPlay.Content = state.IsPlaying ? PauseGlyph : PlayGlyph;
        SpotifyPlay.ToolTip = state.IsPlaying ? "Pausar" : "Reproducir";
        SpotifyTrack.Cursor = state.CanSeek ? Cursors.Hand : null;
        RenderSpotifyProgress();
    }

    private void RenderSpotifyProgress()
    {
        if (_spotify.State is not { } state) return;
        var position = state.Position;
        // Spotify reports the position now and then; while playing it advances in between.
        if (state.IsPlaying) position += DateTimeOffset.Now - state.PositionUpdatedAt;
        if (state.Duration > TimeSpan.Zero && position > state.Duration) position = state.Duration;
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        var fraction = state.Duration > TimeSpan.Zero ? position / state.Duration : 0;
        SpotifyFill.Width = Math.Max(0, SpotifyTrack.ActualWidth * fraction);
        SpotifyElapsed.Text = Clock(position);
        SpotifyLength.Text = state.Duration > TimeSpan.Zero ? Clock(state.Duration) : "";
    }

    private static string Clock(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    private void OnSpotifyPlayPause(object sender, RoutedEventArgs e) => _spotify.PlayPause();

    private void OnSpotifyNext(object sender, RoutedEventArgs e) => _spotify.Next();

    private void OnSpotifyPrevious(object sender, RoutedEventArgs e) => _spotify.Previous();

    private void OnSpotifyTrackDown(object sender, MouseButtonEventArgs e)
    {
        if (_spotify.State is not { CanSeek: true } state || SpotifyTrack.ActualWidth <= 0) return;
        var fraction = Math.Clamp(e.GetPosition(SpotifyTrack).X / SpotifyTrack.ActualWidth, 0, 1);
        _spotify.Seek(state.Duration * fraction);
    }

    private void OnOpenSpotifyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("spotify:") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("spotify: open", ex);
        }
        HideMenu();
    }

    // ---- Claude Code sessions ----

    // Transcripts can be megabytes long: read off the UI thread; a newer load wins.
    private async void LoadSessions()
    {
        var version = ++_loadVersion;
        var keep = _settings.PinnedSessions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            var (sessions, running) = await Task.Run(() =>
                (ClaudeLauncher.Recent(ClaudeLauncher.SessionCount, keep), ClaudeLauncher.Running()));
            if (version != _loadVersion) return;
            RenderSessions(sessions, running);
        }
        catch (Exception ex)
        {
            Log.Error("launcher: claude sessions", ex);
            if (version == _loadVersion) RenderSessions(new List<ClaudeSession>(), new Dictionary<string, ClaudeRunning>());
        }
    }

    private void RenderSessions(List<ClaudeSession> sessions, Dictionary<string, ClaudeRunning> running)
    {
        var now = DateTimeOffset.Now;
        var pinned = _settings.PinnedSessions;
        var items = sessions
            .OrderByDescending(s => pinned.Contains(s.Id, StringComparer.OrdinalIgnoreCase))
            .ThenByDescending(s => s.LastActive)
            .Select(s =>
            {
                running.TryGetValue(s.Id, out var run);
                var open = run is not null;
                var isPinned = pinned.Contains(s.Id, StringComparer.OrdinalIgnoreCase);
                var project = System.IO.Path.GetFileName(s.Cwd.TrimEnd('\\'));
                var state = run is null ? "" : run.IsBusy ? " · trabajando" : " · esperando";
                var detail = $"{project} · {RelativeTime.Format(s.LastActive, now)}{state}";
                return new SessionVm(s, s.Title, detail, open ? Visibility.Visible : Visibility.Collapsed,
                    open ? "Abierta: clic para ir a su ventana" : $"Continuar en Terminal\n{s.Cwd}",
                    1, isPinned ? UnpinGlyph : PinGlyph, isPinned ? "Desfijar" : "Fijar arriba", run);
            })
            .ToList();
        SessionList.ItemsSource = items;
        SessionsEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSessionClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SessionVm vm) return;
        // Two Claude Code processes on one session overwrite each other's transcript: an open
        // session is brought to the front instead of resumed again.
        if (vm.Running is { } run) ClaudeLauncher.Focus(run.Pid);
        else ClaudeLauncher.Resume(vm.Session);
        HideMenu();
    }

    private void OnNewSessionClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not SessionVm vm) return;
        ClaudeLauncher.NewSession(vm.Session.Cwd);
        HideMenu();
    }

    private void OnPinSessionClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not SessionVm vm) return;
        var pins = _settings.PinnedSessions;
        if (pins.RemoveAll(id => string.Equals(id, vm.Session.Id, StringComparison.OrdinalIgnoreCase)) == 0)
            pins.Add(vm.Session.Id);
        _save();
        LoadSessions();
    }

    // ---- Most used apps ----

    private List<RecentApp> VisibleApps() => RecentAppList.Visible(_settings.RecentApps, AppCount, DateTimeOffset.Now);

    private void RenderApps()
    {
        var now = DateTimeOffset.Now;
        var items = VisibleApps()
            .Select((a, i) => new AppVm(a, a.Name, a.Pinned ? "Fijada" : UseText(a, now), IconFor(a),
                a.Pinned ? UnpinGlyph : PinGlyph, a.Pinned ? "Desfijar" : "Fijar arriba", $"{i + 1}",
                $"{a.Name}\nTecla {i + 1} con el ratón sobre el menú · clic central: ventana nueva"))
            .ToList();
        AppList.ItemsSource = items;
        AppsEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearHistoryButton.Visibility = _settings.RecentApps.Any(a => !a.Pinned && !a.Hidden) ? Visibility.Visible : Visibility.Collapsed;
        var hidden = _settings.RecentApps.Count(a => a.Hidden);
        ShowHiddenButton.Content = $"Mostrar ocultas ({hidden})";
        ShowHiddenButton.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // An app already open comes back to the front; otherwise (or when asked for a new window) it starts.
    private void OpenApp(RecentApp app, bool newWindow)
    {
        var hwnd = newWindow ? IntPtr.Zero : AppWindows.Find(app.Kind, app.Target);
        Log.Info($"launcher: open {app.Name} ({(hwnd != IntPtr.Zero ? "existing window" : newWindow ? "new window" : "launch")})");
        if (hwnd != IntPtr.Zero) AppWindows.Activate(hwnd);
        else PinCatalog.Launch(new PinnedApp(app.Kind, app.Target));
        HideMenu();
    }

    // Keys 1-8 while the pointer is on the menu (the menu never takes the keyboard focus).
    private bool OnDigit(int digit)
    {
        if (!_shown) return false;
        Native.GetCursorPos(out var p);
        if (!IsOverCards(p)) return false;
        var apps = VisibleApps();
        if (digit < 1 || digit > apps.Count) return false;
        var app = apps[digit - 1];
        Dispatcher.BeginInvoke(() => OpenApp(app, newWindow: false));
        return true;
    }

    // All-time minutes in front, not today's: the ranking carries over from day to day and so does this.
    private string UseText(RecentApp app, DateTimeOffset now) =>
        _settings.ScreenTotals.TryGetValue(ScreenTime.KeyOf(app), out var total) && total.Minutes >= 1
            ? $"{AppUsage.FormatMinutes(total.Minutes)} en total"
            : RelativeTime.Format(app.LastUsed, now);

    // Icons load asynchronously inside ManagedShell; one shell item per app for the process lifetime.
    private ShellItem IconFor(RecentApp app)
    {
        var path = app.Kind == PinKind.AppId ? @"shell:AppsFolder\" + app.Target : app.Target;
        if (!_icons.TryGetValue(path, out var item))
        {
            item = new ShellItem(path);
            _icons[path] = item;
        }
        return item;
    }

    private void OnAppClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AppVm vm) return;
        OpenApp(vm.App, newWindow: false);
    }

    private void OnAppMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || (sender as FrameworkElement)?.DataContext is not AppVm vm) return;
        e.Handled = true;
        OpenApp(vm.App, newWindow: true);
    }

    private void OnHideAppClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not AppVm vm) return;
        vm.App.Hidden = true;
        vm.App.Pinned = false;
        _history.MarkDirty();
    }

    private void OnShowHiddenClick(object sender, RoutedEventArgs e)
    {
        foreach (var a in _settings.RecentApps) a.Hidden = false;
        _history.MarkDirty();
    }

    // ---- Crypto ----

    private CryptoReader? _crypto;
    private CryptoReader Crypto => _crypto ??= NewCrypto();

    private CryptoReader NewCrypto()
    {
        var reader = new CryptoReader(Dispatcher);
        reader.Changed += () =>
        {
            if (_shown && _category == CryptoRow) RenderCrypto();
        };
        return reader;
    }
    private static readonly Brush Up = Frozen(Color.FromRgb(0x3F, 0xB9, 0x50));
    private static readonly Brush Down = Frozen(Color.FromRgb(0xE5, 0x53, 0x4B));
    private static readonly Dictionary<string, Brush> CoinBrushes = new()
    {
        ["BTC"] = Frozen(Color.FromRgb(0xF7, 0x93, 0x1A)),
        ["ETH"] = Frozen(Color.FromRgb(0x62, 0x7E, 0xEA)),
        ["SOL"] = Frozen(Color.FromRgb(0x99, 0x45, 0xFF)),
    };

    private void LoadCrypto()
    {
        RenderCrypto();
        Crypto.Start();
    }

    private void RenderCrypto()
    {
        CryptoList.ItemsSource = Crypto.Quotes.Select(q => new CryptoVm(q.Coin.Name, q.Coin.Symbol, q.Coin.Symbol[..1],
            CoinBrushes.GetValueOrDefault(q.Coin.Symbol, SliceBrushes[0]), CryptoPrices.FormatPrice(q.Price, Es),
            q.Change24h is { } c ? (c >= 0 ? "\u25B2 " : "\u25BC ") + CryptoPrices.FormatChange(c, Es) : "—",
            q.Change24h is >= 0 ? Up : q.Change24h is < 0 ? Down : (Brush)FindResource("TextSubtle"))).ToList();
        CryptoStatus.Text = Crypto.Quotes.Count == 0
            ? Crypto.Failed ? "No se pudieron cargar los precios (¿sin conexión?)." : "Cargando precios…"
            : Crypto.Live ? "En directo · Binance, en dólares (USDT)"
            : $"Reconectando… precios de las {Crypto.UpdatedAt:HH:mm:ss}";
    }

    // ---- Screen time: minutes each app spent in front ----

    private Button? _screenTab;

    private static string SinceText(string? since)
    {
        if (!DateTime.TryParseExact(since, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return "Tiempo en primer plano mientras usas el PC.";
        var days = (DateTime.Today - day.Date).Days + 1;
        return $"Contando desde el {day.ToString("d 'de' MMMM 'de' yyyy", Es)} ({(days == 1 ? "1 día" : $"{days} días")}).";
    }

    private void OnScreenTabClick(object sender, RoutedEventArgs e)
    {
        _screenTab = (Button)sender;
        RenderScreenTime();
    }

    private void RenderScreenTime()
    {
        var tab = _screenTab ?? ScreenTodayTab;
        foreach (var t in new[] { ScreenTodayTab, ScreenWeekTab, ScreenTotalTab })
        {
            t.Background = t == tab ? SelectedFill : Brushes.Transparent;
            t.Foreground = t == tab ? (Brush)FindResource("TextPrimary") : (Brush)FindResource("TextSubtle");
        }
        var week = tab == ScreenWeekTab;
        var all = tab == ScreenTotalTab;
        var used = all ? ScreenTime.AllTime(_settings)
            : RecentAppList.ScreenTime(_settings.RecentApps, DateTimeOffset.Now, week).Select(u => (u.App.Name, u.Minutes)).ToList();
        var total = used.Sum(u => u.Minutes);
        var slices = used.Select((u, i) => new UsageSliceVm(u.Name, (long)Math.Round(u.Minutes * 60),
            SliceBrushes[i % SliceBrushes.Length], AppUsage.FormatMinutes(u.Minutes), AppUsage.FormatMinutes(u.Minutes))).ToList();
        ScreenChart.Show(slices, total > 0 ? AppUsage.FormatMinutes(total) : "0 min",
            all ? "en total" : week ? "esta semana" : "hoy");
        ScreenLegend.ItemsSource = slices;
        ScreenEmpty.Visibility = slices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ScreenTop.Text = used.Count == 0 ? "" : $"{(all ? "Más usada de siempre" : "Más usada")}: {used[0].Name}";
        ScreenSince.Text = SinceText(_settings.ScreenTimeSince);
        ScreenCount.Text = used.Count == 1 ? "1 app" : $"{used.Count} apps";
        WeekPanel.Visibility = week ? Visibility.Visible : Visibility.Collapsed;
        if (week) RenderWeekBars();
    }

    private static readonly string[] DayLetters = { "L", "M", "X", "J", "V", "S", "D" };

    // One bar per day, Monday first, as tall as its share of the busiest day; today in the accent colour.
    private void RenderWeekBars()
    {
        var now = DateTimeOffset.Now;
        var monday = ScreenTime.MondayOf(now);
        var days = ScreenTime.DayTotals(_settings, monday);
        var most = Math.Max(1, days.Max());
        var today = (now.Date - monday).Days;
        WeekBars.Children.Clear();
        for (var i = 0; i < 7; i++)
        {
            var cell = new DockPanel { Margin = new Thickness(3, 0, 3, 0), ToolTip = $"{DayLetters[i]}: {AppUsage.FormatMinutes(days[i])}" };
            var label = new TextBlock
            {
                Text = DayLetters[i], FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)FindResource(i == today ? "TextPrimary" : "TextSubtle"),
            };
            DockPanel.SetDock(label, System.Windows.Controls.Dock.Bottom);
            cell.Children.Add(label);
            cell.Children.Add(new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 0, 3),
                Height = days[i] <= 0 ? 2 : Math.Max(4, days[i] / most * 36),
                Background = i == today ? (Brush)FindResource("Accent") : i > today ? WeekBarFuture : WeekBarPast,
            });
            WeekBars.Children.Add(cell);
        }
        ScreenCompare.Text = ScreenTime.Compare(_settings, now) ?? "";
        ScreenCompare.Visibility = ScreenCompare.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static readonly Brush WeekBarPast = FrozenBrush(0x66, 0xFF, 0xFF, 0xFF);
    private static readonly Brush WeekBarFuture = FrozenBrush(0x1F, 0xFF, 0xFF, 0xFF);

    private static Brush FrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void OnPinAppClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not AppVm vm) return;
        vm.App.Pinned = !vm.App.Pinned;
        _history.MarkDirty();
    }

    private void OnRemoveAppClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not AppVm vm) return;
        _settings.RecentApps.Remove(vm.App);
        _history.MarkDirty();
    }

    private void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        RecentAppList.ClearHistory(_settings.RecentApps);
        _history.MarkDirty();
    }

    protected override void OnClosed(EventArgs e)
    {
        _clickWatch.Stop();
        _keys.Dispose();
        _crypto?.Stop();
        _spotifyClock.Stop();
        _chronoTick.Stop();
        ChronoClock.Changed -= ShowChronoRow;
        _spotify.Dispose();
        _songToast?.Close();
        _lyrics?.Close();
        foreach (var item in _icons.Values) item.Dispose();
        _icons.Clear();
        base.OnClosed(e);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
