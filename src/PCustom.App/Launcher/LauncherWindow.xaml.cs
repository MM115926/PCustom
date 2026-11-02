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
/// The floating launcher square: a click opens <see cref="LauncherPanel"/>, a drag moves it
/// anywhere on any monitor, the mouse wheel resizes it. Hover and press animate like the edge strip.
/// </summary>
public partial class LauncherWindow : Window
{
    private const double RoomFactor = 1.6;
    private const double NearScale = 1.25;
    private const double PressScale = 0.88;
    private const double SizeStep = 2;
    private const int DragThresholdPx = 4;
    private const uint SwpNoSize = 0x0001;
    private static readonly Duration HoverDuration = TimeSpan.FromMilliseconds(120);

    // Same tints as the edge strip's lit segment.
    private static readonly Color IdleColor = Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF);
    private static readonly Color NearColor = Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF);

    private readonly LauncherSettings _settings;
    private readonly Action _save;
    private readonly LauncherPanel _panel;
    private readonly DispatcherTimer _fullscreenTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly SolidColorBrush _fill = new(IdleColor);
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
    }

    protected override void OnClosed(EventArgs e)
    {
        _fullscreenTimer.Stop();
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

    private void Place()
    {
        if (_hwnd == IntPtr.Zero || _pressed) return;
        var monitors = Monitors.Enumerate();
        if (monitors.Count == 0) return;
        var m = EdgePlacement.ResolveMonitor(_settings.Monitor, monitors);
        var wa = m.WorkArea;
        Native.GetWindowRect(_hwnd, out var r);
        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        // Only the square must stay on screen; the transparent room around it may hang over the edge.
        var half = (int)Math.Ceiling(_settings.Size * m.Scale / 2);
        var cx = Math.Clamp(wa.Left + (int)Math.Round(_settings.X * (wa.Right - wa.Left)), wa.Left + half, wa.Right - half);
        var cy = Math.Clamp(wa.Top + (int)Math.Round(_settings.Y * (wa.Bottom - wa.Top)), wa.Top + half, wa.Bottom - half);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, cx - w / 2, cy - h / 2, 0, 0,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | SwpNoSize);
    }

    private void SaveCenter()
    {
        Native.GetWindowRect(_hwnd, out var r);
        var center = new PixelPoint((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        var monitors = Monitors.Enumerate();
        if (monitors.Count == 0) return;
        var m = monitors.FirstOrDefault(a => Contains(a.WorkArea, center))
            ?? EdgePlacement.ResolveMonitor(null, monitors);
        var wa = m.WorkArea;
        _settings.Monitor = m.DeviceName;
        _settings.X = Math.Clamp((center.X - wa.Left) / (double)Math.Max(1, wa.Right - wa.Left), 0, 1);
        _settings.Y = Math.Clamp((center.Y - wa.Top) / (double)Math.Max(1, wa.Bottom - wa.Top), 0, 1);
        Log.Info(FormattableString.Invariant($"launcher placed on {m.DeviceName} x={_settings.X:F3} y={_settings.Y:F3}"));
        _save();
        Place();
    }

    private static bool Contains(PixelRect r, PixelPoint p) =>
        p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    /// <summary>Screen rect of the square itself, in physical pixels.</summary>
    internal PixelRect SquareRect()
    {
        var tl = Square.PointToScreen(new Point(0, 0));
        var br = Square.PointToScreen(new Point(Square.ActualWidth, Square.ActualHeight));
        return new PixelRect((int)tl.X, (int)tl.Y, (int)br.X, (int)br.Y);
    }

    private bool IsOverSquare(Native.POINT p)
    {
        if (!IsVisible || _hwnd == IntPtr.Zero) return false;
        var r = SquareRect();
        return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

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
        Native.SetWindowPos(_hwnd, IntPtr.Zero, _pressRect.Left + dx, _pressRect.Top + dy, 0, 0,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | SwpNoSize);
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
        if (dragged) SaveCenter();
        else if (click) _panel.Toggle(SquareRect());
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
        Native.SHQueryUserNotificationState(out var state);
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST), ref info);
        var m = info.rcMonitor;
        var hide = FullscreenPolicy.ShouldHide(ForegroundReader.Read(), new PixelRect(m.Left, m.Top, m.Right, m.Bottom), state);
        if (hide == _fullscreenHidden) return;
        _fullscreenHidden = hide;
        if (hide)
        {
            _panel.HideMenu();
            Hide();
        }
        else Show();
    }
}
