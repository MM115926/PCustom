using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.App.Modules;
using PCustom.App.Settings;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Shell;

public partial class EdgeWindow : Window
{
    // Not DwmAcrylic: DWM system backdrops render a flat fallback color for inactive windows, and
    // this window is never activated (WS_EX_NOACTIVATE), so it would never show the acrylic.
    internal const BackdropKind BackdropMode = BackdropKind.AccentAcrylic;

    private const double StripWidth = 6;
    private const double StripNearWidth = 10;
    // The neighbouring monitor shares the screen edge, so the cursor rarely rests on the 6 px
    // strip itself; this band (cursor math only, no window) is what counts as hovering it.
    private const double HotZoneInward = 20;
    private const double HotZonePadding = 65;
    // No dwell: a cursor that moved at most this much since the previous tick is resting and opens
    // the panel at once; a faster one is crossing onto the neighbouring monitor.
    private const double RestThreshold = 12;
    private const double StripHeight = 70;
    private const double PanelWidth = 300;
    private const int FullscreenCheckEveryTicks = 25;
    private const double SlideOffset = 28;
    private static readonly Duration SurfaceOpenDuration = TimeSpan.FromMilliseconds(200);
    private static readonly Duration ContentInDuration = TimeSpan.FromMilliseconds(140);
    private static readonly Duration ContentOutDuration = TimeSpan.FromMilliseconds(90);
    private static readonly Duration SurfaceCloseDuration = TimeSpan.FromMilliseconds(150);

    private static readonly Brush IdleBrush = Frozen(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
    private static readonly Brush NearBrush = Frozen(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));
    private static readonly Brush PendingBrush = Frozen(Color.FromRgb(0x25, 0xD3, 0x66));

    private readonly ModuleHost _host;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly HoverController _hover = new(TimeSpan.Zero, TimeSpan.FromMilliseconds(400));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private IntPtr _hwnd;
    private int _ticks;
    private bool _fullscreenHidden;
    private bool _settingsOpen;
    private bool _near;
    private Native.POINT? _lastCursor;
    // Collapsed window rect, kept while the panel is shown so the hot zone still counts as hovering.
    private PixelRect _stripRect;
    private readonly TranslateTransform _slide = new();
    // True while the close animation runs: hover is already Collapsed but the window is still
    // shrinking toward the strip.
    private bool _closing;
    // Surface animation. The accent acrylic covers the whole window, so the window itself grows out
    // of the screen edge; WPF animations cannot drive the HWND size, so it is stepped per frame.
    private bool _surfaceAnimating;
    private double _surfaceFrom;
    private double _surfaceTo;
    private TimeSpan _surfaceStart;
    private TimeSpan _surfaceDuration;
    private IEasingFunction _surfaceEase = new CubicEase();
    private Action? _surfaceDone;
    private double _surfaceWidth = StripWidth;

