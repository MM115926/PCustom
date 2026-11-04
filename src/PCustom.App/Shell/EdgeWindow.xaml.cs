using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
using Windows.UI.ViewManagement;

namespace PCustom.App.Shell;

public partial class EdgeWindow : Window
{
    // Not DwmAcrylic: DWM system backdrops render a flat fallback color for inactive windows, and
    // this window is never activated (WS_EX_NOACTIVATE), so it would never show the acrylic.
    internal const BackdropKind BackdropMode = BackdropKind.AccentAcrylic;

    private const double StripThickness = 6;
    private const double StripNearThickness = 10;
    private const double StripLength = 70;
    private const double SegmentThickness = 3;
    private const double SegmentNearThickness = 4;
    // Move mode: a bigger handle, easier to grab than the strip.
    private const double HandleThickness = 12;
    private const double HandleLength = 90;
    private const int DragThresholdPx = 4;
    // The neighbouring monitor shares the screen edge, so the cursor rarely rests on the 6 px
    // strip itself; this band (cursor math only, no window) is what counts as hovering it.
    private const double HotZoneInward = 20;
    private const double HotZonePadding = 65;
    // No dwell: a cursor slower than this (DIP per ms, i.e. 12 DIP per 16 ms) is resting and opens
    // the panel at once; a faster one is crossing onto the neighbouring monitor.
    private const double RestSpeedDipPerMs = 0.75;
    private const int ActiveIntervalMs = 16;
    private const int HiddenIntervalMs = 400;
    private const double PanelWidth = 300;
    private const double PanelMaxHeightFraction = 0.7;
    private const int FullscreenCheckEveryTicks = 25;
    private const double SlideOffset = 28;
    private const string HandleTip = "Arrastra para mover · clic para fijar";
    private static readonly Duration SurfaceOpenDuration = TimeSpan.FromMilliseconds(200);
    private static readonly Duration ContentInDuration = TimeSpan.FromMilliseconds(140);
    private static readonly Duration ContentOutDuration = TimeSpan.FromMilliseconds(90);
    private static readonly Duration SurfaceCloseDuration = TimeSpan.FromMilliseconds(150);

    private static readonly Brush IdleBrush = Frozen(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
    private static readonly Brush NearBrush = Frozen(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));
    // Same tint as PanelRoot's background in EdgeWindow.xaml.
    private static readonly Brush SurfaceBrush = Frozen(Color.FromArgb(0x66, 0x20, 0x20, 0x24));
    // With several modules pending, the lit segment cycles through their colors.
    private static readonly TimeSpan PendingHold = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan PendingFade = TimeSpan.FromMilliseconds(600);
    private readonly Brush _handleBrush = SystemAccentBrush();

    private readonly ModuleHost _host;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly HoverController _hover = new(TimeSpan.Zero, TimeSpan.FromMilliseconds(400));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(ActiveIntervalMs) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DragGesture _drag = new(DragThresholdPx);
    private IntPtr _hwnd;
    private int _ticks;
    private bool _fullscreenHidden;
    private bool _settingsOpen;
    private bool _near;
    private Native.POINT? _lastCursor;
    private TimeSpan _lastTick;
    // Handle rect when the press began; a cancelled drag puts the handle back here.
    private PixelRect _dragStartRect;
    // Collapsed window rect, kept while the panel is shown so the hot zone still counts as hovering.
    private PixelRect _stripRect;
    private readonly TranslateTransform _slide = new();
    // True while the close animation runs: hover is already Collapsed but the window is still
    // shrinking toward the strip.
    private bool _closing;
    // Placement works in physical pixels on one monitor; WPF's Left/Top/Width/Height are not used,
    // since they are DIPs of whatever monitor the window currently sits on.
    // Pending colors the current segment brush was built for; rebuilt only when they change, so the
    // cycle is not restarted by every strip update.
    private string? _pendingKey;
    private Brush? _pendingBrush;
    private IReadOnlyList<MonitorArea> _monitors = Array.Empty<MonitorArea>();
    private MonitorArea _monitor = null!;
    // Last rect the window was placed at; reasserted when a DPI change makes WPF resize the window.
    private PixelRect _target;
    // Final rect of the expanded panel while it is shown or animating.
    private PixelRect _panelRect;
    private bool _moveMode;
    // After locking the handle the cursor is still on it; the panel must not pop open until the
    // cursor has left the hot zone once.
    private bool _hoverSuppressed;
    // True once the panel is fully open. Content that grows or shrinks then re-sizes it; while it
    // opens, placing the window lays it out synchronously, and that must not cut the animation short.
    private bool _panelSettled;
    // Surface animation. The accent acrylic covers the whole window, so the window itself grows out
    // of the screen edge; WPF animations cannot drive the HWND size, so it is stepped per frame. The
    // animated value is the window depth from the edge, in physical pixels.
    private bool _surfaceAnimating;
    private int _surfaceFrom;
    private int _surfaceTo;
    private TimeSpan _surfaceStart;
    private TimeSpan _surfaceDuration;
    private IEasingFunction _surfaceEase = new CubicEase();
    private Action? _surfaceDone;
    private int _surfaceDepth;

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
        Scroller.ScrollChanged += (_, e) =>
        {
            if (e.ExtentHeightChange != 0 && _panelSettled) LayoutExpanded();
            UpdateGearMargin();
        };
        // WPF has already applied the rect WndProc handed it; this settles the final layout once the
        // new DPI is in effect (it also covers a scale change of the monitor the window is on).
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(AfterDpiChange, DispatcherPriority.Background);
        Strip.MouseLeftButtonDown += OnHandleDown;
        Strip.MouseMove += OnHandleMove;
        Strip.MouseLeftButtonUp += OnHandleUp;
        Strip.LostMouseCapture += OnHandleCaptureLost;

