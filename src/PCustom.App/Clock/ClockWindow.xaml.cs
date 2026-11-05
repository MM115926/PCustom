using System.Globalization;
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
using PCustom.App.Osd;
using PCustom.App.Shell;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Clock;

/// <summary>
/// Floating clock with hours, minutes and seconds. It fades out when the cursor comes near and lets
/// clicks through to what is below; holding Ctrl keeps it visible to drag it anywhere, resize it
/// with the wheel or double-click it to center it horizontally. Hidden while a fullscreen app runs
/// on its monitor.
/// </summary>
public partial class ClockWindow : Window
{
    private const string Format = "HH:mm:ss";
    private const double SizeStep = 4;
    private const int DragThresholdPx = 4;
    private const string FallbackFont = "Bahnschrift";
    private const int VkControl = 0x11;
    private const int VkShift = 0x10;
    private const double OpacityStep = 0.05;
    private const long WsExTransparent = 0x00000020;
    // How close the cursor gets before the clock fades away.
    private const double NearMarginDip = 24;
    private static readonly Duration FadeDuration = TimeSpan.FromMilliseconds(180);
    private static readonly Duration HoverDuration = TimeSpan.FromMilliseconds(120);
    private static readonly Brush TextBrush = Frozen(Color.FromRgb(0xF3, 0xF3, 0xF3));

    private readonly ClockSettings _settings;
    private readonly CardSettings _cards;
    private readonly Action _save;
    private readonly FontFamily _font = ResolveFont();
    private readonly DispatcherTimer _tick = new(DispatcherPriority.Render);
    private readonly DispatcherTimer _fullscreenTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly SolidColorBrush _fill = new();
    private readonly List<TextBlock> _cells = new();
    private readonly DispatcherTimer _proximity = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private bool _faded;
    private IdlePacer? _pace;
    private Native.POINT _lastPointer;
    private IntPtr _hwnd;
    private bool _fullscreenHidden;
    private bool _pressed;
    private bool _dragging;
    private Native.POINT _pressCursor;
    private Native.RECT _pressRect;

