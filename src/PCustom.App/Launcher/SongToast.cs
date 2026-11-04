using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PCustom.App.Interop;

namespace PCustom.App.Launcher;

/// <summary>
/// The song that just started, in the bottom-left corner for a few seconds: cover, title and artist.
/// One window, reused for each song; it never takes the focus from what the user is doing.
/// </summary>
internal sealed class SongToast : Window
{
    private static readonly TimeSpan Life = TimeSpan.FromSeconds(5);
    private static readonly Brush Fill = Frozen(Color.FromArgb(0xF0, 0x20, 0x20, 0x24));
    private static readonly Brush Edge = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly Brush NoCover = Frozen(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
    private const double Margin_ = 12;

    /// <summary>Switched in the settings.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>"Ver letra" was clicked.</summary>
    public event Action? LyricsRequested;

    private readonly DispatcherTimer _life = new() { Interval = Life };
    private readonly Image _cover = new() { Width = 56, Height = 56, Stretch = Stretch.UniformToFill };
    private readonly TextBlock _title = new()
    {
        FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
    };
    private readonly TextBlock _artist = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _status = new() { FontSize = 10.5, FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI Variable Text, Segoe UI") };
    private readonly TranslateTransform _slide = new();
    private bool _leaving;

    public SongToast()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;

        _title.Foreground = (Brush)Application.Current.FindResource("TextPrimary");
        _artist.Foreground = (Brush)Application.Current.FindResource("TextSubtle");
        _status.Foreground = (Brush)Application.Current.FindResource("TextSubtle");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Width = 220 };
        text.Children.Add(_status);
        text.Children.Add(_title);
        text.Children.Add(_artist);
        var lyrics = new Button
        {
            Style = (Style)Application.Current.FindResource("LinkButton"), Content = "Ver letra",
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0), FontSize = 11.5,
        };
        lyrics.Click += (_, _) =>
        {
            LyricsRequested?.Invoke();
            Leave();
        };
        text.Children.Add(lyrics);
        var art = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(6), Background = NoCover, ClipToBounds = true,
            Child = _cover,
        };
        art.Clip = new RectangleGeometry(new Rect(0, 0, 56, 56), 6, 6);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(art);
        row.Children.Add(text);
        Content = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10), Margin = new Thickness(Margin_),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45 },
            RenderTransform = _slide,
            Child = row,
        };
        Cursor = System.Windows.Input.Cursors.Hand;
        MouseLeftButtonUp += (_, _) => Leave();
        _life.Tick += (_, _) => Leave();
        SourceInitialized += (_, _) =>
        {
            // Not activatable and kept out of Alt+Tab: a click must not pull the focus from the game or text.
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        };
    }

    /// <param name="status">"⏸ En pausa" or "▶ Reproduciendo" when only the playing state changed; null for a new song.</param>
    public void Present(string title, string artist, BitmapSource? cover, string? status = null)
    {
        _status.Text = status ?? "";
        _status.Visibility = status is null ? Visibility.Collapsed : Visibility.Visible;
        _title.Text = title;
        _artist.Text = artist;
        _artist.Visibility = string.IsNullOrWhiteSpace(artist) ? Visibility.Collapsed : Visibility.Visible;
        _cover.Source = cover;
        _leaving = false;
        _life.Stop();
        _life.Start();
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Left;
        Top = area.Bottom - ActualHeight;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        _slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-24, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    /// <summary>The cover often arrives after the title: fills it in while the same song is shown.</summary>
    public void UpdateCover(BitmapSource? cover)
    {
        if (IsVisible && !_leaving && cover is not null) _cover.Source = cover;
    }

    public string? ShownTitle => IsVisible && !_leaving ? _title.Text : null;

    private void Leave()
    {
        if (_leaving || !IsVisible) return;
        _leaving = true;
        _life.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) =>
        {
            if (_leaving) Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
