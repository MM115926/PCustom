using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.App.Shell;
using PCustom.Core.Dock;
using PCustom.Core.Settings;
using PCustom.Core.Shell;
using MsNotifyIcon = ManagedShell.WindowsTray.NotifyIcon;

namespace PCustom.App.Dock;

/// <summary>
/// The floating dock at the bottom of the primary monitor. Hidden below the screen until the cursor
/// rests on the bottom edge; slides up and fades in, and slides back down after a grace period.
/// Never activated (WS_EX_NOACTIVATE): clicks act without taking focus from the user's window.
/// </summary>
public partial class DockWindow : Window
{
    private const double MarginDip = 4;
    private const int RevealDepthPx = 2;
    private const double RestThresholdDip = 12;
    private const int FullscreenCheckEveryTicks = 25;
    private const int DebugCheckEveryTicks = 30;
    private const int ShellFlyoutCheckEveryTicks = 1; // Start is lifted on the first frame it is seen
    // Start's menu edge sits StartGapDip above the dock (Windows' own gap above its taskbar); the
    // menu is drawn StartInsetDip above its host window's bottom (measured pixel-exact on a screenshot:
    // window bottom 1026, menu border at 1013).
    private const double StartGapDip = 12;
    private const double StartInsetDip = 12;
    private enum ShellHost { None, Start, Flyout }
    private static readonly Dictionary<string, ShellHost> ShellHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["StartMenuExperienceHost"] = ShellHost.Start,
        ["SearchHost"] = ShellHost.Start,
        ["ShellExperienceHost"] = ShellHost.Flyout,
        ["ShellHost"] = ShellHost.Flyout,
    };
    private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan ShowDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan HideDuration = TimeSpan.FromMilliseconds(140);
    private static readonly uint TaskbarCreatedMessage = TaskbarNative.RegisterWindowMessage("TaskbarCreated");

    private readonly ShellServices _services;
    private readonly PinCatalog _catalog;
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly HoverController _hover = new(TimeSpan.Zero, Grace);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _clockTimer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ObservableCollection<DockItem> _items = new();
    private readonly Dictionary<nint, string?> _appIds = new();
    private IntPtr _hwnd;
    private int _ticks;
    private Native.POINT? _lastCursor;
    private IdlePacer? _pace;
    private bool _fullscreenHidden;
    private bool _menuOpen;
    private bool _debugHold;
    private bool _refreshQueued;
    private bool _shellFlyoutOpen;
    private readonly Dictionary<uint, ShellHost> _shellPids = new();
    private readonly IntPtr _monitor;
    private readonly bool _isPrimary;
    private readonly TaskbarAppsMode _appsMode;
    private (IntPtr Window, int MonitorBottom)? _liftedStart;
    private bool _keyHold;
    private IntPtr _keyHoldForeground;
    private ContextMenu? _openMenu;
    private UIElement? _openMenuOwner;
    private UIElement? _lastMenuOwner;
    private TimeSpan _lastMenuClosedAt;
    private static readonly TimeSpan MenuReopenGuard = TimeSpan.FromMilliseconds(300);
    private bool _buttonWasDown;

    public IntPtr MonitorHandle => _monitor;
    private PixelRect _trayHost;

    // Reveal animation: 0 = parked below the screen (window hidden), 1 = shown.
    private double _reveal;
    private double _revealFrom;
    private double _revealTo;
    private TimeSpan _revealStart;
    private TimeSpan _revealDuration;
    private IEasingFunction _revealEase = new CubicEase();
    private bool _animating;

    internal DockWindow(ShellServices services, PinCatalog catalog, AppSettings settings, SettingsStore store,
        IntPtr monitor, bool isPrimary, TaskbarAppsMode appsMode)
    {
        InitializeComponent();
        _services = services;
        _catalog = catalog;
        _settings = settings;
        _store = store;
        _monitor = monitor;
        _isPrimary = isPrimary;
        _appsMode = appsMode;

        PCustom.App.Osd.DeviceUse.Changed += ShowDeviceUse;
        PCustom.App.Modules.Chat.ChatUnread.Changed += ShowBadges;
        ShowDeviceUse();
        TaskItems.ItemsSource = _items;
        if (isPrimary)
        {
            TrayIcons.ItemsSource = services.Tray.PinnedIcons;
            OverflowIcons.ItemsSource = services.Tray.UnpinnedIcons;
        }
        else
        {
            // Like Windows' secondary taskbars: tasks and clock, no notification area.
            TrayIcons.Visibility = Visibility.Collapsed;
            OverflowButton.Visibility = Visibility.Collapsed;
        }
        services.WindowsChanged += (_, _) => QueueRefresh();
        _timer.Tick += OnTick;
        // Hidden and the pointer still: 20 checks a second are enough (Start is still lifted in time).
        _pace = new IdlePacer(_timer, TimeSpan.FromMilliseconds(50));
        _clockTimer.Tick += (_, _) => UpdateClock();
        SizeChanged += (_, _) => Reposition();
        DpiChanged += (_, _) => Reposition();
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
        DockRoot.Opacity = 0;
        UpdateClock();
        Refresh();
    }

    /// <summary>Raised when explorer (re)creates its taskbar, or a tray service broadcasts it.</summary>
    public event Action? TaskbarCreated;

    /// <summary>Creates the window handle without showing it; the dock first appears on hover.</summary>
    public void Initialize()
    {
        new WindowInteropHelper(this).EnsureHandle();
        _timer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE,
            (IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        var source = HwndSource.FromHwnd(_hwnd)!;
        source.CompositionTarget!.BackgroundColor = Colors.Transparent;
        source.AddHook(WndProc);
        Backdrop.Apply(_hwnd, BackdropKind.AccentAcrylic);
        Backdrop.SetCorners(_hwnd, Backdrop.CornerRound);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_MOUSEACTIVATE)
        {
            handled = true;
            return (IntPtr)Native.MA_NOACTIVATE;
        }
        if ((uint)msg == TaskbarCreatedMessage)
        {
            Log.Info("dock: TaskbarCreated");
            Dispatcher.InvokeAsync(() => TaskbarCreated?.Invoke());
        }
        return IntPtr.Zero;
    }


    // ---- window previews ------------------------------------------------------------------------

    private readonly DispatcherTimer _previewDelay = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer _previewLinger = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DockPreview? _preview;
    private readonly DockSnapGroups _snapGroups = new();
    private int _previewCount;
    private FrameworkElement? _previewButton;
    private bool _previewTimersWired;

    private void WirePreviewTimers()
    {
        if (_previewTimersWired) return;
        _previewTimersWired = true;
        _previewDelay.Tick += (_, _) =>
        {
            _previewDelay.Stop();
            ShowPreview();
        };
        // Gone once the pointer is off both the button and the preview for a moment.
        _previewLinger.Tick += (_, _) =>
        {
            if (_preview is { Showing: true } p && (p.IsMouseOver || _previewButton?.IsMouseOver == true || _menuOpen)) return;
            _previewLinger.Stop();
            HidePreview();
        };
    }

    private void OnItemMouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DockItem item } button) return;
        WirePreviewTimers();
        _previewLinger.Stop();
        _previewButton = button;
        var previews = _settings.Dock.Previews && item.AppWindows.Count > 0;
        // The preview shows the titles; the tooltip would sit on top of it.
        ToolTipService.SetIsEnabled(button, !previews);
        _previewDelay.Stop();
        if (!previews)
        {
            HidePreview();
            return;
        }
        // Already showing another app's windows: switch straight away.
        if (_preview is { Showing: true }) ShowPreview();
        else _previewDelay.Start();
    }

    private void OnItemMouseLeave(object sender, MouseEventArgs e)
    {
        _previewDelay.Stop();
        if (_flyoutFor == "volume") HideFlyout();
        if (_preview is { Showing: true }) _previewLinger.Start();
    }

    private void ShowPreview(bool linger = true)
    {
        if (_previewButton is not { DataContext: DockItem item } button || item.AppWindows.Count == 0 || !button.IsLoaded) return;
        if (_preview is null)
        {
            _preview = new DockPreview();
            _preview.Picked += Activate;
            _preview.GroupPicked += ActivateGroup;
            _preview.CloseRequested += w => w.Close();
            _preview.MenuRequested += ShowWindowMenu;
        }
        _previewCount = item.AppWindows.Count;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var topLeft = button.PointToScreen(new Point(0, 0));
        var anchor = new Rect(topLeft.X / scale, topLeft.Y / scale, button.ActualWidth, button.ActualHeight);
        _preview.Present(item.AppWindows, GroupsFor(item), anchor);
        WirePreviewTimers();
        if (linger) _previewLinger.Start();
    }

    // The sets of windows laid out together that one of the app's windows belongs to.
    private List<DockPreview.Group> GroupsFor(DockItem item)
    {
        var all = _services.Windows.ToList();
        _snapGroups.Scan(all);
        var byHandle = new Dictionary<nint, ApplicationWindow>();
        foreach (var w in all) byHandle.TryAdd(w.Handle, w);
        var result = new List<DockPreview.Group>();
        var seen = new HashSet<nint>();
        foreach (var w in item.AppWindows)
        {
            if (_snapGroups.For(w.Handle) is not { } group || !seen.Add(group.Members[0].Handle)) continue;
            if (group.Members.Any(m => !byHandle.ContainsKey(m.Handle))) continue;
            var work = group.Work;
            double width = Math.Max(1, work.Right - work.Left), height = Math.Max(1, work.Bottom - work.Top);
            // Bottom first, so the thumbnails overlap the way the windows do.
            var parts = group.Members.Reverse().Select(m =>
            {
                var left = Math.Clamp((m.Frame.Left - work.Left) / width, 0, 1);
                var top = Math.Clamp((m.Frame.Top - work.Top) / height, 0, 1);
                var right = Math.Clamp((m.Frame.Right - work.Left) / width, left, 1);
                var bottom = Math.Clamp((m.Frame.Bottom - work.Top) / height, top, 1);
                return (byHandle[m.Handle], new Rect(left, top, right - left, bottom - top));
            }).ToList();
            result.Add(new DockPreview.Group(parts, w, width / height));
        }
        return result;
    }

    // The others first, without the focus, then the one whose app was pointed at.
    private void ActivateGroup(DockPreview.Group group)
    {
        Log.Info($"dock: bringing back {group.Parts.Count} windows laid out together");
        foreach (var (w, _) in group.Parts)
        {
            if (w.Handle == group.Target.Handle) continue;
            if (Native.IsIconic(w.Handle)) ShowWindow(w.Handle, SwShowNoActivate);
            Native.SetWindowPos(w.Handle, IntPtr.Zero, 0, 0, 0, 0, SwpNoMoveSize | Native.SWP_NOACTIVATE);
        }
        Activate(group.Target);
    }

    private const int SwShowNoActivate = 4;
    private const uint SwpNoMoveSize = 0x0003;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    private void HidePreview()
    {
        _previewDelay.Stop();
        _previewLinger.Stop();
        _preview?.Dismiss();
    }

    // ---- an app's volume over its button --------------------------------------------------------

    private readonly DispatcherTimer _flyoutHide = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    private DockFlyout? _flyout;
    private string? _flyoutFor;
    private bool _flyoutTimersWired;

    private DockFlyout Flyout
    {
        get
        {
            if (!_flyoutTimersWired)
            {
                _flyoutTimersWired = true;
                // The volume card stays a moment after the last wheel turn.
                _flyoutHide.Tick += (_, _) =>
                {
                    _flyoutHide.Stop();
                    if (_flyoutFor == "volume") HideFlyout();
                };
            }
            return _flyout ??= new DockFlyout();
        }
    }

    private void HideFlyout()
    {
        _flyoutHide.Stop();
        _flyoutFor = null;
        _flyout?.Dismiss();
    }

    private (DockItem Item, FrameworkElement Button)? ItemAt(object source)
    {
        for (var d = source as DependencyObject; d is not null && d != TaskItems; d = VisualTreeHelper.GetParent(d))
        {
            if (d is Button { DataContext: DockItem item } b) return (item, b);
        }
        return null;
    }

    // Each notch 5 %; turning it up unmutes. False when the app has no sound (the wheel then scrolls).
    private bool WheelVolume(DockItem item, FrameworkElement button, int delta)
    {
        if (item.AppWindows.Count == 0 || DockAudio.For(item.AppWindows) is not { } audio) return false;
        var step = 0.05f * delta / 120f;
        var level = Math.Clamp(MathF.Round((audio.Level + step) * 20) / 20, 0f, 1f);
        try
        {
            audio.SetLevel(level);
            if (step > 0 && audio.Muted) audio.SetMuted(false);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Log.Error("dock: app volume", ex);
            return false;
        }
        HidePreview();
        _ = Flyout;
        _flyoutFor = "volume";
        Flyout.Body = VolumeBody(item, level, audio.Muted);
        Flyout.Present(button);
        _flyoutHide.Stop();
        _flyoutHide.Start();
        return true;
    }

    private static TextBlock Text(string text, double size, Brush brush, double? width = null) => new()
    {
        Text = text, FontSize = size, Foreground = brush, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, Width = width ?? double.NaN, TextAlignment = TextAlignment.Center,
    };

    private Brush Primary => (Brush)FindResource("TextPrimary");
    private Brush Subtle => (Brush)FindResource("TextSubtle");

    private UIElement VolumeBody(DockItem item, float level, bool muted)
    {
        const double barWidth = 150;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Image { Source = item.Icon, Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(new TextBlock { Text = item.Title, FontSize = 11.5, Foreground = Subtle, MaxWidth = barWidth, TextTrimming = TextTrimming.CharacterEllipsis });
        var bar = new Grid { Width = barWidth, Height = 4, Margin = new Thickness(0, 5, 0, 0) };
        bar.Children.Add(new Border { Background = MakeBrush(0x40, 0x40, 0x48), CornerRadius = new CornerRadius(2) });
        bar.Children.Add(new Border
        {
            Background = muted ? Subtle : (Brush)FindResource("Accent"), CornerRadius = new CornerRadius(2),
            Width = barWidth * level, HorizontalAlignment = HorizontalAlignment.Left,
        });
        middle.Children.Add(bar);
        row.Children.Add(middle);
        row.Children.Add(Text(muted ? "Silencio" : $"{Math.Round(level * 100)} %", 12, Primary, 52));
        return row;
    }

    private static Brush MakeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void ShowBadges()
    {
        foreach (var item in _items) item.SetBadge(UnreadFor(item));
    }

    // WhatsApp by its package; Instagram (installed from Chrome, or a Chrome window on it) by its name.
    private static int UnreadFor(DockItem item)
    {
        if (item.Key.Contains("WhatsAppDesktop", StringComparison.OrdinalIgnoreCase))
            return PCustom.App.Modules.Chat.ChatUnread.Of("whatsapp");
        if (item.Title.Contains("Instagram", StringComparison.OrdinalIgnoreCase)
            || item.Key.Contains("instagram", StringComparison.OrdinalIgnoreCase))
            return PCustom.App.Modules.Chat.ChatUnread.Of("instagram");
        return 0;
    }

    private void ShowDeviceUse()
    {
        var onClock = PCustom.App.Osd.DeviceUse.OnClock;
        Show(MicInUse, onClock ? Array.Empty<string>() : PCustom.App.Osd.DeviceUse.MicrophoneShown, "Usando el micrófono: ");
        Show(CameraInUse, onClock ? Array.Empty<string>() : PCustom.App.Osd.DeviceUse.CameraShown, "Usando la cámara: ");

        // Fades in and out; the tooltip keeps the last apps while it fades away.
        static void Show(TextBlock mark, IReadOnlyList<string> apps, string tip)
        {
            var fade = TimeSpan.FromMilliseconds(250);
            if (apps.Count > 0)
            {
                mark.ToolTip = tip + string.Join(", ", apps);
                if (mark.Visibility == Visibility.Visible && mark.Tag is not "leaving") return;
                mark.Tag = null;
                if (mark.Visibility != Visibility.Visible)
                {
                    mark.BeginAnimation(OpacityProperty, null);
                    mark.Opacity = 0;
                    mark.Visibility = Visibility.Visible;
                }
                mark.BeginAnimation(OpacityProperty, new DoubleAnimation(1, fade));
                return;
            }
            if (mark.Visibility != Visibility.Visible || mark.Tag is "leaving") return;
            mark.Tag = "leaving";
            var out_ = new DoubleAnimation(0, fade);
            out_.Completed += (_, _) =>
            {
                if (mark.Tag is not "leaving") return;
                mark.Tag = null;
                mark.Visibility = Visibility.Collapsed;
            };
            mark.BeginAnimation(OpacityProperty, out_);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        PCustom.App.Osd.DeviceUse.Changed -= ShowDeviceUse;
        PCustom.App.Modules.Chat.ChatUnread.Changed -= ShowBadges;
        _previewDelay.Stop();
        _previewLinger.Stop();
        _preview?.Close();
        _flyoutHide.Stop();
        _flyout?.Close();
        _timer.Stop();
        _clockTimer.Stop();
        StopAnimation();
        UnliftStart();
        // Static event: without this a closed dock stays alive and keeps repositioning a dead handle.
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
        _hwnd = IntPtr.Zero;
        base.OnClosed(e);
    }

    private void OnSystemParameterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.WorkArea)) Reposition();
    }

    /// <summary>Debug flag dock-restart: stop and start the dock inside this process.</summary>
    public event Action? RestartRequested;

    // ---- hover / reveal -------------------------------------------------------------------------

    private void OnTick(object? sender, EventArgs e)
    {
        _ticks++;
        if (_isPrimary && _ticks % DebugCheckEveryTicks == 0) CheckDebugFlags();
        if (_ticks % FullscreenCheckEveryTicks == 0) UpdateFullscreen();
        if (_fullscreenHidden)
        {
            _pace?.Report(false);
            return;
        }

        Native.GetCursorPos(out var p);
        var (monitor, _) = ForegroundReader.Of(_monitor);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var moved = _lastCursor is { } last ? Math.Sqrt(Square(p.X - last.X) + Square(p.Y - last.Y)) : 0;
        _lastCursor = p;
        _pace?.Report(moved > 0 || _hover.State == HoverState.Expanded || _keyHold);

        var shown = _hover.State == HoverState.Expanded;
        var inside = DockGeometry.IsInRevealZone(p.X, p.Y, monitor, RevealDepthPx)
            || (shown && DockGeometry.IsOverShownDock(p.X, p.Y, CurrentRect(1), monitor));
        if (_ticks % ShellFlyoutCheckEveryTicks == 0) _shellFlyoutOpen = ShellFlyoutOpen();
        HideOnOutsideClick(p, shown, monitor);
        shown = _hover.State == HoverState.Expanded;
        UpdateKeyHold();
        var hold = _debugHold || _shellFlyoutOpen || _preview?.Showing == true
            || (shown && (_menuOpen || OverflowRow.Visibility == Visibility.Visible || PopupMenuVisible()));
        // Shown by the Windows key: no resting-pointer requirement, the cursor may be anywhere.
        var changed = _keyHold
            ? _hover.Update(true, _clock.Elapsed)
            : _hover.Update(inside || hold, moved, RestThresholdDip * scale, _clock.Elapsed);
        if (!changed) return;
        if (_hover.State == HoverState.Expanded) Reveal();
        else Conceal();
    }

    private static double Square(double v) => v * v;

    // Start (Win key), search, quick settings or the notification center is in front on this
    // monitor: the native taskbar shows under them, so the dock does too. Matched by host process,
    // cached per pid.
    private bool ShellFlyoutOpen()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(fg, out var pid);
        if (!_shellPids.TryGetValue(pid, out var host))
        {
            if (_shellPids.Count > 256) _shellPids.Clear(); // pids get reused; keep the cache small
            try
            {
                using var p = Process.GetProcessById((int)pid);
                host = ShellHosts.GetValueOrDefault(p.ProcessName, ShellHost.None);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                host = ShellHost.None;
            }
            _shellPids[pid] = host;
        }
        if (host == ShellHost.None) return false;
        if (Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST) != _monitor) return false;
        if (host == ShellHost.Start) LiftStart(fg);
        return true;
    }

    // Start's host window reaches the monitor bottom and draws the menu above a band it keeps for
    // the taskbar; moving the window up moves the menu with it. Windows keeps the moved position
    // across openings, so the target is absolute and the window goes back down when the dock closes.
    private void LiftStart(IntPtr start)
    {
        Native.GetWindowRect(start, out var r);
        var (monitor, _) = ForegroundReader.Of(_monitor);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // With the native taskbar on auto-hide, Windows leaves no taskbar band: the menu is drawn
        // StartInsetDip above the window's bottom. Put that edge StartGapDip above the shown dock.
        var target = CurrentRect(1).Top - (int)Math.Round((StartGapDip - StartInsetDip) * scale);
        var dy = target - r.Bottom;
        if (dy == 0) return;
        Native.SetWindowPos(start, IntPtr.Zero, r.Left, r.Top + dy, 0, 0,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | SwpNoSize);
        _liftedStart = (start, monitor.Bottom);
    }

    private void UnliftStart()
    {
        if (_liftedStart is not var (start, bottom) || !TaskbarNative.IsWindow(start)) return;
        Native.GetWindowRect(start, out var r);
        if (r.Bottom != bottom)
        {
            Native.SetWindowPos(start, IntPtr.Zero, r.Left, r.Top + (bottom - r.Bottom), 0, 0,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | SwpNoSize);
        }
        _liftedStart = null;
    }

    // Another app's context menu (e.g. a tray icon's) is open: keep the dock up under it.
    private static bool PopupMenuVisible()
    {
        var menu = TaskbarNative.FindWindow("#32768", null);
        return menu != IntPtr.Zero && Native.IsWindowVisible(menu);
    }

    private void Reveal()
    {
        if (!IsVisible)
        {
            _reveal = 0;
            Reposition();
            Show();
        }
        Animate(1, ShowDuration, EasingMode.EaseOut);
    }

    private void Conceal()
    {
        CloseMenu();
        HidePreview();
        HideFlyout();
        Animate(0, HideDuration, EasingMode.EaseIn);
    }

    private void Animate(double to, TimeSpan duration, EasingMode mode)
    {
        _revealFrom = _reveal;
        _revealTo = to;
        _revealStart = _clock.Elapsed;
        _revealDuration = duration;
        _revealEase = new CubicEase { EasingMode = mode };
        if (_animating) return;
        _animating = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var t = Math.Clamp((_clock.Elapsed - _revealStart) / _revealDuration, 0, 1);
        _reveal = _revealFrom + (_revealTo - _revealFrom) * _revealEase.Ease(t);
        Reposition();
        if (t < 1) return;
        StopAnimation();
        if (_revealTo == 0) FinishConceal();
    }

    private void FinishConceal()
    {
        _reveal = 0;
        OverflowRow.Visibility = Visibility.Collapsed;
        Hide();
    }

    private void ForceConceal()
    {
        _hover.ForceCollapse();
        StopAnimation();
        FinishConceal();
    }

    private PixelRect CurrentRect(double reveal)
    {
        var (monitor, workArea) = ForegroundReader.Of(_monitor);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return DockGeometry.Place(workArea, monitor.Bottom, ActualWidth, ActualHeight, MarginDip, scale, reveal);
    }

    // One SetWindowPos per frame moving the window only; WPF keeps sizing it to its content.
    private void Reposition()
    {
        if (_hwnd == IntPtr.Zero) return;
        var (monitor, workArea) = ForegroundReader.Of(_monitor);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        DockRoot.MaxWidth = Math.Max(200, (workArea.Right - workArea.Left) / scale - 2 * MarginDip);
        var r = DockGeometry.Place(workArea, monitor.Bottom, ActualWidth, ActualHeight, MarginDip, scale, _reveal);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, r.Left, r.Top, 0, 0,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | SwpNoSize);
        DockRoot.Opacity = _reveal;
        var shown = DockGeometry.Place(workArea, monitor.Bottom, ActualWidth, ActualHeight, MarginDip, scale, 1);
        if (_isPrimary && shown != _trayHost)
        {
            _trayHost = shown;
            UpdateTrayHost(shown);
        }
    }

    private const uint SwpNoSize = 0x0001;

    // Apps ask the tray where the taskbar is (ABM_GETTASKBARPOS) to place their popups.
    private void UpdateTrayHost(PixelRect shown)
    {
        _services.Tray.SetTrayHostSizeData(new TrayHostSizeData
        {
            edge = NativeMethods.ABEdge.ABE_BOTTOM,
            rc = new NativeMethods.Rect(shown.Left, shown.Top, shown.Right, shown.Bottom),
        });
    }

    private void UpdateFullscreen()
    {
        Native.SHQueryUserNotificationState(out var state);
        var (monitor, _) = ForegroundReader.Of(_monitor);
        var foreground = ForegroundReader.Read();
        var fullscreen = FullscreenPolicy.ShouldHide(foreground, monitor, state);
        if (fullscreen == _fullscreenHidden) return;
        _fullscreenHidden = fullscreen;
        Log.Info($"dock fullscreen {(fullscreen ? "hide" : "show")}: shellState={state} {ForegroundReader.Describe(foreground)}");
        if (fullscreen) ForceConceal();
    }

    // ---- debug flags (agent verification without moving the cursor) -----------------------------

    private void CheckDebugFlags()
    {
        if (DebugFlags.Consume("dock-show"))
        {
            _debugHold = true;
            Log.Info("dock debug: show");
        }
        if (DebugFlags.Consume("dock-hide"))
        {
            _debugHold = false;
            Log.Info("dock debug: hide");
        }
        if (DebugFlags.Consume("dock-start"))
        {
            Log.Info("dock debug: start menu");
            ShellHelper.ShowStartMenu();
        }
        if (DebugFlags.Consume("dock-overflow"))
        {
            OverflowRow.Visibility = OverflowRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }
        if (DebugFlags.Consume("dock-dump")) Dump();
        if (DebugFlags.Consume("dock-preview"))
        {
            var item = _items.FirstOrDefault(i => i.AppWindows.Count > 0);
            Log.Info($"dock debug: preview {(item is null ? "none" : "first running app")}");
            if (item is not null && TaskItems.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement b)
            {
                _previewButton = b;
                ShowPreview(linger: false);
                Log.Info($"dock debug: preview thumbnails={_preview?.ThumbCount} size={_preview?.ActualWidth:0}x{_preview?.ActualHeight:0}");
            }
        }
        if (DebugFlags.Consume("dock-preview-hide")) HidePreview();
        // Only ever on the test windows: nothing else is titled like this.
        var test = _items.FirstOrDefault(i => i.AppWindows.Any(w => w.Title?.Contains("PCustomTest") == true));
        if (DebugFlags.Consume("dock-test-preview") && test is not null && TaskItems.ItemContainerGenerator.ContainerFromItem(test) is FrameworkElement tb)
        {
            _previewButton = tb;
            ShowPreview(linger: false);
            var at = _preview!.PointToScreen(new Point(0, 0));
            Log.Info($"dock debug: test preview hwnd={new WindowInteropHelper(_preview).Handle} at {at.X:0},{at.Y:0} size={_preview.ActualWidth:0}x{_preview.ActualHeight:0} {_preview.DebugLayout()}");
        }
        if (DebugFlags.Consume("dock-test-press") && _preview is { Showing: true } pressed)
        {
            var c = pressed.PointToScreen(new Point(pressed.ActualWidth / 2, pressed.ActualHeight / 2));
            OnPressOutside(new Native.POINT { X = (int)c.X, Y = (int)c.Y }, ForegroundReader.Of(_monitor).Item1);
            Log.Info($"dock debug: press on the preview, still showing={_preview.Showing}");
        }
        if (DebugFlags.Consume("dock-test-menu") && test is not null && TaskItems.ItemContainerGenerator.ContainerFromItem(test) is FrameworkElement mb)
        {
            ShowItemMenu(mb, test);
            Log.Info($"dock debug: item menu: {string.Join(" | ", _openMenu!.Items.OfType<MenuItem>().Select(i => i.Header))}");
        }
        foreach (var what in new[] { "card", "close", "right", "middle", "reveal" })
            if (DebugFlags.Consume($"dock-test-click-{what}")) _preview?.DebugClick(what);
        if (DebugFlags.Consume("dock-test-menu-close")) CloseMenu();
        if (DebugFlags.Consume("dock-test-endtask") && test is not null) EndTask(TaskEnder.Owners(test.AppWindows.Where(w => w.Title?.Contains("PCustomTest") == true).Select(w => (nint)w.Handle)));
        var showGroup = DebugFlags.Consume("dock-preview-group");
        var pickGroup = DebugFlags.Consume("dock-group-pick");
        if (showGroup || pickGroup)
        {
            _snapGroups.Scan(_services.Windows.ToList());
            var item = _items.FirstOrDefault(i => i.AppWindows.Any(w => _snapGroups.For(w.Handle) is not null));
            var groups = item is null ? new List<DockPreview.Group>() : GroupsFor(item);
            Log.Info($"dock debug: windows laid out together {(item is null ? "none" : $"{groups.Count} set(s) of {string.Join("+", groups.Select(g => g.Parts.Count))}")}");
            if (item is not null && showGroup && TaskItems.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement b)
            {
                _previewButton = b;
                ShowPreview(linger: false);
                var at = _preview!.PointToScreen(new Point(0, 0));
                Log.Info($"dock debug: preview thumbnails={_preview.ThumbCount} at {at.X:0},{at.Y:0} size={_preview.ActualWidth:0}x{_preview.ActualHeight:0}");
            }
            if (pickGroup && groups.Count > 0) ActivateGroup(groups[0]);
        }
        if (DebugFlags.Consume("dock-restart"))
        {
            Log.Info("dock debug: restart");
            RestartRequested?.Invoke();
        }
    }

    // Counts, app ids and executable names only: never window or tray titles.
    private void Dump()
    {
        Log.Info($"dock dump: items={_items.Count} tray pinned={_services.Tray.PinnedIcons.Cast<object>().Count()} " +
            $"unpinned={_services.Tray.UnpinnedIcons.Cast<object>().Count()} visible={IsVisible} reveal={_reveal:0.00} " +
            $"hover={_hover.State} fullscreenHidden={_fullscreenHidden}");
        foreach (var item in _items)
        {
            var exe = item.Windows.Count > 0 ? System.IO.Path.GetFileName(item.Windows[0].ExePath ?? "") : "";
            Log.Info($"dock dump: item pinned={item.IsPinned} windows={item.Windows.Count} active={item.IsActive} " +
                $"appId={item.Windows.FirstOrDefault().AppId ?? item.Pin?.Target} exe={exe}");
        }
    }

    // ---- items -----------------------------------------------------------------------------------

    private void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _refreshQueued = false;
            Refresh();
        }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        var appWindows = _services.Windows.ToList();
        var byHandle = new Dictionary<nint, ApplicationWindow>();
        var infos = new List<WindowInfo>();
        foreach (var w in appWindows)
        {
            if (!TaskbarApps.ShowsOn(_appsMode, _isPrimary, w.HMonitor == _monitor)) continue;
            if (!byHandle.TryAdd(w.Handle, w)) continue;
            infos.Add(new WindowInfo(w.Handle, AppIdOf(w), w.WinFileName, w.IsMinimized));
            w.PropertyChanged -= OnWindowPropertyChanged;
            w.PropertyChanged += OnWindowPropertyChanged;
        }
        foreach (var gone in _appIds.Keys.Where(h => !byHandle.ContainsKey(h)).ToList()) _appIds.Remove(gone);
        // Seen while still on screen, so a set minimized afterwards is still known.
        _snapGroups.Scan(appWindows);

        var pins = (_settings.Dock.Pins ?? new List<PinnedApp>()).Select(_catalog.KeyFor).ToList();
        var built = TaskbarGrouping.Build(pins, infos);

        for (var i = 0; i < built.Count; i++)
        {
            var b = built[i];
            var existing = _items.FirstOrDefault(x => x.Key == b.Key);
            var item = existing ?? new DockItem(b.Key);
            var windows = b.Windows.Select(w => byHandle[w.Handle]).ToList();
            var icon = b.Pin is { } pin ? _catalog.IconFor(pin) : windows.FirstOrDefault()?.Icon;
            icon ??= windows.FirstOrDefault()?.Icon;
            var title = windows.Count == 1 ? windows[0].Title : b.Pin is { } p ? _catalog.NameFor(p) : windows.FirstOrDefault()?.Title ?? "";
            item.Update(b, windows, icon, title ?? "");
            item.SetBadge(UnreadFor(item));
            var at = _items.IndexOf(item);
            if (at < 0) _items.Insert(i, item);
            else if (at != i) _items.Move(at, i);
        }
        while (_items.Count > built.Count) _items.RemoveAt(_items.Count - 1);

        foreach (var pin in _settings.Dock.Pins ?? new List<PinnedApp>())
        {
            var shellItem = _catalog.ItemFor(pin);
            shellItem.PropertyChanged -= OnPinIconChanged;
            shellItem.PropertyChanged += OnPinIconChanged;
        }

        // A window opened or closed under an open preview.
        if (_preview is { Showing: true } && _previewButton is { DataContext: DockItem shown })
        {
            if (!_items.Contains(shown) || shown.AppWindows.Count == 0) HidePreview();
            else if (shown.AppWindows.Count != _previewCount) ShowPreview();
        }
    }

    private void OnWindowPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ApplicationWindow.State) or nameof(ApplicationWindow.Icon)
            or nameof(ApplicationWindow.Title) or nameof(ApplicationWindow.ShowInTaskbar)
            or nameof(ApplicationWindow.HMonitor))
        {
            QueueRefresh();
        }
    }

    private void OnPinIconChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "LargeIcon" or "DisplayName") QueueRefresh();
    }

    private string? AppIdOf(ApplicationWindow w)
    {
        if (_appIds.TryGetValue(w.Handle, out var cached)) return cached;
        var id = w.AppUserModelID;
        if (string.IsNullOrWhiteSpace(id)) id = ShellHelper.GetAppUserModelIdForHandle(w.Handle);
        id = TaskbarGrouping.EffectiveAppId(id, w.WinFileName);
        _appIds[w.Handle] = id;
        return id;
    }

    private void OnItemMouseUp(object sender, MouseButtonEventArgs e)
    {
        HidePreview();
        if ((sender as FrameworkElement)?.DataContext is not DockItem item) return;
        e.Handled = true;
        switch (e.ChangedButton)
        {
            case MouseButton.Left:
                Click(item);
                break;
            case MouseButton.Middle:
                LaunchNew(item);
                break;
            case MouseButton.Right:
                ShowItemMenu((FrameworkElement)sender, item);
                break;
        }
    }

    private void Click(DockItem item)
    {
        var action = TaskbarClick.Decide(item.Windows, Native.GetForegroundWindow());
        var window = item.AppWindows.FirstOrDefault(w => w.Handle == action.Window);
        switch (action.Kind)
        {
            case ClickActionKind.Launch:
                LaunchNew(item);
                break;
            case ClickActionKind.Minimize:
                window?.Minimize();
                break;
            case ClickActionKind.Activate when window is not null:
                Activate(window);
                break;
        }
    }

    // The click is user input delivered to this process, which allows SetForegroundWindow; if the
    // foreground lock still refuses, SwitchToThisWindow is the fallback.
    private void Activate(ApplicationWindow window)
    {
        window.BringToFront();
        var check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        check.Tick += (_, _) =>
        {
            check.Stop();
            if (Native.GetForegroundWindow() == window.Handle || Native.IsIconic(window.Handle)) return;
            Log.Info("dock: activation refused, using SwitchToThisWindow");
            TaskbarNative.SwitchToThisWindow(window.Handle, true);
        };
        check.Start();
    }

    private static void LaunchNew(DockItem item)
    {
        if (item.Pin is { } pin)
        {
            PinCatalog.Launch(pin);
            return;
        }
        var first = item.Windows.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first.AppId) && first.AppId.Contains('!'))
            PinCatalog.Launch(new PinnedApp(PinKind.AppId, first.AppId));
        else if (!string.IsNullOrWhiteSpace(first.ExePath))
            PinCatalog.LaunchExe(first.ExePath);
    }

    private void ShowItemMenu(FrameworkElement target, DockItem item)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("DockMenu"), PlacementTarget = target, Placement = PlacementMode.Top };
        var first = item.Windows.FirstOrDefault();
        if (item.Pin is not null || !string.IsNullOrWhiteSpace(first.ExePath) || first.AppId?.Contains('!') == true)
            menu.Items.Add(WindowMenuItem("Nueva ventana", true, () => LaunchNew(item)));
        var pinItem = new MenuItem { Header = item.IsPinned ? "Desanclar" : "Anclar", Style = (Style)FindResource("DockMenuItem") };
        pinItem.Click += (_, _) => TogglePin(item);
        pinItem.IsEnabled = item.IsPinned || PinFor(item) is not null;
        menu.Items.Add(pinItem);
        if (item.IsRunning)
        {
            var close = new MenuItem
            {
                Header = item.Windows.Count == 1 ? "Cerrar ventana" : "Cerrar todas las ventanas",
                Style = (Style)FindResource("DockMenuItem"),
            };
            close.Click += (_, _) =>
            {
                foreach (var w in item.AppWindows) w.Close();
            };
            menu.Items.Add(close);
            var owners = TaskEnder.Owners(item.AppWindows.Select(w => (nint)w.Handle));
            if (owners.Count > 0) menu.Items.Add(WindowMenuItem("Finalizar tarea", true, () => EndTask(owners)));
        }
        Log.Info($"dock: item menu ({menu.Items.Count} entries)");
        OpenMenu(menu);
    }

    private void EndTask(IReadOnlyList<int> owners)
    {
        if (!TaskEnder.End(owners))
            PCustom.App.Desk.DarkDialog.Inform(null, "No se pudo finalizar la tarea", "Windows no ha dejado cerrarla. Suele pasar con los programas abiertos como administrador.");
    }

    // A right click on a window's preview: what the window's own title bar menu offers.
    private void ShowWindowMenu(FrameworkElement card, ApplicationWindow window)
    {
        Log.Info("dock: window menu");
        var minimized = Native.IsIconic(window.Handle);
        var maximized = IsZoomed(window.Handle);
        var menu = new ContextMenu { Style = (Style)FindResource("DockMenu"), PlacementTarget = card, Placement = PlacementMode.Top };
        menu.Items.Add(WindowMenuItem("Restaurar", minimized || maximized, () => { HidePreview(); window.Restore(); }));
        menu.Items.Add(WindowMenuItem("Minimizar", !minimized, () => { HidePreview(); window.Minimize(); }));
        menu.Items.Add(WindowMenuItem("Maximizar", !maximized, () => { HidePreview(); window.Maximize(); }));
        menu.Items.Add(WindowMenuItem("Cerrar", true, () => window.Close()));
        var owners = TaskEnder.Owners(new[] { (nint)window.Handle });
        if (owners.Count > 0) menu.Items.Add(WindowMenuItem("Finalizar tarea", true, () => EndTask(owners)));
        OpenMenu(menu);
    }

    private MenuItem WindowMenuItem(string text, bool enabled, Action action)
    {
        var item = new MenuItem { Header = text, Style = (Style)FindResource("DockMenuItem"), IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hwnd);

    // What pinning a running, unpinned app stores: its package app id, else its executable.
    private static PinnedApp? PinFor(DockItem item)
    {
        var first = item.Windows.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first.AppId) && first.AppId.Contains('!')) return new PinnedApp(PinKind.AppId, first.AppId);
        if (!string.IsNullOrWhiteSpace(first.ExePath)) return new PinnedApp(PinKind.Shortcut, first.ExePath);
        return null;
    }

    private void TogglePin(DockItem item)
    {
        var pins = _settings.Dock.Pins ??= new List<PinnedApp>();
        if (item.Pin is { } pin) pins.Remove(pin);
        else if (PinFor(item) is { } add && !pins.Contains(add)) pins.Add(add);
        _store.Save(_settings);
        Refresh();
    }

    private void OnTaskWheel(object sender, MouseWheelEventArgs e)
    {
        if (_settings.Dock.AppVolumeWheel && ItemAt(e.OriginalSource) is { } hit && WheelVolume(hit.Item, hit.Button, e.Delta))
        {
            e.Handled = true;
            return;
        }
        TaskScroller.ScrollToHorizontalOffset(TaskScroller.HorizontalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    // ---- start, clock, tray ----------------------------------------------------------------------

    private void OnPowerClick(object sender, RoutedEventArgs e)
    {
        // Pressing the button while its menu is open is a toggle. The menu's mouse capture may have
        // closed it on the press, just before this Click: treat that as the same toggle.
        if (_openMenu is { IsOpen: true } && _openMenuOwner == PowerButton)
        {
            CloseMenu();
            return;
        }
        if (_lastMenuOwner == PowerButton && _clock.Elapsed - _lastMenuClosedAt < MenuReopenGuard) return;

        var menu = new ContextMenu
        {
            Style = (Style)FindResource("DockMenu"),
            PlacementTarget = PowerButton,
            Placement = PlacementMode.Top,
        };
        foreach (var (label, action) in PowerActions.All)
        {
            var item = new MenuItem { Header = label, Style = (Style)FindResource("DockMenuItem") };
            item.Click += (_, _) =>
            {
                Log.Info($"dock: power {action}");
                PowerActions.Run(action);
            };
            menu.Items.Add(item);
        }
        OpenMenu(menu);
    }

    // The dock never activates, so a WPF context menu does not close on an outside click by itself:
    // CloseMenuOnOutsideClick and Conceal close it.
    private void OpenMenu(ContextMenu menu)
    {
        CloseMenu();
        var owner = menu.PlacementTarget;
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            _lastMenuOwner = owner;
            _lastMenuClosedAt = _clock.Elapsed;
            if (_openMenu == menu)
            {
                _openMenu = null;
                _openMenuOwner = null;
            }
        };
        _openMenu = menu;
        _openMenuOwner = owner;
        menu.IsOpen = true;
    }

    private void CloseMenu()
    {
        if (_openMenu is { } menu) menu.IsOpen = false;
        _openMenu = null;
        _menuOpen = false;
    }

    // A mouse button going down outside the shown dock and its menu hides both at once, like
    // Escape and the Windows key (the hover grace would otherwise keep it up for a moment).
    private void HideOnOutsideClick(Native.POINT p, bool shown, PixelRect monitor)
    {
        var down = (TaskbarNative.GetAsyncKeyState(TaskbarNative.VK_LBUTTON) & 0x8000) != 0
            || (TaskbarNative.GetAsyncKeyState(TaskbarNative.VK_RBUTTON) & 0x8000) != 0
            || (TaskbarNative.GetAsyncKeyState(TaskbarNative.VK_MBUTTON) & 0x8000) != 0;
        var pressed = down && !_buttonWasDown;
        _buttonWasDown = down;
        if (pressed && shown) OnPressOutside(p, monitor);
    }

    private void OnPressOutside(Native.POINT p, PixelRect monitor)
    {
        if (_openMenu is { IsOpen: true } menu && IsOver(menu, p)) return;
        // The preview would be gone before the button is released, taking the click with it.
        if (_preview is { Showing: true } preview && IsOver(preview, p)) return;
        if (DockGeometry.IsOverShownDock(p.X, p.Y, CurrentRect(1), monitor)) return;
        HideNow();
    }

    // Geometric: an open ContextMenu holds mouse capture, so its IsMouseOver is true wherever the
    // cursor is.
    private static bool IsOver(FrameworkElement element, Native.POINT p)
    {
        if (PresentationSource.FromVisual(element) is null) return false;
        var topLeft = element.PointToScreen(new Point(0, 0));
        var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return p.X >= topLeft.X && p.X < bottomRight.X && p.Y >= topLeft.Y && p.Y < bottomRight.Y;
    }

    /// <summary>Windows key tapped: shown dock → hide it (and its menu); hidden → show it until the
    /// key is tapped again, Escape, a click outside it, or another window comes to the front.</summary>
    public void ToggleFromKey()
    {
        if (_hover.State == HoverState.Expanded)
        {
            HideNow();
            return;
        }
        _keyHold = true;
        _keyHoldForeground = Native.GetForegroundWindow();
    }

    /// <summary>Escape, or the key went to another monitor's dock.</summary>
    public void ReleaseKeyHold()
    {
        if (!_keyHold && _openMenu is null) return;
        HideNow();
    }

    private void HideNow()
    {
        _keyHold = false;
        _debugHold = false;
        CloseMenu();
        OverflowRow.Visibility = Visibility.Collapsed;
        if (_hover.State != HoverState.Expanded) return;
        _hover.ForceCollapse();
        Conceal();
    }

    // Outside clicks are handled by HideOnOutsideClick; another window coming to the front (an app
    // started from the dock, Alt+Tab) ends the key hold and the dock hides after the hover grace.
    private void UpdateKeyHold()
    {
        if (!_keyHold || _menuOpen) return;
        if (Native.GetForegroundWindow() != _keyHoldForeground) _keyHold = false;
    }

    private void OnClockClick(object sender, RoutedEventArgs e) => ShellHelper.ShowNotificationCenter();

    private void OnSearchClick(object sender, RoutedEventArgs e) => ShellKeys.OpenSearch();

    private void OnOverflowClick(object sender, RoutedEventArgs e) =>
        OverflowRow.Visibility = OverflowRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void UpdateClock()
    {
        var now = DateTime.Now;
        TimeText.Text = DockText.Time(now);
        DateText.Text = DockText.Date(now);
        _clockTimer.Interval = DockText.UntilNextMinute(now) + TimeSpan.FromMilliseconds(50);
        _clockTimer.Start();
    }

    private static MsNotifyIcon? TrayIconOf(object sender) => (sender as FrameworkElement)?.DataContext as MsNotifyIcon;

    // Forwarding follows RetroBar's NotifyIcon control (Controls/NotifyIcon.xaml.cs).
    private void OnTrayMouseEnter(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        if (TrayIconOf(sender) is not { } icon || sender is not FrameworkElement cell) return;
        var location = cell.PointToScreen(new Point(0, 0));
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // RetroBar passes width/height in Right/Bottom (Shell_NotifyIconGetRect consumes it that way).
        icon.Placement = new NativeMethods.Rect((int)location.X, (int)location.Y,
            (int)(cell.ActualWidth * scale), (int)(cell.ActualHeight * scale));
        icon.IconMouseEnter(MouseHelper.GetCursorPositionParam());
    }

    private void OnTrayMouseLeave(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        TrayIconOf(sender)?.IconMouseLeave(MouseHelper.GetCursorPositionParam());
    }

    private void OnTrayMouseMove(object sender, MouseEventArgs e)
    {
        e.Handled = true;
        TrayIconOf(sender)?.IconMouseMove(MouseHelper.GetCursorPositionParam());
    }

    private void OnTrayMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ChangedButton != MouseButton.Left)
            TrayIconOf(sender)?.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), DoubleClickTime);
    }

    private void OnTrayMouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (TrayIconOf(sender) is not { } icon) return;
        if (e.ChangedButton == MouseButton.Left)
            icon.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), DoubleClickTime);
        icon.IconMouseUp(e.ChangedButton, MouseHelper.GetCursorPositionParam(), DoubleClickTime);
    }

    private static int DoubleClickTime => (int)TaskbarNative.GetDoubleClickTime();
}
