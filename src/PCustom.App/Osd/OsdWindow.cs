using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCustom.App.Interop;

namespace PCustom.App.Osd;

/// <summary>
/// A bottom-centre indicator (volume, lock keys). Only one shows at a time; it never takes the
/// focus, stays while the pointer is on it and fades out a moment after.
/// </summary>
internal abstract class OsdWindow : Window
{
    private static OsdWindow? _shown;

    private readonly DispatcherTimer _life = new();
    private bool _leaving;

    protected OsdWindow(TimeSpan life)
    {
        _life.Interval = life;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        _life.Tick += (_, _) =>
        {
            if (KeepOpen) return;
            Leave();
        };
        // Growing (the app list opening) keeps the bottom edge where it was.
        SizeChanged += (_, _) => Place();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        };
    }

    protected TimeSpan Life
    {
        get => _life.Interval;
        set => _life.Interval = value;
    }

    /// <summary>The pointer on it, or a slider being dragged.</summary>
    protected virtual bool KeepOpen => IsMouseOver;

    protected bool Showing => IsVisible && !_leaving;

    /// <summary>Shows it (or keeps it up) and restarts its time.</summary>
    protected void Pop()
    {
        if (_shown is not null && _shown != this) _shown.LeaveNow();
        _shown = this;
        _leaving = false;
        _life.Stop();
        _life.Start();
        if (IsVisible && Opacity >= 1) return;
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
            UpdateLayout();
            Place();
        }
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
    }

    protected void RestartLife()
    {
        if (!Showing) return;
        _life.Stop();
        _life.Start();
    }

    protected virtual void OnHidden() { }

    // Windows' own volume flyout takes the band right above the bottom edge: while it could not be
    // hidden, the indicators sit just over it so both stay readable.
    private static double BottomGap => NativeVolumeFlyout.Hidden ? 8 : 56;

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Bottom - ActualHeight - BottomGap;
    }

    private void Leave()
    {
        if (_leaving || !IsVisible) return;
        _leaving = true;
        _life.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) =>
        {
            if (_leaving) LeaveNow();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void LeaveNow()
    {
        _life.Stop();
        _leaving = false;
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        Hide();
        if (_shown == this) _shown = null;
        OnHidden();
    }

    protected static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    protected static readonly Brush Fill = Frozen(0xF2, 0x20, 0x20, 0x24);
    protected static readonly Brush Edge = Frozen(0x33, 0xFF, 0xFF, 0xFF);
}