    public EdgeWindow(ModuleHost host, SettingsStore store, AppSettings settings)
    {
        InitializeComponent();
        PanelRoot.RenderTransform = _slide;
        _host = host;
        _store = store;
        _settings = settings;

        _host.Signals.PendingChanged += (_, _) => UpdateStrip();
        _host.Signals.Pulse += (_, _) => Blink();
        _timer.Tick += OnTick;
        SizeChanged += (_, _) => { if (_hover.State == HoverState.Expanded) ClampTop(); };
        DpiChanged += (_, _) => Relayout();
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.WorkArea)) Relayout();
        };

        RebuildModules();
        LayoutCollapsed();
        UpdateStrip();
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
        Backdrop.Apply(_hwnd, BackdropMode);
        Backdrop.SetCorners(_hwnd, Backdrop.CornerRoundSmall);
        _timer.Start();
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_MOUSEACTIVATE)
        {
            handled = true;
            return (IntPtr)Native.MA_NOACTIVATE;
        }
        return IntPtr.Zero;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (++_ticks % FullscreenCheckEveryTicks == 0) UpdateFullscreen();
        if (_fullscreenHidden) return;

        Native.GetCursorPos(out var p);
        Native.GetWindowRect(_hwnd, out var r);
        var dpi = VisualTreeHelper.GetDpi(this);
        var moved = _lastCursor is { } last ? Math.Sqrt(Square(p.X - last.X) + Square(p.Y - last.Y)) : 0;
        _lastCursor = p;
        var window = new PixelRect(r.Left, r.Top, r.Right, r.Bottom);
        var panelShown = _hover.State == HoverState.Expanded || _closing;
        if (!panelShown) _stripRect = window;
        var inside = EdgeHitTest.IsHovering(p.X, p.Y, window, _stripRect, panelShown, _settings.Edge,
            (int)Math.Round(HotZoneInward * dpi.DpiScaleX),
            (int)Math.Round(HotZonePadding * dpi.DpiScaleY));
        if (!panelShown) SetNear(inside);
        if (!_hover.Update(inside, moved, RestThreshold * dpi.DpiScaleX, _clock.Elapsed)) return;
        if (_hover.State == HoverState.Expanded) Expand();
        else Collapse();
    }

    private static double Square(double v) => v * v;

    private void UpdateFullscreen()
    {
        Native.SHQueryUserNotificationState(out var state);
        var foreground = ReadForeground();
        var monitor = MonitorBounds();
        var fullscreen = FullscreenPolicy.ShouldHide(foreground, monitor, state);
        if (fullscreen == _fullscreenHidden) return;
        _fullscreenHidden = fullscreen;
        // Class names only, never titles: titles can carry message or document contents.
        Log.Info($"fullscreen {(fullscreen ? "hide" : "show")}: shellState={state} monitor={Fmt(monitor)} " +
            (foreground is { } f
                ? $"fg class={f.ClassName} own={f.IsOwnWindow} visible={f.IsVisible} minimized={f.IsMinimized} bounds={Fmt(f.Bounds)}"
                : "fg none"));
        if (fullscreen)
        {
            _hover.ForceCollapse();
            FinishCollapse();
            Hide();
        }
        else
        {
            Show();
        }
    }

    private static ForegroundInfo? ReadForeground()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;
        var cls = new StringBuilder(256);
        Native.GetClassName(fg, cls, cls.Capacity);
        Native.GetWindowThreadProcessId(fg, out var pid);
        // Extended frame bounds exclude the invisible resize borders that GetWindowRect includes.
        if (Native.DwmGetWindowAttribute(fg, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var r,
                Marshal.SizeOf<Native.RECT>()) != 0)
        {
            Native.GetWindowRect(fg, out r);
        }
        return new ForegroundInfo(cls.ToString(), pid == Environment.ProcessId, Native.IsWindowVisible(fg),
            Native.IsIconic(fg), new PixelRect(r.Left, r.Top, r.Right, r.Bottom));
    }

    private PixelRect MonitorBounds()
    {
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST), ref info);
        var m = info.rcMonitor;
        return new PixelRect(m.Left, m.Top, m.Right, m.Bottom);
    }

    private static string Fmt(PixelRect r) => $"{r.Left},{r.Top}-{r.Right},{r.Bottom}";

    private void Expand()
    {
        _near = false;
        // WPF presents no new content while the window is resized every frame, so the surface grows
        // first and the content fades in once it has settled (and fades out before it shrinks).
        var contentDelay = _surfaceWidth >= PanelWidth ? TimeSpan.Zero : SurfaceOpenDuration.TimeSpan;
        if (_closing)
        {
            // Re-entered while closing: grow back from the current width.
            _closing = false;
        }
        else
        {
            Strip.Visibility = Visibility.Collapsed;
            StopPanelAnimations(ClosedOffset, 0);
            PanelRoot.Width = PanelWidth;
            PanelRoot.HorizontalAlignment = _settings.Edge == EdgeSide.Right
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left;
            PanelRoot.Visibility = Visibility.Visible;
            // Final height and top first, at the strip's width; then only the width animates.
            var wa = SystemParameters.WorkArea;
            MaxHeight = wa.Height * 0.7;
            SizeToContent = SizeToContent.Height;
            UpdateLayout();
            ClampTop();
            Native.GetWindowRect(_hwnd, out var r);
            _surfaceWidth = (r.Right - r.Left) / VisualTreeHelper.GetDpi(this).DpiScaleX;
            Backdrop.SetCorners(_hwnd, Backdrop.CornerRound);
        }
        AnimateSurface(PanelWidth, SurfaceOpenDuration, EasingMode.EaseOut, TimeSpan.Zero, onCompleted: LayoutExpanded);
        AnimatePanel(0, 1, ContentInDuration, EasingMode.EaseOut, contentDelay);
    }

    private void Collapse()
    {
        if (_closing) return;
        _closing = true;
        AnimatePanel(ClosedOffset, 0, ContentOutDuration, EasingMode.EaseIn, TimeSpan.Zero);
        AnimateSurface(StripWidth, SurfaceCloseDuration, EasingMode.EaseIn, ContentOutDuration.TimeSpan,
            onCompleted: FinishCollapse);
    }

    private void FinishCollapse()
    {
        _closing = false;
        StopSurfaceAnimation();
        StopPanelAnimations(ClosedOffset, 0);
        PanelRoot.Visibility = Visibility.Collapsed;
        Strip.Visibility = Visibility.Visible;
        if (_settingsOpen) ToggleSettings();
        LayoutCollapsed();
        _surfaceWidth = StripWidth;
        if (_hwnd != IntPtr.Zero) Backdrop.SetCorners(_hwnd, Backdrop.CornerRoundSmall);
    }

    private double ClosedOffset => _settings.Edge == EdgeSide.Right ? SlideOffset : -SlideOffset;

    // Starts from the current animated values, so reversing mid-animation does not jump.
    private void AnimatePanel(double x, double opacity, Duration duration, EasingMode mode, TimeSpan delay)
    {
        var ease = new CubicEase { EasingMode = mode };
        _slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(x, duration) { EasingFunction = ease, BeginTime = delay });
        PanelRoot.BeginAnimation(OpacityProperty,
            new DoubleAnimation(opacity, duration) { EasingFunction = ease, BeginTime = delay });
    }

    private void StopPanelAnimations(double x, double opacity)
    {
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        PanelRoot.BeginAnimation(OpacityProperty, null);
        _slide.X = x;
        PanelRoot.Opacity = opacity;
    }

    // Animates the window width (DIP) from its current value after a delay. A newer call replaces
    // the pending one, including its completion.
    private void AnimateSurface(double toWidth, Duration duration, EasingMode mode, TimeSpan delay,
        Action onCompleted)
    {
        _surfaceFrom = _surfaceWidth;
        _surfaceTo = toWidth;
        _surfaceStart = _clock.Elapsed + delay;
        _surfaceDuration = duration.TimeSpan;
        _surfaceEase = new CubicEase { EasingMode = mode };
        _surfaceDone = onCompleted;
        if (_surfaceAnimating) return;
        _surfaceAnimating = true;
        CompositionTarget.Rendering += OnSurfaceFrame;
    }

    private void StopSurfaceAnimation()
    {
        _surfaceDone = null;
        if (!_surfaceAnimating) return;
        _surfaceAnimating = false;
        CompositionTarget.Rendering -= OnSurfaceFrame;
    }

    private void OnSurfaceFrame(object? sender, EventArgs e)
    {
        var t = Math.Clamp((_clock.Elapsed - _surfaceStart) / _surfaceDuration, 0, 1);
        SetSurfaceWidth(_surfaceFrom + (_surfaceTo - _surfaceFrom) * _surfaceEase.Ease(t));
        if (t < 1) return;
        var done = _surfaceDone;
        StopSurfaceAnimation();
        done?.Invoke();
    }

    // One SetWindowPos moving the inner edge only, so the window never extends past the screen edge
    // onto a neighbouring monitor (separate Left and Width sets would, for a frame).
    private void SetSurfaceWidth(double width)
    {
        _surfaceWidth = width;
        Native.GetWindowRect(_hwnd, out var r);
        var px = Math.Max(1, (int)Math.Round(width * VisualTreeHelper.GetDpi(this).DpiScaleX));
        if (px == r.Right - r.Left) return;
        var x = _settings.Edge == EdgeSide.Right ? r.Right - px : r.Left;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, r.Top, px, r.Bottom - r.Top,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    private void Relayout()
    {
        if (_closing) FinishCollapse();
        else if (_hover.State == HoverState.Expanded) LayoutExpanded();
        else LayoutCollapsed();
    }

    private static double AnchorTop(Rect workArea) => workArea.Top + workArea.Height * 0.3;

    private void LayoutCollapsed()
    {
        var wa = SystemParameters.WorkArea;
        SizeToContent = SizeToContent.Manual;
        var width = _near ? StripNearWidth : StripWidth;
        Height = StripHeight;
        PlaceHorizontally(wa, width);
        Top = AnchorTop(wa);
    }

    private void LayoutExpanded()
    {
        var wa = SystemParameters.WorkArea;
        MaxHeight = wa.Height * 0.7;
        PlaceHorizontally(wa, PanelWidth);
        SizeToContent = SizeToContent.Height;
        ClampTop();
    }

    // Left and Width are applied as two separate moves; order them so the window never extends
    // past the work area (with a monitor beside it, a spill shows on that monitor for a frame).
    private void PlaceHorizontally(Rect wa, double width)
    {
        var left = _settings.Edge == EdgeSide.Right ? wa.Right - width : wa.Left;
        if (width > Width)
        {
            Left = left;
            Width = width;
        }
        else
        {
            Width = width;
            Left = left;
        }
    }

    private void SetNear(bool near)
    {
        if (near == _near) return;
        _near = near;
        LayoutCollapsed();
        UpdateStrip();
    }

    private void ClampTop()
    {
        var wa = SystemParameters.WorkArea;
        var top = AnchorTop(wa) - 20;
        if (top + ActualHeight > wa.Bottom) top = wa.Bottom - ActualHeight;
        Top = Math.Max(wa.Top, top);
    }

    private void UpdateStrip() =>
        Strip.Background = _host.Signals.HasPending ? PendingBrush : _near ? NearBrush : IdleBrush;

    private void Blink()
    {
        UpdateStrip();
        Strip.BeginAnimation(OpacityProperty,
            new DoubleAnimation(1, 0.15, TimeSpan.FromMilliseconds(220)) { AutoReverse = true });
    }

    private void RebuildModules()
    {
        ModuleStack.Children.Clear();
        var views = _host.Apply(_settings);
        for (var i = 0; i < views.Count; i++)
        {
            if (views[i].Parent is Panel old) old.Children.Remove(views[i]);
            if (i > 0)
            {
                ModuleStack.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 8, 0, 8),
                    Background = (Brush)FindResource("Divider"),
                });
            }
            ModuleStack.Children.Add(views[i]);
        }
        UpdateStrip();
    }

    private void OnGearClick(object sender, RoutedEventArgs e) => ToggleSettings();

    private void ToggleSettings()
    {
        _settingsOpen = !_settingsOpen;
        Scroller.Content = _settingsOpen
            ? new SettingsView(_settings, _host.Modules, OnSettingsChanged)
            : ModuleStack;
        GearButton.Content = _settingsOpen ? "\uE711" : "\uE713";
    }

    private void OnSettingsChanged()
    {
        _store.Save(_settings);
        RebuildModules();
        _ = StartupRegistration.ApplyAsync(_settings.LaunchAtStartup);
        Relayout();
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
