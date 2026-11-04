using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCustom.App.Interop;

namespace PCustom.App.Dock;

/// <summary>
/// A small card over a part of the dock (an app's volume, the forecast, the ping): shown while the
/// pointer is on that part, never in the way. It takes no clicks and no focus, and fades in and out.
/// </summary>
internal sealed class DockFlyout : Window
{
    private const long WS_EX_TRANSPARENT = 0x00000020L;
    private static readonly Duration Fade = TimeSpan.FromMilliseconds(150);
    private static readonly Brush Fill = Frozen(Color.FromArgb(0xF2, 0x20, 0x20, 0x24));
    private static readonly Brush Edge = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    private readonly Border _card;
    private bool _leaving;

    public DockFlyout()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        _card = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 12, 9),
        };
        Content = _card;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE,
                (IntPtr)(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT));
        };
    }

    /// <summary>What it shows; set again to refresh it while shown.</summary>
    public object? Body
    {
        get => _card.Child;
        set => _card.Child = value as UIElement;
    }

    public bool Showing => IsVisible && !_leaving;

    /// <summary>Above the element (centred on it, kept on its screen), fading in when not shown yet.</summary>
    public void Present(FrameworkElement over)
    {
        _leaving = false;
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        UpdateLayout();
        var scale = VisualTreeHelper.GetDpi(over).DpiScaleX;
        var at = over.PointToScreen(new Point(0, 0));
        var left = at.X / scale + over.ActualWidth * Scale(over) / 2 - ActualWidth / 2;
        // Kept on the element's own monitor (the virtual screen spans every monitor, so its edges say nothing here).
        var area = WorkArea(over, scale);
        Left = Math.Max(area.Left + 4, Math.Min(left, area.Right - ActualWidth - 4));
        var top = at.Y / scale - ActualHeight - 8;
        // No room above (the info panel near the top of the screen): below it instead.
        Top = top >= area.Top ? top : at.Y / scale + over.ActualHeight * Scale(over) + 8;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, Fade));
    }

    public void Dismiss()
    {
        if (!IsVisible || _leaving) return;
        _leaving = true;
        var fade = new DoubleAnimation(0, Fade);
        fade.Completed += (_, _) =>
        {
            if (_leaving) Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private static Rect WorkArea(Visual over, double scale)
    {
        if (PresentationSource.FromVisual(over) is not HwndSource source)
            return new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(source.Handle, Native.MONITOR_DEFAULTTONEAREST), ref info);
        var w = info.rcWork;
        return new Rect(w.Left / scale, w.Top / scale, (w.Right - w.Left) / scale, (w.Bottom - w.Top) / scale);
    }

    // The element's own size times any scaling above it (the info panel's size setting).
    private static double Scale(FrameworkElement e)
    {
        var root = PresentationSource.FromVisual(e)?.RootVisual as Visual;
        if (root is null) return 1;
        var bounds = e.TransformToAncestor(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        return e.ActualHeight > 0 ? bounds.Height / e.ActualHeight : 1;
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
