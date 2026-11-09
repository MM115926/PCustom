using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ManagedShell.WindowsTasks;
using PCustom.App.Interop;

namespace PCustom.App.Dock;

/// <summary>
/// Live previews of an app's windows over its dock button (Windows' own thumbnails, drawn by DWM):
/// one card per window with its title; a click brings that window to the front. Windows laid out together on
/// a screen get one more card that shows them as they sit and brings them all back. Fades in and out.
/// </summary>
internal sealed class DockPreview : Window
{
    private const double MaxThumbWidth = 220;
    private const double MaxThumbHeight = 130;
    private const int MaxWindows = 5;
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(150);
    private static readonly Brush Fill = Frozen(Color.FromArgb(0xF2, 0x20, 0x20, 0x24));
    private static readonly Brush Edge = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Hover = Frozen(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));

    private readonly StackPanel _cards = new() { Orientation = Orientation.Horizontal };
    private readonly List<(IntPtr Thumb, FrameworkElement Slot, Rect Part)> _thumbs = new();
    private static readonly Rect Whole = new(0, 0, 1, 1);
    private const double CloseSize = 18;
    private static readonly Brush CloseHover = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));
    private readonly List<(FrameworkElement Card, FrameworkElement? Close)> _debugCards = new();
    private readonly System.Diagnostics.Stopwatch _fadeClock = new();
    private IntPtr _hwnd;
    private double _fadeFrom;
    private double _fadeTo;
    private bool _fading;

    public DockPreview()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Content = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6), Child = _cards,
        };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        };
        LayoutUpdated += (_, _) => PlaceThumbs();
    }

    /// <summary>The window asked to come to the front by a click on its card.</summary>
    public event Action<ApplicationWindow>? Picked;

    /// <summary>Windows laid out together: each with its place as a share of the screen (0-1), and the one to activate.</summary>
    public sealed record Group(IReadOnlyList<(ApplicationWindow Window, Rect Part)> Parts, ApplicationWindow Target, double Aspect);

    /// <summary>A set of windows asked to come back together by a click on its card.</summary>
    public event Action<Group>? GroupPicked;

    /// <summary>A window asked to close from its card (the X, or a middle click).</summary>
    public event Action<ApplicationWindow>? CloseRequested;

    /// <summary>A right click on a window's card.</summary>
    public event Action<FrameworkElement, ApplicationWindow>? MenuRequested;

    public bool Showing => IsVisible && _fadeTo > 0;

    /// <summary>Windows drawn right now (for the debug log).</summary>
    public int ThumbCount => _thumbs.Count;

    /// <summary>Shows the windows above <paramref name="anchor"/> (screen DIP rect of the button).</summary>
    public void Present(IReadOnlyList<ApplicationWindow> windows, IReadOnlyList<Group> groups, Rect anchor)
    {
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        Build(windows.Take(MaxWindows).ToList(), groups);
        UpdateLayout();
        Left = anchor.Left + anchor.Width / 2 - ActualWidth / 2;
        var area = SystemParameters.VirtualScreenLeft;
        Left = Math.Max(area, Left);
        Top = anchor.Top - ActualHeight - 6;
        FadeTo(1);
    }

    public void Dismiss()
    {
        if (!IsVisible || _fadeTo == 0) return;
        FadeTo(0);
    }

    private void Build(List<ApplicationWindow> windows, IReadOnlyList<Group> groups)
    {
        ClearThumbs();
        _cards.Children.Clear();
        _debugCards.Clear();
        foreach (var w in windows)
        {
            if (DwmRegisterThumbnail(_hwnd, w.Handle, out var thumb) != 0) continue;
            DwmQueryThumbnailSourceSize(thumb, out var size);
            var scale = Math.Min(MaxThumbWidth / Math.Max(1, size.cx), MaxThumbHeight / Math.Max(1, size.cy));
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            scale = Math.Min(scale, 1 / dpi);
            var slot = new Border
            {
                Width = Math.Max(60, size.cx * scale), Height = Math.Max(40, size.cy * scale), Margin = new Thickness(0, 4, 0, 0),
            };
            var window = w;
            AddCard(w.Title, slot, () => Picked?.Invoke(window), window);
            _thumbs.Add((thumb, slot, Whole));
        }
        foreach (var g in groups)
        {
            var width = Math.Min(MaxThumbWidth, MaxThumbHeight * g.Aspect);
            var slot = new Border { Width = width, Height = width / g.Aspect, Margin = new Thickness(0, 4, 0, 0) };
            var any = false;
            foreach (var (w, part) in g.Parts)
            {
                if (DwmRegisterThumbnail(_hwnd, w.Handle, out var thumb) != 0) continue;
                _thumbs.Add((thumb, slot, part));
                any = true;
            }
            if (!any) continue;
            var group = g;
            AddCard(string.Join(" · ", g.Parts.Select(p => Short(p.Window.Title))), slot, () => GroupPicked?.Invoke(group));
        }
    }

    private void AddCard(string? text, FrameworkElement slot, Action picked, ApplicationWindow? window = null)
    {
        var title = new TextBlock
        {
            Text = text, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = MaxThumbWidth - (window is null ? 0 : CloseSize + 6),
            Foreground = (Brush)Application.Current.FindResource("TextPrimary"), VerticalAlignment = VerticalAlignment.Center,
        };
        var head = new DockPanel { MinHeight = CloseSize };
        Border? close = null;
        if (window is not null)
        {
            close = CloseButton(window);
            System.Windows.Controls.DockPanel.SetDock(close, System.Windows.Controls.Dock.Right);
            head.Children.Add(close);
        }
        head.Children.Add(title);
        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(slot);
        var card = new Border
        {
            Child = body, Padding = new Thickness(8, 6, 8, 8), CornerRadius = new CornerRadius(7),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = text,
        };
        card.MouseEnter += (_, _) =>
        {
            card.Background = Hover;
            if (close is not null) close.Opacity = 1;
        };
        card.MouseLeave += (_, _) =>
        {
            card.Background = Brushes.Transparent;
            if (close is not null) close.Opacity = 0;
        };
        card.MouseLeftButtonUp += (_, _) =>
        {
            picked();
            Dismiss();
        };
        if (window is not null)
        {
            card.MouseUp += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Middle) CloseRequested?.Invoke(window);
                else if (e.ChangedButton == MouseButton.Right) MenuRequested?.Invoke(card, window);
                else return;
                e.Handled = true;
            };
        }
        _cards.Children.Add(card);
        _debugCards.Add((card, close));
    }

    // Shown with the pointer on the card, as on the Windows taskbar. Above the thumbnail, which DWM draws over WPF.
    private Border CloseButton(ApplicationWindow window)
    {
        var button = new Border
        {
            Width = CloseSize, Height = CloseSize, CornerRadius = new CornerRadius(4), Margin = new Thickness(6, 0, 0, 0),
            Background = Brushes.Transparent, Opacity = 0, ToolTip = "Cerrar",
            Child = new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 9, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        button.MouseEnter += (_, _) => button.Background = CloseHover;
        button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseRequested?.Invoke(window);
        };
        return button;
    }

    /// <summary>Acts on the first card without the pointer: the events a real click raises (for verification).</summary>
    public void DebugClick(string what)
    {
        if (_debugCards.Count == 0) return;
        var (card, close) = _debugCards[0];
        if (what == "reveal")
        {
            if (close is not null) close.Opacity = 1;
            return;
        }
        var target = what == "close" ? close ?? card : card;
        var button = what switch { "right" => MouseButton.Right, "middle" => MouseButton.Middle, _ => MouseButton.Left };
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button) { RoutedEvent = Mouse.MouseUpEvent, Source = target });
    }

    /// <summary>Where each card and its close button are, in the window's device pixels (for the debug log).</summary>
    public string DebugLayout()
    {
        if (PresentationSource.FromVisual(this) is not { } source) return "";
        var toDevice = source.CompositionTarget!.TransformToDevice;
        string Center(FrameworkElement e)
        {
            var p = toDevice.Transform(e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), this));
            return $"{p.X:0},{p.Y:0}";
        }
        return string.Join(" ", _debugCards.Select(c => $"card={Center(c.Card)}" + (c.Close is null ? "" : $"/close={Center(c.Close)}")));
    }

    // "Documento - Word" -> "Documento": the app's name is the part every title repeats.
    private static string Short(string? title)
    {
        title ??= "";
        var cut = title.LastIndexOf(" - ", StringComparison.Ordinal);
        return cut > 0 ? title[..cut] : title;
    }

    // The thumbnails are drawn by DWM over the window, at the slots' places in device pixels.
    private void PlaceThumbs()
    {
        if (_hwnd == IntPtr.Zero || PresentationSource.FromVisual(this) is not { } source) return;
        var toDevice = source.CompositionTarget!.TransformToDevice;
        foreach (var (thumb, slot, part) in _thumbs)
        {
            if (!slot.IsLoaded) continue;
            var topLeft = toDevice.Transform(slot.TranslatePoint(new Point(slot.ActualWidth * part.Left, slot.ActualHeight * part.Top), this));
            var bottomRight = toDevice.Transform(slot.TranslatePoint(new Point(slot.ActualWidth * part.Right, slot.ActualHeight * part.Bottom), this));
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_SOURCECLIENTAREAONLY,
                rcDestination = new RECT((int)topLeft.X, (int)topLeft.Y, (int)bottomRight.X, (int)bottomRight.Y),
                opacity = (byte)Math.Round(255 * Math.Clamp(Opacity, 0, 1)),
                fVisible = true,
                fSourceClientAreaOnly = false,
            };
            DwmUpdateThumbnailProperties(thumb, ref props);
        }
    }

    // Window and thumbnails fade together (DWM draws the thumbnails apart from WPF's opacity).
    private void FadeTo(double to)
    {
        _fadeFrom = Opacity;
        _fadeTo = to;
        _fadeClock.Restart();
        if (_fading) return;
        _fading = true;
        CompositionTarget.Rendering += OnFadeFrame;
    }

    private void OnFadeFrame(object? sender, EventArgs e)
    {
        var t = Math.Clamp(_fadeClock.Elapsed.TotalMilliseconds / FadeTime.TotalMilliseconds, 0, 1);
        Opacity = _fadeFrom + (_fadeTo - _fadeFrom) * t;
        PlaceThumbs();
        if (t < 1) return;
        _fading = false;
        CompositionTarget.Rendering -= OnFadeFrame;
        if (_fadeTo == 0)
        {
            ClearThumbs();
            Hide();
        }
    }

    private void ClearThumbs()
    {
        foreach (var (thumb, _, _) in _thumbs) DwmUnregisterThumbnail(thumb);
        _thumbs.Clear();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_fading) CompositionTarget.Rendering -= OnFadeFrame;
        ClearThumbs();
        base.OnClosed(e);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private const int DWM_TNP_RECTDESTINATION = 0x1;
    private const int DWM_TNP_OPACITY = 0x4;
    private const int DWM_TNP_VISIBLE = 0x8;
    private const int DWM_TNP_SOURCECLIENTAREAONLY = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
        public RECT(int l, int t, int r, int b) => (Left, Top, Right, Bottom) = (l, t, r, b);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx, cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out SIZE size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref DWM_THUMBNAIL_PROPERTIES properties);
}