    internal ClockWindow(ClockSettings settings, CardSettings cards, Action save)
    {
        InitializeComponent();
        _settings = settings;
        _cards = cards;
        Card.SizeChanged += (_, _) => ApplyLook();
        LocationChanged += (_, _) =>
        {
            if (_cards.Panoramic && _cards.Image is not null) ApplyLook();
        };
        _save = save;
        Card.Background = _fill;
        ApplyOpacity();
        Log.Info($"clock: font {_font.Source}");
        BuildCells();
        UpdateTime();

        _tick.Tick += (_, _) => UpdateTime();
        _fullscreenTimer.Tick += (_, _) => UpdateFullscreen();
        _proximity.Tick += (_, _) => UpdateFade();
        _pace = new IdlePacer(_proximity, TimeSpan.FromMilliseconds(100));
        Card.MouseEnter += (_, _) => AnimateFill(HoverFill());
        Card.MouseLeave += (_, _) =>
        {
            if (!_pressed) AnimateFill(IdleFill());
        };
        Card.MouseLeftButtonDown += OnDown;
        Card.MouseMove += OnMove;
        Card.MouseLeftButtonUp += OnUp;
        Card.LostMouseCapture += (_, _) => EndPress();
        Card.MouseWheel += OnWheel;
        DeviceUse.Changed += ShowDeviceUse;
        PCustom.App.Launcher.ChronoClock.Changed += ShowChrono;
        _chronoTick.Tick += (_, _) => ShowChrono();
        // SizeToContent: a new size (wheel, scale change) grows from the top-left; center it again.
        SizeChanged += (_, _) => Dispatcher.InvokeAsync(Place, DispatcherPriority.Background);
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
        _tick.Start();
        _fullscreenTimer.Start();
        _proximity.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        DeviceUse.Changed -= ShowDeviceUse;
        PCustom.App.Launcher.ChronoClock.Changed -= ShowChrono;
        _chronoTick.Stop();
        _tick.Stop();
        _fullscreenTimer.Stop();
        _proximity.Stop();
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

    // ---- Time ----

    // Every digit cell is as wide as the widest digit; separators get their own width.
    private void BuildCells()
    {
        var size = _settings.Size;
        var typeface = new Typeface(_font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        double Advance(string s) => new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, size, Brushes.White, 1.0).WidthIncludingTrailingWhitespace;
        var digitWidth = Math.Ceiling("0123456789".Max(c => Advance(c.ToString())));
        var colonWidth = Math.Ceiling(Advance(":") + size * 0.08);

        Cells.Children.Clear();
        _cells.Clear();
        foreach (var c in Format)
        {
            var cell = new TextBlock
            {
                FontFamily = _font,
                FontSize = size,
                Foreground = TextBrush,
                TextAlignment = TextAlignment.Center,
                Width = c == ':' ? colonWidth : digitWidth,
                Text = c == ':' ? ":" : "0",
            };
            _cells.Add(cell);
            Cells.Children.Add(cell);
        }
        Card.CornerRadius = new CornerRadius(Math.Round(size * 0.35 * _cards.Corner / 9));
        ShowDeviceUse();
        Card.Padding = new Thickness(Math.Round(size * 0.5), Math.Round(size * 0.15),
            Math.Round(size * 0.5), Math.Round(size * 0.2));
    }

    private void UpdateTime()
    {
        var now = DateTime.Now;
        var text = now.ToString(Format, CultureInfo.InvariantCulture);
        for (var i = 0; i < _cells.Count && i < text.Length; i++)
        {
            var s = text[i].ToString();
            if (_cells[i].Text != s) _cells[i].Text = s;
        }
        ShowNextAlarm(now);
        // Wake just after the next whole second, so the seconds change on time.
        _tick.Interval = TimeSpan.FromMilliseconds(1000 - now.Millisecond + 5);
    }

    // Nexora (installed for this user) when present: Anurati, the requested look, has no digits.
    private static FontFamily ResolveFont()
    {
        var dirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Fonts"),
            Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
        };
        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            var file = Directory.EnumerateFiles(dir, "Nexora*").FirstOrDefault();
            if (file is null) continue;
            var folder = new Uri(Path.GetDirectoryName(file)! + Path.DirectorySeparatorChar);
            return new FontFamily(folder, "./#Nexora, " + FallbackFont);
        }
        return new FontFamily(FallbackFont);
    }

    // ---- Next alarm ----

    private string? _alarmText;

    private void ShowNextAlarm(DateTime now)
    {
        var items = PCustom.App.Alarms.AlarmService.Current?.Items;
        var text = _settings.NextAlarm && items is not null ? PCustom.Core.Shell.NextAlarm.Describe(items, now) : null;
        if (text == _alarmText) return;
        _alarmText = text;
        ShowDeviceUse();
    }

    // ---- Stopwatch ----

    private readonly DispatcherTimer _chronoTick = new(DispatcherPriority.Render);
    private string? _chronoText;
    private bool _chronoRunning;

    // Ticks on the stopwatch's own seconds, not the clock's: they start whenever it was started.
    private void ShowChrono()
    {
        var c = PCustom.App.Launcher.ChronoClock.Current;
        var elapsed = c.Elapsed(PCustom.App.Launcher.ChronoClock.Now);
        _chronoTick.Stop();
        if (_settings.Chrono && c.Running)
        {
            _chronoTick.Interval = TimeSpan.FromMilliseconds(1000 - elapsed.Milliseconds + 5);
            _chronoTick.Start();
        }
        var text = _settings.Chrono && c.Used ? PCustom.Core.Shell.Chrono.Format(elapsed, tenths: false) : null;
        if (text == _chronoText && c.Running == _chronoRunning) return;
        _chronoText = text;
        _chronoRunning = c.Running;
        ShowDeviceUse();
    }

    private static void ToggleChrono()
    {
        var c = PCustom.App.Launcher.ChronoClock.Current;
        if (c.Running) c.Pause(PCustom.App.Launcher.ChronoClock.Now);
        else c.Start(PCustom.App.Launcher.ChronoClock.Now);
        PCustom.App.Launcher.ChronoClock.Notify();
    }

    private static void ResetChrono()
    {
        PCustom.App.Launcher.ChronoClock.Current.Reset();
        PCustom.App.Launcher.ChronoClock.Notify();
    }

    private static void OpenSettings(string uri)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("clock: open settings", ex);
        }
    }

    // ---- Microphone and camera in use ----

    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Brush MicBrush = Frozen(Color.FromRgb(0xFF, 0xB9, 0x00));
    private static readonly Brush CameraBrush = Frozen(Color.FromRgb(0x3F, 0xD0, 0x7A));
    private static readonly Brush AlarmBrush = Frozen(Color.FromRgb(0xC8, 0xC8, 0xD0));
    private static readonly Duration UseFade = TimeSpan.FromMilliseconds(250);
    private bool _useShown;

    // A small pill under the time, as wide as it needs: an amber microphone, a green camera, each
    // with the app using it. Its room stays when empty, so the clock keeps its place.
    private void ShowDeviceUse()
    {
        var size = _settings.Size;
        var font = Math.Max(10, Math.Round(size * 0.3));
        UseRow.Background = _fill;
        UseRow.CornerRadius = new CornerRadius(font);
        UseRow.Padding = new Thickness(Math.Round(font * 0.8), Math.Round(font * 0.25), Math.Round(font * 0.8), Math.Round(font * 0.3));
        UseRow.Margin = new Thickness(0, Math.Round(size * 0.12), 0, 0);
        UseRow.BorderBrush = Card.BorderBrush;
        UseRow.BorderThickness = Card.BorderThickness;

        var mic = DeviceUse.MicrophoneShown;
        var camera = DeviceUse.CameraShown;
        var alarm = _alarmText;
        var chrono = _chronoText;
        if (mic.Count == 0 && camera.Count == 0 && alarm is null && chrono is null)
        {
            if (_useShown)
            {
                // Fades out with what it showed; emptied only once gone.
                _useShown = false;
                var fade = new DoubleAnimation(0, UseFade);
                fade.Completed += (_, _) =>
                {
                    if (_useShown) return;
                    UseRow.Visibility = Visibility.Hidden;
                    Placeholder();
                };
                UseRow.BeginAnimation(OpacityProperty, fade);
            }
            else if (UseRow.Visibility != Visibility.Visible)
            {
                Placeholder();
            }
            return;
        }
        UseItems.Children.Clear();
        Add("", MicBrush, mic, () => DeviceUse.ToggleMicrophone?.Invoke(), "Ctrl + clic: silenciar o activar el micrófono");
        Add("", CameraBrush, camera, () => OpenSettings("ms-settings:privacy-webcam"), "Ctrl + clic: permisos de la cámara");
        if (alarm is not null) Add("", AlarmBrush, new[] { alarm });
        if (chrono is not null) Add(_chronoRunning ? "\uE768" : "\uE769", AlarmBrush, new[] { chrono }, ToggleChrono,
            _chronoRunning ? "Ctrl + clic: pausar" : "Ctrl + clic: seguir · Ctrl + clic derecho: reiniciar",
            _chronoRunning ? null : ResetChrono);
        if (_useShown) return;
        _useShown = true;
        if (UseRow.Visibility != Visibility.Visible)
        {
            UseRow.BeginAnimation(OpacityProperty, null);
            UseRow.Opacity = 0;
            UseRow.Visibility = Visibility.Visible;
        }
        UseRow.BeginAnimation(OpacityProperty, new DoubleAnimation(1, UseFade));

        // Something to measure while hidden, so the kept room matches the shown pill.
        void Placeholder()
        {
            UseItems.Children.Clear();
            Add("", MicBrush, new[] { " " });
        }

        void Add(string glyph, Brush brush, IReadOnlyList<string> apps, Action? click = null, string? tip = null, Action? rightClick = null)
        {
            if (apps.Count == 0) return;
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(UseItems.Children.Count > 0 ? font : 0, 0, 0, 0) };
            // Reachable only with Ctrl held: otherwise the clock fades and lets clicks through.
            if (click is not null)
            {
                item.Background = Brushes.Transparent;
                item.Cursor = Cursors.Hand;
                item.ToolTip = tip;
                item.MouseLeftButtonDown += (_, e) => e.Handled = true;
                item.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    click();
                };
                if (rightClick is not null)
                {
                    item.MouseRightButtonDown += (_, e) => e.Handled = true;
                    item.MouseRightButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        rightClick();
                    };
                }
            }
            item.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = Icons, FontSize = font, Foreground = brush, VerticalAlignment = VerticalAlignment.Center,
            });
            item.Children.Add(new TextBlock
            {
                Text = DeviceUse.Short(apps), FontSize = font, Foreground = TextBrush, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(Math.Round(font * 0.4), 0, 0, 0), MaxWidth = size * 6, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            UseItems.Children.Add(item);
        }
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
        UpdateGlass();
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE,
            (IntPtr)(faded ? ex | WsExTransparent : ex & ~WsExTransparent));
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(faded ? 0 : DigitsOpacity, FadeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = faded ? EasingMode.EaseOut : EasingMode.EaseIn },
        });
    }

    // ---- Placement, drag and size ----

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
        if (e.ClickCount == 2)
        {
            CenterHorizontally();
            e.Handled = true;
            return;
        }
        Native.GetCursorPos(out _pressCursor);
        Native.GetWindowRect(_hwnd, out _pressRect);
        if (!Card.CaptureMouse()) return;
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

    // Also reached from LostMouseCapture, which ReleaseMouseCapture raises: _pressed is cleared first.
    private void EndPress()
    {
        if (!_pressed) return;
        var dragged = _dragging;
        _pressed = false;
        _dragging = false;
        Card.ReleaseMouseCapture();
        if (!Card.IsMouseOver) AnimateFill(IdleFill());
        if (!dragged) return;
        FloatingPlacement.SaveCenter(_hwnd, _settings, "clock");
        _save();
        Place();
    }

    // Keeps the height it was left at and the monitor it is on.
    private void CenterHorizontally()
    {
        FloatingPlacement.SaveCenter(_hwnd, _settings, "clock");
        _settings.X = 0.5;
        _save();
        Place();
    }

    // Wheel: size. Shift + wheel: opacity (read from the key state, the window never has focus).
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if ((TaskbarNative.GetAsyncKeyState(VkShift) & 0x8000) != 0)
        {
            var opacity = Math.Round(Math.Clamp(_settings.Opacity + Math.Sign(e.Delta) * OpacityStep,
                ClockSettings.MinOpacity, 1), 2);
            if (opacity == _settings.Opacity) return;
            _settings.Opacity = opacity;
            ApplyOpacity();
            _save();
            return;
        }
        var size = Math.Clamp(_settings.Size + Math.Sign(e.Delta) * SizeStep, ClockSettings.MinSize, ClockSettings.MaxSize);
        if (size == _settings.Size) return;
        _settings.Size = size;
        BuildCells();
        UpdateTime();
        _save();
    }

    // The opacity setting is the card's: 100 % is a solid card. The digits stay readable longer,
    // reaching full strength at half the card's opacity.
    private double DigitsOpacity => Math.Clamp(_settings.Opacity * 2, 0.35, 1);

    private Color IdleFill() => CardLook.Tint(_cards, _settings.Opacity);

    private Color HoverFill() => CardLook.Tint(_cards, _settings.Opacity + 0.2);

    /// <summary>Follows the card settings: tint, corners, picture, glass.</summary>
    public void ApplyLook()
    {
        Card.CornerRadius = new CornerRadius(Math.Round(_settings.Size * 0.35 * _cards.Corner / 9));
        ApplyOpacity();
    }

    // The frosted glass goes with the card: off while the clock fades away from the pointer.
    private void UpdateGlass() =>
        CardLook.Glass(_hwnd, _cards.Glass && !_faded && !_fullscreenHidden, CardLook.PixelBounds(Card),
            Card.CornerRadius.TopLeft * CardLook.Scale(Card));

    private void ApplyOpacity()
    {
        _fill.BeginAnimation(SolidColorBrush.ColorProperty, null);
        _fill.Color = Card.IsMouseOver ? HoverFill() : IdleFill();
        Card.Background = _cards.Image is null ? _fill : CardLook.Fill(_cards, _settings.Opacity, null, Card);
        Root.BeginAnimation(OpacityProperty, null);
        Root.Opacity = _faded ? 0 : DigitsOpacity;
        UpdateGlass();
    }

    private void AnimateFill(Color to) =>
        _fill.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, HoverDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });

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
        if (hide) Hide();
        else Show();
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
