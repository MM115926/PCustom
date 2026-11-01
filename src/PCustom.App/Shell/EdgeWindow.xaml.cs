using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCustom.App.Interop;
using PCustom.App.Modules;
using PCustom.App.Settings;
using PCustom.Core.Settings;
using PCustom.Core.Shell;

namespace PCustom.App.Shell;

public partial class EdgeWindow : Window
{
    // Switch to AccentAcrylic if the panel renders flat gray while another window has focus.
    internal const BackdropKind BackdropMode = BackdropKind.AccentAcrylic;

    private const double StripWidth = 6;
    private const double StripHeight = 70;
    private const double PanelWidth = 300;
    private const int FullscreenCheckEveryTicks = 25;

    private static readonly Brush IdleBrush = Frozen(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
    private static readonly Brush PendingBrush = Frozen(Color.FromRgb(0x25, 0xD3, 0x66));

    private readonly ModuleHost _host;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly HoverController _hover = new(TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(400));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private IntPtr _hwnd;
    private int _ticks;
    private bool _fullscreenHidden;
    private bool _settingsOpen;

    public EdgeWindow(ModuleHost host, SettingsStore store, AppSettings settings)
    {
        InitializeComponent();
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
        var inside = p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
        if (!_hover.Update(inside, _clock.Elapsed)) return;
        if (_hover.State == HoverState.Expanded) Expand();
        else Collapse();
    }

    private void UpdateFullscreen()
    {
        Native.SHQueryUserNotificationState(out var state);
        // QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4
        var fullscreen = state is 2 or 3 or 4;
        if (fullscreen == _fullscreenHidden) return;
        _fullscreenHidden = fullscreen;
        if (fullscreen)
        {
            _hover.ForceCollapse();
            Collapse();
            Hide();
        }
        else
        {
            Show();
        }
    }

    private void Expand()
    {
        Strip.Visibility = Visibility.Collapsed;
        PanelRoot.Visibility = Visibility.Visible;
        LayoutExpanded();
        Backdrop.SetCorners(_hwnd, Backdrop.CornerRound);
        PanelRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    private void Collapse()
    {
        PanelRoot.BeginAnimation(OpacityProperty, null);
        PanelRoot.Opacity = 0;
        PanelRoot.Visibility = Visibility.Collapsed;
        Strip.Visibility = Visibility.Visible;
        if (_settingsOpen) ToggleSettings();
        LayoutCollapsed();
        if (_hwnd != IntPtr.Zero) Backdrop.SetCorners(_hwnd, Backdrop.CornerRoundSmall);
    }

    private void Relayout()
    {
        if (_hover.State == HoverState.Expanded) LayoutExpanded();
        else LayoutCollapsed();
    }

    private static double AnchorTop(Rect workArea) => workArea.Top + workArea.Height * 0.3;

    private void LayoutCollapsed()
    {
        var wa = SystemParameters.WorkArea;
        SizeToContent = SizeToContent.Manual;
        Width = StripWidth;
        Height = StripHeight;
        Left = _settings.Edge == EdgeSide.Right ? wa.Right - StripWidth : wa.Left;
        Top = AnchorTop(wa);
    }

    private void LayoutExpanded()
    {
        var wa = SystemParameters.WorkArea;
        MaxHeight = wa.Height * 0.7;
        Width = PanelWidth;
        SizeToContent = SizeToContent.Height;
        Left = _settings.Edge == EdgeSide.Right ? wa.Right - PanelWidth : wa.Left;
        ClampTop();
    }

    private void ClampTop()
    {
        var wa = SystemParameters.WorkArea;
        var top = AnchorTop(wa) - 20;
        if (top + ActualHeight > wa.Bottom) top = wa.Bottom - ActualHeight;
        Top = Math.Max(wa.Top, top);
    }

    private void UpdateStrip() =>
        Strip.Background = _host.Signals.HasPending ? PendingBrush : IdleBrush;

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