        RefreshMonitors();
        RebuildModules();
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
        LayoutCollapsed();
        Loaded += (_, _) => Relayout();
        _timer.Start();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_MOUSEACTIVATE:
                handled = true;
                return (IntPtr)Native.MA_NOACTIVATE;
            case Native.WM_DPICHANGED:
                // Windows suggests the old rect scaled by the DPI ratio, which is not where the strip
                // goes. Not handled: WPF still rescales its content and applies this rect instead.
                Marshal.StructureToPtr(new Native.RECT
                {
                    Left = _target.Left, Top = _target.Top, Right = _target.Right, Bottom = _target.Bottom,
                }, lParam, false);
                break;
            case Native.WM_DISPLAYCHANGE:
                Dispatcher.InvokeAsync(Relayout);
                break;
            case Native.WM_SETTINGCHANGE when wParam == Native.SPI_SETWORKAREA:
                Dispatcher.InvokeAsync(Relayout);
                break;
        }
        return IntPtr.Zero;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        // While hidden the timer is slow, so every tick checks whether fullscreen ended.
        if (_fullscreenHidden || ++_ticks % FullscreenCheckEveryTicks == 0) UpdateFullscreen();
        if (_fullscreenHidden || _moveMode) return;

        Native.GetCursorPos(out var p);
        Native.GetWindowRect(_hwnd, out var r);
        var scale = _monitor.Scale;
        var now = _clock.Elapsed;
        var moved = _lastCursor is { } last ? Math.Sqrt(Square(p.X - last.X) + Square(p.Y - last.Y)) : 0;
        var speed = PointerSpeed.PxPerMs(moved, now - _lastTick);
        _lastCursor = p;
        _lastTick = now;
        var window = new PixelRect(r.Left, r.Top, r.Right, r.Bottom);
        var panelShown = _hover.State == HoverState.Expanded || _closing;
        if (!panelShown) _stripRect = window;
        var inside = EdgeHitTest.IsHovering(p.X, p.Y, window, _stripRect, panelShown, Edge,
            (int)Math.Round(HotZoneInward * scale),
            (int)Math.Round(HotZonePadding * scale));
        if (_hoverSuppressed)
        {
            if (inside) inside = false;
            else _hoverSuppressed = false;
        }
        if (!panelShown) SetNear(inside);
        var changed = _settings.AlwaysOpen
            ? _hover.Update(true, now)
            : _hover.Update(inside, speed, RestSpeedDipPerMs * scale, now);
        if (!changed) return;
        if (_hover.State == HoverState.Expanded) Expand();
        else Collapse();
    }

    private static double Square(double v) => v * v;

    private void UpdateFullscreen()
    {
        Native.SHQueryUserNotificationState(out var state);
        var foreground = ForegroundReader.Read();
        var monitor = MonitorBounds();
        var fullscreen = FullscreenPolicy.ShouldHide(foreground, monitor, state);
        if (fullscreen == _fullscreenHidden) return;
        _fullscreenHidden = fullscreen;
        Log.Info($"fullscreen {(fullscreen ? "hide" : "show")}: shellState={state} monitor={Fmt(monitor)} " +
            ForegroundReader.Describe(foreground));
        if (fullscreen)
        {
            _hover.ForceCollapse();
            FinishCollapse();
            Hide();
            _timer.Interval = TimeSpan.FromMilliseconds(HiddenIntervalMs);
        }
        else
        {
            _timer.Interval = TimeSpan.FromMilliseconds(ActiveIntervalMs);
            Show();
        }
    }

    private PixelRect MonitorBounds()
    {
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST), ref info);
        var m = info.rcMonitor;
        return new PixelRect(m.Left, m.Top, m.Right, m.Bottom);
    }

    private static string Fmt(PixelRect r) => $"{r.Left},{r.Top}-{r.Right},{r.Bottom}";

    // The dock owns every monitor's bottom edge while it is enabled; the saved edge is kept.
    private EdgeSide Edge => DockCoexistence.WidgetEdge(_settings.Edge, onPrimary: true, _settings.Dock.Enabled);

    private bool AlongVertical => Edge is EdgeSide.Left or EdgeSide.Right;

    private void Expand()
    {
        _near = false;
        _panelSettled = false;
        if (_closing)
        {
            // Re-entered while closing: grow back from the current depth.
            _closing = false;
        }
        else
        {
            Strip.Visibility = Visibility.Collapsed;
            StopPanelAnimations(ClosedOffset, 0);
            AlignPanel();
            PanelRoot.Visibility = Visibility.Visible;
            // Final extent along the edge first, at the strip's depth; then only the depth animates.
            _panelRect = MeasurePanel();
            Native.GetWindowRect(_hwnd, out var r);
            SetSurfaceDepth(AlongVertical ? r.Right - r.Left : r.Bottom - r.Top);
            Backdrop.SetCorners(_hwnd, Backdrop.CornerRound);
        }
        // WPF presents no new content while the window is resized every frame, so the surface grows
        // first and the content fades in once it has settled (and fades out before it shrinks).
        var full = PanelDepth(_panelRect);
        var contentDelay = _surfaceDepth >= full ? TimeSpan.Zero : SurfaceOpenDuration.TimeSpan;
        AnimateSurface(full, SurfaceOpenDuration, EasingMode.EaseOut, TimeSpan.Zero, onCompleted: LayoutExpanded);
        AnimatePanel(0, 1, ContentInDuration, EasingMode.EaseOut, contentDelay);
    }

    private void Collapse()
    {
        if (_closing) return;
        _closing = true;
        _panelSettled = false;
        AnimatePanel(ClosedOffset, 0, ContentOutDuration, EasingMode.EaseIn, TimeSpan.Zero);
        AnimateSurface(ToPx(StripThickness), SurfaceCloseDuration, EasingMode.EaseIn, ContentOutDuration.TimeSpan,
            onCompleted: FinishCollapse);
    }

    private void FinishCollapse()
    {
        _closing = false;
        _panelSettled = false;
        StopSurfaceAnimation();
        StopPanelAnimations(ClosedOffset, 0);
        PanelRoot.Visibility = Visibility.Collapsed;
        Strip.Visibility = Visibility.Visible;
        if (_settingsOpen) ToggleSettings();
        LayoutCollapsed();
        if (_hwnd != IntPtr.Zero) Backdrop.SetCorners(_hwnd, Backdrop.CornerRoundSmall);
    }

    // The content slides in from the active edge.
    private double ClosedOffset => Edge is EdgeSide.Right or EdgeSide.Bottom ? SlideOffset : -SlideOffset;

    private DependencyProperty SlideProperty => AlongVertical ? TranslateTransform.XProperty : TranslateTransform.YProperty;

    // Starts from the current animated values, so reversing mid-animation does not jump.
    private void AnimatePanel(double offset, double opacity, Duration duration, EasingMode mode, TimeSpan delay)
    {
        var ease = new CubicEase { EasingMode = mode };
        _slide.BeginAnimation(SlideProperty,
            new DoubleAnimation(offset, duration) { EasingFunction = ease, BeginTime = delay });
        PanelRoot.BeginAnimation(OpacityProperty,
            new DoubleAnimation(opacity, duration) { EasingFunction = ease, BeginTime = delay });
    }

    private void StopPanelAnimations(double offset, double opacity)
    {
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        _slide.BeginAnimation(TranslateTransform.YProperty, null);
        _slide.X = AlongVertical ? offset : 0;
        _slide.Y = AlongVertical ? 0 : offset;
        PanelRoot.Opacity = opacity;
    }

    // Animates the window depth (physical px) from its current value after a delay. A newer call
    // replaces the pending one, including its completion.
    private void AnimateSurface(int toDepth, Duration duration, EasingMode mode, TimeSpan delay, Action onCompleted)
    {
        _surfaceFrom = _surfaceDepth;
        _surfaceTo = toDepth;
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
        SetSurfaceDepth((int)Math.Round(_surfaceFrom + (_surfaceTo - _surfaceFrom) * _surfaceEase.Ease(t)));
        if (t < 1) return;
        var done = _surfaceDone;
        StopSurfaceAnimation();
        done?.Invoke();
    }

    // The part of the panel rect that is `depth` px deep from the screen edge, applied in one
    // SetWindowPos: the window only ever covers part of the final panel, so it never extends past
    // the work area onto a neighbouring monitor.
    private void SetSurfaceDepth(int depth)
    {
        var p = _panelRect;
        depth = Math.Clamp(depth, 1, Math.Max(1, PanelDepth(p)));
        _surfaceDepth = depth;
        Place(Edge switch
        {
            EdgeSide.Left => p with { Right = p.Left + depth },
            EdgeSide.Top => p with { Bottom = p.Top + depth },
            EdgeSide.Bottom => p with { Top = p.Bottom - depth },
            _ => p with { Left = p.Right - depth },
        });
    }

    private int PanelDepth(PixelRect p) => AlongVertical ? p.Right - p.Left : p.Bottom - p.Top;

    private int ToPx(double dip) => Math.Max(1, (int)Math.Round(dip * _monitor.Scale));

    // The panel keeps its final size while the window grows, anchored to the screen edge, so the
    // growing window uncovers it from the edge inward.
    private void AlignPanel()
    {
        PanelRoot.Width = PanelWidth;
        PanelRoot.HorizontalAlignment = Edge switch
        {
            EdgeSide.Right => HorizontalAlignment.Right,
            EdgeSide.Left => HorizontalAlignment.Left,
            _ => HorizontalAlignment.Center,
        };
        PanelRoot.VerticalAlignment = Edge == EdgeSide.Bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
    }

    // Content height in DIP, capped at a share of the work-area height; the rest scrolls.
    private PixelRect MeasurePanel()
    {
        var wa = _monitor.WorkArea;
        var cap = (wa.Bottom - wa.Top) / _monitor.Scale * PanelMaxHeightFraction;
        PanelRoot.Height = double.NaN;
        PanelRoot.Measure(new Size(PanelWidth, double.PositiveInfinity));
        var height = Math.Min(Math.Ceiling(PanelRoot.DesiredSize.Height), cap);
        PanelRoot.Height = height;
        return EdgePlacement.PanelRect(_monitor, Edge, _settings.Offset, PanelWidth, height);
    }

    private void Relayout()
    {
        if (_drag.IsActive) return;
        RefreshMonitors();
        _stripRect = EdgePlacement.StripRect(_monitor, Edge, _settings.Offset, StripThickness, StripLength);
        if (_closing) FinishCollapse();
        else if (_hover.State == HoverState.Expanded)
        {
            // Mid-open, the completion lays it out with fresh measurements.
            if (!_surfaceAnimating) LayoutExpanded();
        }
        else LayoutCollapsed();
    }

    private void AfterDpiChange()
    {
        if (_drag.IsActive || _surfaceAnimating) Place(_target, force: true);
        else Relayout();
    }

    private void RefreshMonitors()
    {
        var monitors = Monitors.Enumerate();
        if (monitors.Count > 0) _monitors = monitors;
        else if (_monitors.Count == 0)
        {
            Log.Info("no monitors enumerated; using the primary work area");
            var wa = SystemParameters.WorkArea;
            _monitors = new[]
            {
                new MonitorArea("", true, new PixelRect((int)wa.Left, (int)wa.Top, (int)wa.Right, (int)wa.Bottom), 1.0),
            };
        }
        _monitor = EdgePlacement.ResolveMonitor(_settings.Monitor, _monitors);
    }

    private void LayoutCollapsed()
    {
        Grip.Orientation = AlongVertical ? Orientation.Vertical : Orientation.Horizontal;
        var thickness = _moveMode ? HandleThickness : _near ? StripNearThickness : StripThickness;
        var length = _moveMode ? HandleLength : StripLength;
        Place(EdgePlacement.StripRect(_monitor, Edge, _settings.Offset, thickness, length));
        _surfaceDepth = ToPx(thickness);
    }

    private void LayoutExpanded()
    {
        AlignPanel();
        _panelRect = MeasurePanel();
        _surfaceDepth = PanelDepth(_panelRect);
        Place(_panelRect);
        _panelSettled = true;
    }

    private void Place(PixelRect r, bool force = false)
    {
        _target = r;
        if (_hwnd == IntPtr.Zero) return;
        Native.GetWindowRect(_hwnd, out var cur);
        if (!force && cur.Left == r.Left && cur.Top == r.Top && cur.Right == r.Right && cur.Bottom == r.Bottom) return;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    private void SetNear(bool near)
    {
        if (near == _near) return;
        _near = near;
        LayoutCollapsed();
        UpdateStrip();
    }

    // ---- Move mode: never persisted, the app always starts locked ----

    private void EnterMoveMode()
    {
        _moveMode = true;
        _near = false;
        _hover.ForceCollapse();
        FinishCollapse();
        RefreshMonitors();
        LayoutCollapsed();
        UpdateStrip();
        Log.Info("move mode on");
    }

    private void Lock()
    {
        _moveMode = false;
        _hoverSuppressed = true;
        LayoutCollapsed();
        UpdateStrip();
        Log.Info("move mode off");
        TrySave();
    }

    private void OnHandleDown(object sender, MouseButtonEventArgs e)
    {
        if (!_moveMode) return;
        Native.GetCursorPos(out var p);
        Native.GetWindowRect(_hwnd, out var r);
        _dragStartRect = new PixelRect(r.Left, r.Top, r.Right, r.Bottom);
        _drag.Begin(new PixelPoint(p.X, p.Y), _dragStartRect);
        if (!Strip.CaptureMouse())
        {
            _drag.Cancel();
            return;
        }
        e.Handled = true;
    }

    private void OnHandleMove(object sender, MouseEventArgs e)
    {
        if (!_drag.IsActive) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelDrag();
            return;
        }
        Native.GetCursorPos(out var c);
        var p = new PixelPoint(c.X, c.Y);
        if (!_drag.Move(p)) return;
        // Sized for the monitor under the cursor, in the orientation of the edge it was dragged from.
        var scale = EdgePlacement.Snap(p, _monitors, HandleLength).Monitor.Scale;
        var thick = Math.Max(1, (int)Math.Round(HandleThickness * scale));
        var length = Math.Max(1, (int)Math.Round(HandleLength * scale));
        Place(AlongVertical ? _drag.HandleAt(p, thick, length) : _drag.HandleAt(p, length, thick));
    }

    // The button is no longer down but no release reached us: put the handle back, save nothing.
    private void CancelDrag()
    {
        var wasDragging = _drag.IsDragging;
        _drag.Cancel();
        Strip.ReleaseMouseCapture();
        if (wasDragging) Place(_dragStartRect);
        Log.Info("drag cancelled");
    }

    private void OnHandleUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drag.IsActive) return;
        Native.GetCursorPos(out var c);
        var p = new PixelPoint(c.X, c.Y);
        // Ended before the capture is released: the release raises LostMouseCapture, which must
        // find no gesture in progress.
        var dragged = _drag.End(p);
        Strip.ReleaseMouseCapture();
        e.Handled = true;
        if (dragged) SnapTo(p);
        else Lock();
    }

    // Capture taken away mid-gesture (e.g. the window was hidden for fullscreen): a drag still lands
    // where the cursor is; an unfinished click does nothing.
    private void OnHandleCaptureLost(object sender, MouseEventArgs e)
    {
        if (!_drag.IsActive) return;
        Native.GetCursorPos(out var c);
        var p = new PixelPoint(c.X, c.Y);
        if (_drag.End(p)) SnapTo(p);
    }

    private void SnapTo(PixelPoint p)
    {
        RefreshMonitors();
        var (monitor, edge, offset) = EdgePlacement.Snap(p, _monitors, HandleLength);
        _settings.Monitor = monitor.DeviceName;
        _settings.Edge = edge;
        _settings.Offset = offset;
        _monitor = monitor;
        LayoutCollapsed();
        Log.Info(FormattableString.Invariant($"placed on {monitor.DeviceName} {edge} offset={offset:F3}"));
        TrySave();
    }

    private void UpdateStrip()
    {
        // The strip itself shows the same acrylic as the open panel; only the centered segment is lit.
        Strip.Background = _moveMode ? _handleBrush : SurfaceBrush;
        PendingFill.Visibility = _moveMode ? Visibility.Collapsed : Visibility.Visible;
        PendingFill.Background = PendingSegmentBrush() ?? (_near ? NearBrush : IdleBrush);
        // A pill narrower than the strip, fully rounded, centered both ways.
        var cross = _near ? SegmentNearThickness : SegmentThickness;
        PendingFill.Width = AlongVertical ? cross : StripLength / 2;
        PendingFill.Height = AlongVertical ? StripLength / 2 : cross;
        PendingFill.CornerRadius = new CornerRadius(cross / 2);
        Grip.Visibility = _moveMode ? Visibility.Visible : Visibility.Collapsed;
        Strip.ToolTip = _moveMode ? HandleTip : null;
        Strip.Cursor = _moveMode ? Cursors.SizeAll : null;
    }

    private Brush? PendingSegmentBrush()
    {
        var colors = _host.Signals.PendingIds
            .Select(id => _host.Modules.First(m => m.Id == id).Accent)
            .Distinct()
            .ToList();
        if (colors.Count == 0) return null;
        var key = string.Join(",", colors);
        if (key == _pendingKey && _pendingBrush is not null) return _pendingBrush;
        _pendingKey = key;
        if (colors.Count == 1)
        {
            _pendingBrush = Frozen(colors[0]);
            return _pendingBrush;
        }
        // Each color holds, then fades into the next; the last fades back into the first.
        var cycle = new ColorAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        // It runs for as long as two things are pending: a slow fade looks the same at 20 fps
        // and redraws a third as often as the default 60.
        Timeline.SetDesiredFrameRate(cycle, 20);
        var t = TimeSpan.Zero;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        for (var i = 0; i < colors.Count; i++)
        {
            cycle.KeyFrames.Add(new DiscreteColorKeyFrame(colors[i], KeyTime.FromTimeSpan(t)));
            t += PendingHold;
            cycle.KeyFrames.Add(new DiscreteColorKeyFrame(colors[i], KeyTime.FromTimeSpan(t)));
            t += PendingFade;
            cycle.KeyFrames.Add(new EasingColorKeyFrame(colors[(i + 1) % colors.Count], KeyTime.FromTimeSpan(t), ease));
        }
        var brush = new SolidColorBrush(colors[0]);
        brush.BeginAnimation(SolidColorBrush.ColorProperty, cycle);
        _pendingBrush = brush;
        return brush;
    }

    private void Blink()
    {
        UpdateStrip();
        PendingFill.BeginAnimation(OpacityProperty,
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
            ? new SettingsView(_settings, _host.Modules, OnSettingsChanged, EnterMoveMode)
            : ModuleStack;
        GearButton.Content = _settingsOpen ? "\uE711" : "\uE713";
    }

    /// <summary>Raised after any settings change was saved (the dock toggle lives in this view).</summary>
    public event Action? SettingsChanged;

    private void OnSettingsChanged()
    {
        RebuildModules();
        _ = StartupRegistration.ApplyAsync(_settings.LaunchAtStartup);
        Relayout();
        TrySave();
        SettingsChanged?.Invoke();
    }

    // A failed write (e.g. an antivirus holding the temp file) must not leave the window half-updated.
    private void TrySave()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("settings save", ex);
        }
    }

    // The gear sits left of the vertical scrollbar when content overflows, not on top of it.
    private void UpdateGearMargin()
    {
        var bar = Scroller.Template?.FindName("PART_VerticalScrollBar", Scroller) as FrameworkElement;
        var barWidth = Scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible
            ? (bar is { ActualWidth: > 0 } ? bar.ActualWidth : SystemParameters.VerticalScrollBarWidth)
            : 0;
        GearButton.Margin = new Thickness(0, -2, -6 + barWidth, 0);
    }

    // The handle must not read as the WhatsApp green, so it takes the Windows accent color.
    private static Brush SystemAccentBrush()
    {
        try
        {
            var c = new UISettings().GetColorValue(UIColorType.Accent);
            return Frozen(Color.FromArgb(c.A, c.R, c.G, c.B));
        }
        catch (COMException ex)
        {
            Log.Error("accent color", ex);
            return Frozen(Color.FromRgb(0x00, 0x78, 0xD4));
        }
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
