using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.App.Shell;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Launcher;

/// <summary>
/// The floating launcher square: resting the cursor on it (or a click) opens <see cref="LauncherPanel"/>,
/// a drag moves it anywhere on any monitor, the mouse wheel resizes it. Opening and closing on hover
/// follow the edge strip: a cursor passing quickly does not open it, leaving closes it after a grace.
/// </summary>
public partial class LauncherWindow : Window
{
    private const double RoomFactor = 1.6;
    private const double NearScale = 1.25;
    private const double PressScale = 0.88;
    private const double SizeStep = 2;
    private const int DragThresholdPx = 4;
    // Same rest threshold and close grace as the edge strip (EdgeWindow).
    private const double RestSpeedDipPerMs = 0.75;
    // The square is small: a little margin around it still counts as resting on it.
    private const double HotPaddingDip = 4;
    private static readonly Duration HoverDuration = TimeSpan.FromMilliseconds(120);

    // Same tints as the edge strip's lit segment.
    private static readonly Color IdleColor = Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF);
    private static readonly Color NearColor = Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF);

    private readonly LauncherSettings _settings;
    private readonly Action _save;
    private readonly LauncherPanel _panel;
    private readonly DispatcherTimer _fullscreenTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly SolidColorBrush _fill = new(IdleColor);
    private readonly HoverController _hover = new(TimeSpan.Zero, TimeSpan.FromMilliseconds(400));
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Native.POINT? _lastCursor;
    private IdlePacer? _pace;
    private TimeSpan _lastTick;
    // After a drag the cursor still rests on the square; it must leave once before hover opens the menu.
    private bool _hoverSuppressed;
    private IntPtr _hwnd;
    private bool _fullscreenHidden;
    private bool _near;
    private bool _pressed;
    private bool _dragging;
    private Native.POINT _pressCursor;
    private Native.RECT _pressRect;

    internal LauncherWindow(LauncherSettings settings, Action save, AppHistory history)
    {
        InitializeComponent();
        _settings = settings;
        _save = save;
        _panel = new LauncherPanel(settings, history, save, IsOverSquare);
        _panel.Dismissed += () => _hover.ForceCollapse();
        _hoverTimer.Tick += (_, _) => OnHoverTick();
        _pace = new IdlePacer(_hoverTimer, TimeSpan.FromMilliseconds(100));
        Square.Background = _fill;
        ApplySize();

        Square.MouseEnter += (_, _) => SetNear(true);
        Square.MouseLeave += (_, _) =>
        {
            if (!_pressed) SetNear(false);
        };
        Square.MouseLeftButtonDown += OnDown;
        Square.MouseMove += OnMove;
        Square.MouseLeftButtonUp += OnUp;
        Square.LostMouseCapture += (_, _) => EndPress(click: false);
        Square.MouseWheel += OnWheel;
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(Place, DispatcherPriority.Background);
        _fullscreenTimer.Tick += (_, _) => UpdateFullscreen();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE,
            (IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        Place();
        // Moving onto a monitor with another scale resizes the window; center it again afterwards.
        Dispatcher.InvokeAsync(Place, DispatcherPriority.Background);
        _fullscreenTimer.Start();
        _hoverTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _fullscreenTimer.Stop();
        _hoverTimer.Stop();
        _panel.Close();
        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_MOUSEACTIVATE:
                handled = true;
                return (IntPtr)Native.MA_NOACTIVATE;
            case Native.WM_DISPLAYCHANGE:
                Dispatcher.InvokeAsync(Place);
                break;
            case Native.WM_SETTINGCHANGE when wParam == Native.SPI_SETWORKAREA:
                Dispatcher.InvokeAsync(Place);
                break;
        }
        return IntPtr.Zero;
    }

    // ---- Placement: the saved center, as fractions of the saved monitor's work area ----

    private void ApplySize()
    {
        var s = _settings.Size;
        Square.Width = s;
        Square.Height = s;
        Square.CornerRadius = new CornerRadius(Math.Max(2, s * 0.28));
        Width = Height = Math.Ceiling(s * RoomFactor);
    }

    // Only the square must stay on screen; the transparent room around it may hang over the edge.
    private void Place()
    {
        if (_pressed) return;
        FloatingPlacement.Place(_hwnd, _settings, scale =>
        {
            var half = (int)Math.Ceiling(_settings.Size * scale / 2);
            return (half, half);
        });
    }

    private void SaveCenter()
    {
        FloatingPlacement.SaveCenter(_hwnd, _settings, "launcher");
        _save();
        Place();
    }

    /// <summary>Screen rect of the square itself, in physical pixels.</summary>
    internal PixelRect SquareRect()
    {
        var tl = Square.PointToScreen(new Point(0, 0));
        var br = Square.PointToScreen(new Point(Square.ActualWidth, Square.ActualHeight));
        return new PixelRect((int)tl.X, (int)tl.Y, (int)br.X, (int)br.Y);
    }

    private bool IsOverSquare(Native.POINT p) => IsOverSquare(p, 0);

    private bool IsOverSquare(Native.POINT p, int padding)
    {
        if (!IsVisible || _hwnd == IntPtr.Zero) return false;
        var r = SquareRect();
        return p.X >= r.Left - padding && p.X < r.Right + padding && p.Y >= r.Top - padding && p.Y < r.Bottom + padding;
    }

    // ---- Hover: open when the cursor rests on the square, close when it has left square and menu ----

    private void OnHoverTick()
    {
        if (_fullscreenHidden || _hwnd == IntPtr.Zero)
        {
            _pace?.Report(false);
            return;
        }
        Native.GetCursorPos(out var p);
        var now = _clock.Elapsed;
        var moved = _lastCursor is { } last ? Math.Sqrt(Sq(p.X - last.X) + Sq(p.Y - last.Y)) : 0;
        var speed = PointerSpeed.PxPerMs(moved, now - _lastTick);
        _lastCursor = p;
        _lastTick = now;
        if (_pressed)
        {
            _pace?.Report(true);
            return;
        }

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var inside = IsOverSquare(p, (int)Math.Round(HotPaddingDip * scale)) || _panel.IsOverCards(p);
        if (_hoverSuppressed)
        {
            if (inside) inside = false;
            else _hoverSuppressed = false;
        }
        _pace?.Report(moved > 0 || inside || _hover.State == HoverState.Expanded || _panel.IsOpen);
        if (!_hover.Update(inside, speed, RestSpeedDipPerMs * scale, now)) return;
        if (_hover.State == HoverState.Expanded) _panel.Open(SquareRect());
        else _panel.HideMenu();
    }

    private static double Sq(double v) => v * v;

    // ---- Mouse: click opens the menu, drag moves, wheel resizes ----

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        Native.GetCursorPos(out _pressCursor);
        Native.GetWindowRect(_hwnd, out _pressRect);
        if (!Square.CaptureMouse()) return;
        _pressed = true;
        _dragging = false;
        AnimateScale(PressScale);
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressed) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndPress(click: false);
            return;
        }
        Native.GetCursorPos(out var c);
        var dx = c.X - _pressCursor.X;
        var dy = c.Y - _pressCursor.Y;
        if (!_dragging)
        {
            if (Math.Abs(dx) < DragThresholdPx && Math.Abs(dy) < DragThresholdPx) return;
            _dragging = true;
            _panel.HideMenu();
            AnimateScale(NearScale);
        }
        FloatingPlacement.MoveTo(_hwnd, _pressRect.Left + dx, _pressRect.Top + dy);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        e.Handled = true;
        EndPress(click: !_dragging);
    }

    // Also reached from LostMouseCapture, which ReleaseMouseCapture below raises: _pressed is
    // cleared first so that second call does nothing.
    private void EndPress(bool click)
    {
        if (!_pressed) return;
        var dragged = _dragging;
        _pressed = false;
        _dragging = false;
        Square.ReleaseMouseCapture();
        SetNear(Square.IsMouseOver, force: true);
        if (dragged)
        {
            _hover.ForceCollapse();
            _hoverSuppressed = true;
            SaveCenter();
        }
        else if (click) _panel.Open(SquareRect());
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        var size = Math.Clamp(_settings.Size + Math.Sign(e.Delta) * SizeStep,
            LauncherSettings.MinSize, LauncherSettings.MaxSize);
        if (size == _settings.Size) return;
        _settings.Size = size;
        ApplySize();
        // The window grows from its top-left corner; center it again once WPF has applied the size.
        Dispatcher.InvokeAsync(Place, DispatcherPriority.Background);
        _save();
    }

    // ---- Animations ----

    private void SetNear(bool near, bool force = false)
    {
        if (near == _near && !force) return;
        _near = near;
        AnimateScale(near ? NearScale : 1);
        _fill.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(near ? NearColor : IdleColor, HoverDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private void AnimateScale(double to)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        SquareScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, HoverDuration) { EasingFunction = ease });
        SquareScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(to, HoverDuration) { EasingFunction = ease });
    }

    // ---- Fullscreen: hidden like the edge strip while a fullscreen app runs on its monitor ----

    private void UpdateFullscreen()
    {
        if (_hwnd == IntPtr.Zero) return;
        // Agent checks without the pointer: open the menu on a category, or close it.
        foreach (var what in new[] { "tasks", "tasks-open", "music" })
        {
            if (!PCustom.App.Diagnostics.DebugFlags.Consume($"launcher-{what}")) continue;
            _panel.Open(SquareRect());
            _panel.DebugCategory(what);
        }
        if (PCustom.App.Diagnostics.DebugFlags.Consume("launcher-hide")) _panel.HideMenu();
        foreach (var (flag, q) in new[] { ("spo", "spo"), ("configuracion", "configuracion"), ("calc", "2+3*4"), ("notas", "notas"), ("km", "10 km a mi"), ("usd", "20 usd a eur"), ("bgn", "100 bgn a eur"), ("apagar", "apagar"), ("descargas", "descargas"), ("vacio", "") })
            if (PCustom.App.Diagnostics.DebugFlags.Consume($"search-{flag}")) PCustom.App.Search.SearchHost.Current?.Debug(q, false);
        if (PCustom.App.Diagnostics.DebugFlags.Consume("settings-reimport") && PCustom.Core.Settings.SettingsStore.Parse(System.IO.File.ReadAllText(PCustom.Core.Settings.SettingsStore.DefaultPath)) is { } again)
            ((App)Application.Current).ImportSettings(again);
        if (PCustom.App.Diagnostics.DebugFlags.Consume("search-snap")) PCustom.App.Search.SearchHost.Current?.Debug(null, true);
        if (PCustom.App.Diagnostics.DebugFlags.Consume("launcher-snap")) PCustom.App.Diagnostics.DebugSnap.Save((FrameworkElement)_panel.Content, "launcher");
        Native.SHQueryUserNotificationState(out var state);
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST), ref info);
        var m = info.rcMonitor;
        var hide = FullscreenPolicy.ShouldHide(ForegroundReader.Read(), new PixelRect(m.Left, m.Top, m.Right, m.Bottom), state);
        if (hide == _fullscreenHidden) return;
        _fullscreenHidden = hide;
        if (hide)
        {
            _hover.ForceCollapse();
            _panel.HideMenu();
            Hide();
        }
        else Show();
    }
}
