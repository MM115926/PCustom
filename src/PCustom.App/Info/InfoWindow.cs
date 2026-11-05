using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Dock;
using PCustom.App.Interop;
using PCustom.App.Shell;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Info;

/// <summary>
/// A floating card with the weather, the internet speed and the ping. Like the clock it fades when
/// the pointer comes near and lets clicks through; with Ctrl held it stays: drag it anywhere, the
/// wheel resizes it, Shift + wheel changes its opacity, a double click centres it, and resting on
/// the weather or the ping shows the next hours or the last minute. Hidden while a fullscreen app
/// runs on its monitor.
/// </summary>
internal sealed class InfoWindow : Window
{
    private const int DragThresholdPx = 4;
    private const int VkControl = 0x11;
    private const int VkShift = 0x10;
    private const double ScaleStep = 0.1;
    private const double OpacityStep = 0.05;
    private const long WsExTransparent = 0x00000020;
    private const double NearMarginDip = 24;
    private static readonly Duration FadeDuration = TimeSpan.FromMilliseconds(180);

    private readonly InfoSettings _settings;
    private readonly CardSettings _cards;
    private readonly Action _save;
    private readonly SolidColorBrush _fill = new();
    private readonly Border _card;
    private readonly StackPanel _root;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly StackPanel _weatherPart = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _weatherNow = new() { FontSize = 18, FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI") };
    private readonly TextBlock _weatherDetail = new() { FontSize = 10.5 };
    private readonly Border _divider = new() { Width = 1, Margin = new Thickness(12, 2, 12, 2) };
    private readonly StackPanel _netPart = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _speed = new() { FontSize = 11.5 };
    private readonly TextBlock _ping = new() { FontSize = 11.5, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _waiting = new() { FontSize = 11.5, Text = "Midiendo…" };
    private readonly DispatcherTimer _proximity = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _fullscreenTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _detailDelay = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DockFlyout _flyout = new();
    private IdlePacer? _pace;
    private Native.POINT _lastPointer;
    private IntPtr _hwnd;
    private bool _faded;
    private bool _fullscreenHidden;
    private bool _pressed;
    private bool _dragging;
    private Native.POINT _pressCursor;
    private Native.RECT _pressRect;
    private string? _detail;
    private FrameworkElement? _detailOver;

    public InfoWindow(InfoSettings settings, CardSettings cards, Action save)
    {
        _settings = settings;
        _cards = cards;
        _save = save;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "PCustom Info";
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        var primary = (Brush)Application.Current.FindResource("TextPrimary");
        var subtle = (Brush)Application.Current.FindResource("TextSubtle");
        _weatherNow.Foreground = primary;
        _weatherDetail.Foreground = subtle;
        _speed.Foreground = primary;
        _waiting.Foreground = subtle;
        _divider.Background = (Brush)Application.Current.FindResource("Divider");
        _weatherPart.Children.Add(_weatherNow);
        _weatherPart.Children.Add(_weatherDetail);
        _netPart.Children.Add(_speed);
        _netPart.Children.Add(_ping);
        _weatherPart.Background = Brushes.Transparent;
        _netPart.Background = Brushes.Transparent;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_weatherPart);
        row.Children.Add(_divider);
        row.Children.Add(_netPart);
        row.Children.Add(_waiting);
        _card = new Border
        {
            Background = _fill, BorderBrush = Frozen(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 12, 8), Cursor = Cursors.SizeAll,
            Child = row, LayoutTransform = _scale,
        };
        _root = new StackPanel();
        _root.Children.Add(_card);
        Content = _root;

        _card.MouseLeftButtonDown += OnDown;
        _card.MouseMove += OnMove;
        _card.MouseLeftButtonUp += OnUp;
        _card.LostMouseCapture += (_, _) => EndPress();
        _card.MouseWheel += OnWheel;
        _weatherPart.MouseEnter += (_, _) => Prepare("weather", _weatherPart);
        _netPart.MouseEnter += (_, _) => Prepare("ping", _netPart);
        _weatherPart.MouseLeave += (_, _) => EndDetail();
        _netPart.MouseLeave += (_, _) => EndDetail();
        _detailDelay.Tick += (_, _) =>
        {
            _detailDelay.Stop();
            ShowDetail();
        };
        _proximity.Tick += (_, _) => UpdateFade();
        _fullscreenTimer.Tick += (_, _) => UpdateFullscreen();
        _pace = new IdlePacer(_proximity, TimeSpan.FromMilliseconds(100));
        NetStats.Changed += Render;
        WeatherNow.Changed += Render;
        SizeChanged += (_, _) => Dispatcher.InvokeAsync(Place, DispatcherPriority.Background);
        _card.SizeChanged += (_, _) => ApplyLook();
        LocationChanged += (_, _) =>
        {
            if (_cards.Panoramic && _cards.Image is not null) ApplyLook();
        };
        ApplyLook();
        Render();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        Place();
        _proximity.Start();
        _fullscreenTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        NetStats.Changed -= Render;
        WeatherNow.Changed -= Render;
        _proximity.Stop();
        _fullscreenTimer.Stop();
        _detailDelay.Stop();
        _flyout.Close();
        base.OnClosed(e);
    }

    /// <summary>Follows the settings (which parts show, size, opacity).</summary>
    public void Apply()
    {
        ApplyLook();
        Render();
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

    // ---- Content ----

    private void Render()
    {
        var weather = _settings.Weather && WeatherNow.Text.Length > 0;
        var net = _settings.NetStats && NetStats.Speed.Length > 0;
        _weatherPart.Visibility = weather ? Visibility.Visible : Visibility.Collapsed;
        _netPart.Visibility = net ? Visibility.Visible : Visibility.Collapsed;
        _divider.Visibility = weather && net ? Visibility.Visible : Visibility.Collapsed;
        _waiting.Visibility = weather || net ? Visibility.Collapsed : Visibility.Visible;
        if (weather)
        {
            _weatherNow.Text = WeatherNow.Text;
            _weatherDetail.Text = WeatherNow.Detail;
        }
        if (net)
        {
            _speed.Text = NetStats.Speed;
            _ping.Text = NetStats.PingMs is { } ms ? $"Ping {ms} ms" : "Sin respuesta";
            _ping.Foreground = InfoDetails.PingBrush(NetStats.PingMs);
        }
        if (_detail == "ping" && _flyout.Showing) _flyout.Body = InfoDetails.Ping();
    }

    // ---- Details (with Ctrl held: otherwise the card is faded and the pointer never rests on it) ----

    private void Prepare(string what, FrameworkElement over)
    {
        if (_pressed || (what == "weather" && WeatherNow.Hours.Count == 0)) return;
        _detail = what;
        _detailOver = over;
        _detailDelay.Stop();
        _detailDelay.Start();
    }

    private void ShowDetail()
    {
        if (_detailOver is not { IsMouseOver: true } over || _faded || _pressed) return;
        _flyout.Body = _detail == "weather" ? InfoDetails.Forecast() : InfoDetails.Ping();
        _flyout.Present(over);
    }

    private void DebugDetail(string what, FrameworkElement over)
    {
        Log.Info($"info debug: {what} (hours={WeatherNow.Hours.Count})");
        _detail = what;
        _flyout.Body = what == "weather" ? InfoDetails.Forecast() : InfoDetails.Ping();
        _flyout.Present(over);
        Log.Info(FormattableString.Invariant($"info debug: card at {_flyout.Left:0},{_flyout.Top:0} size {_flyout.ActualWidth:0}x{_flyout.ActualHeight:0} visible={_flyout.IsVisible} opacity={_flyout.Opacity:0.00}"));
    }

    private void EndDetail()
    {
        _detailDelay.Stop();
        _detail = null;
        _flyout.Dismiss();
    }

    // ---- Fade on approach ----

    private void UpdateFade()
    {
        if (_hwnd == IntPtr.Zero || _fullscreenHidden) return;
        Native.GetCursorPos(out var p);
        _pace?.Report(p.X != _lastPointer.X || p.Y != _lastPointer.Y || _pressed);
        _lastPointer = p;
        Native.GetWindowRect(_hwnd, out var r);
        var margin = (int)Math.Round(NearMarginDip * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var near = p.X >= r.Left - margin && p.X < r.Right + margin && p.Y >= r.Top - margin && p.Y < r.Bottom + margin;
        var ctrl = (TaskbarNative.GetAsyncKeyState(VkControl) & 0x8000) != 0;
        SetFaded(near && !ctrl && !_pressed);
    }

    // Faded, the window is also transparent to the mouse, so clicks reach the window below.
    private void SetFaded(bool faded)
    {
        if (faded == _faded) return;
        _faded = faded;
        if (faded) EndDetail();
        UpdateGlass();
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (IntPtr)(faded ? ex | WsExTransparent : ex & ~WsExTransparent));
        _root.BeginAnimation(OpacityProperty, new DoubleAnimation(faded ? 0 : ContentOpacity, FadeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = faded ? EasingMode.EaseOut : EasingMode.EaseIn },
        });
    }

    // ---- Look, placement, drag, size ----

    // Like the clock: the opacity is the card's; the text reaches full strength at half of it.
    private double ContentOpacity => Math.Clamp(_settings.Opacity * 2, 0.35, 1);

    private void ApplyLook()
    {
        _scale.ScaleX = _scale.ScaleY = _settings.Scale;
        _fill.Color = CardLook.Tint(_cards, _settings.Opacity);
        _card.Background = _cards.Image is null ? _fill : CardLook.Fill(_cards, _settings.Opacity, null, _card);
        _card.CornerRadius = new CornerRadius(Math.Round(_cards.Corner * 10 / 9));
        _root.BeginAnimation(OpacityProperty, null);
        _root.Opacity = _faded ? 0 : ContentOpacity;
        UpdateGlass();
    }

    // The frosted glass goes with the card: off while the card fades away from the pointer.
    private void UpdateGlass() =>
        CardLook.Glass(_hwnd, _cards.Glass && !_faded, CardLook.PixelBounds(_card),
            _card.CornerRadius.TopLeft * _settings.Scale * CardLook.Scale(_card));

    private void Place()
    {
        if (_pressed || _hwnd == IntPtr.Zero) return;
        FloatingPlacement.Place(_hwnd, _settings, _ =>
        {
            Native.GetWindowRect(_hwnd, out var r);
            return ((r.Right - r.Left) / 2, (r.Bottom - r.Top) / 2);
        });
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        EndDetail();
        if (e.ClickCount == 2)
        {
            FloatingPlacement.SaveCenter(_hwnd, _settings, "info");
            _settings.X = 0.5;
            _save();
            Place();
            e.Handled = true;
            return;
        }
        Native.GetCursorPos(out _pressCursor);
        Native.GetWindowRect(_hwnd, out _pressRect);
        if (!_card.CaptureMouse()) return;
        _pressed = true;
        _dragging = false;
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressed) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndPress();
            return;
        }
        Native.GetCursorPos(out var c);
        var dx = c.X - _pressCursor.X;
        var dy = c.Y - _pressCursor.Y;
        if (!_dragging && Math.Abs(dx) < DragThresholdPx && Math.Abs(dy) < DragThresholdPx) return;
        _dragging = true;
        FloatingPlacement.MoveTo(_hwnd, _pressRect.Left + dx, _pressRect.Top + dy);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        e.Handled = true;
        EndPress();
    }

    private void EndPress()
    {
        if (!_pressed) return;
        var dragged = _dragging;
        _pressed = false;
        _dragging = false;
        _card.ReleaseMouseCapture();
        if (!dragged) return;
        FloatingPlacement.SaveCenter(_hwnd, _settings, "info");
        _save();
        Place();
    }

    // Wheel: size. Shift + wheel: opacity (read from the key state, the window never has focus).
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        EndDetail();
        if ((TaskbarNative.GetAsyncKeyState(VkShift) & 0x8000) != 0)
        {
            var opacity = Math.Round(Math.Clamp(_settings.Opacity + Math.Sign(e.Delta) * OpacityStep, InfoSettings.MinOpacity, 1), 2);
            if (opacity == _settings.Opacity) return;
            _settings.Opacity = opacity;
        }
        else
        {
            var scale = Math.Round(Math.Clamp(_settings.Scale + Math.Sign(e.Delta) * ScaleStep, InfoSettings.MinScale, InfoSettings.MaxScale), 2);
            if (scale == _settings.Scale) return;
            _settings.Scale = scale;
        }
        ApplyLook();
        _save();
    }

    private void UpdateFullscreen()
    {
        if (_hwnd == IntPtr.Zero) return;
        // Agent checks without the pointer: show a detail card as if rested on.
        if (DebugFlags.Consume("info-forecast")) DebugDetail("weather", _weatherPart);
        if (DebugFlags.Consume("info-ping")) DebugDetail("ping", _netPart);
        if (DebugFlags.Consume("info-detail-hide")) EndDetail();
        Native.SHQueryUserNotificationState(out var state);
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST), ref info);
        var m = info.rcMonitor;
        var hide = FullscreenPolicy.ShouldHide(ForegroundReader.Read(), new PixelRect(m.Left, m.Top, m.Right, m.Bottom), state);
        if (hide == _fullscreenHidden) return;
        _fullscreenHidden = hide;
        if (hide)
        {
            EndDetail();
            Hide();
        }
        else
        {
            Show();
        }
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
