using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Shell;

namespace PCustom.App.Launcher;

/// <summary>
/// The lyrics of the song playing in Spotify, bottom-left, from LRCLIB (free, open). Synced lyrics
/// follow the song line by line; plain ones show whole. It follows song changes while open.
/// </summary>
internal sealed class LyricsWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly Dictionary<string, (List<(TimeSpan At, string Text)> Synced, string? Plain)> Cache = new();
    private static readonly Duration Fade = TimeSpan.FromMilliseconds(200);
    private static readonly Brush Fill = Frozen(Color.FromArgb(0xF0, 0x20, 0x20, 0x24));
    private static readonly Brush Edge = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    private readonly SpotifyMedia _spotify;
    private readonly PCustom.Core.Settings.LauncherSettings _settings;
    private readonly Action _save;
    private readonly Button _pin;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly TextBlock _song = new() { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _before = Line(13, 0.45);
    private readonly TextBlock _now = Line(16, 1);
    private readonly TextBlock _after = Line(13, 0.45);
    private readonly StackPanel _syncedView = new();
    private readonly TextBlock _plain = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
    private readonly ScrollViewer _plainView;
    private List<(TimeSpan At, string Text)> _lines = new();
    private string? _songKey;
    private int _index = -2;
    private bool _leaving;

    public LyricsWindow(SpotifyMedia spotify, PCustom.Core.Settings.LauncherSettings settings, Action save)
    {
        _spotify = spotify;
        _settings = settings;
        _save = save;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = settings.LyricsOnTop;
        SizeToContent = SizeToContent.Height;
        Width = 380;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Http.DefaultRequestHeaders.UserAgent.TryParseAdd("PCustom/1.0");

        _song.Foreground = (Brush)Application.Current.FindResource("TextSubtle");
        foreach (var t in new[] { _before, _now, _after, _plain }) t.Foreground = (Brush)Application.Current.FindResource("TextPrimary");
        _syncedView.Children.Add(_before);
        _syncedView.Children.Add(_now);
        _syncedView.Children.Add(_after);
        _plainView = new ScrollViewer { MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _plain, Visibility = Visibility.Collapsed };

        var close = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButton"), Content = "", FontSize = 10,
            ToolTip = "Cerrar", VerticalAlignment = VerticalAlignment.Center,
        };
        close.Click += (_, _) => Leave();
        _pin = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButton"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
        };
        _pin.Click += (_, _) =>
        {
            _settings.LyricsOnTop = !_settings.LyricsOnTop;
            Topmost = _settings.LyricsOnTop;
            ShowPin();
            _save();
        };
        ShowPin();
        // Dragged by its header, anywhere; the spot is kept.
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.SizeAll };
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindButton(d)) return;
            DragMove();
            _settings.LyricsLeft = Left;
            _settings.LyricsTop = Top;
            _save();
        };
        DockPanel.SetDock(close, System.Windows.Controls.Dock.Right);
        DockPanel.SetDock(_pin, System.Windows.Controls.Dock.Right);
        header.Children.Add(close);
        header.Children.Add(_pin);
        header.Children.Add(_song);

        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(_syncedView);
        body.Children.Add(_plainView);
        Content = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 10, 14), Margin = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45 },
            Child = body,
        };
        _clock.Tick += (_, _) => Follow();
        SizeChanged += (_, _) =>
        {
            if (_settings.LyricsLeft is null) Place();
        };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        };
    }

    public void Present()
    {
        _leaving = false;
        _songKey = null;
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        Place();
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, Fade));
        _clock.Start();
        Follow();
    }

    private void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        _clock.Stop();
        var fade = new DoubleAnimation(0, Fade);
        fade.Completed += (_, _) =>
        {
            if (_leaving) Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    // Where it was left, if that is still on a screen; else above the song pop-up's corner.
    private void Place()
    {
        if (_settings.LyricsLeft is { } left && _settings.LyricsTop is { } top
            && left > SystemParameters.VirtualScreenLeft - Width / 2
            && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60
            && top > SystemParameters.VirtualScreenTop - 10
            && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60)
        {
            Left = left;
            Top = top;
            return;
        }
        var area = SystemParameters.WorkArea;
        Left = area.Left;
        Top = area.Bottom - ActualHeight - 96;
    }

    private void ShowPin()
    {
        _pin.Content = _settings.LyricsOnTop ? "" : "";
        _pin.ToolTip = _settings.LyricsOnTop ? "Siempre encima (pulsa para soltar)" : "Mantener siempre encima";
        _pin.Opacity = _settings.LyricsOnTop ? 1 : 0.6;
    }

    private static bool FindButton(DependencyObject d)
    {
        for (var e = d; e is not null; e = VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e))
        {
            if (e is Button) return true;
            if (e is Window) return false;
        }
        return false;
    }

    private void Follow()
    {
        var state = _spotify.State;
        if (state is null)
        {
            Show(null, "Spotify no está sonando.");
            return;
        }
        var key = $"{state.Artist}\n{state.Title}";
        if (key != _songKey)
        {
            _songKey = key;
            _song.Text = string.IsNullOrWhiteSpace(state.Artist) ? state.Title : $"{state.Title} · {state.Artist}";
            _lines = new();
            _index = -2;
            Show(null, "Buscando la letra…");
            _ = Load(key, state.Artist, state.Title, state.Duration);
            return;
        }
        if (_lines.Count == 0) return;
        var position = state.Position + (state.IsPlaying ? DateTimeOffset.Now - state.PositionUpdatedAt : TimeSpan.Zero);
        var index = Lrc.IndexAt(_lines, position);
        if (index == _index) return;
        _index = index;
        _before.Text = index > 0 ? _lines[index - 1].Text : "";
        _after.Text = index + 1 < _lines.Count ? _lines[index + 1].Text : "";
        _now.Text = index >= 0 ? _lines[index].Text : "♪";
        if (_now.Text.Length == 0) _now.Text = "♪";
        _now.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, Fade));
    }

    private void Show(List<(TimeSpan At, string Text)>? synced, string? plain)
    {
        if (synced is { Count: > 0 })
        {
            _lines = synced;
            _syncedView.Visibility = Visibility.Visible;
            _plainView.Visibility = Visibility.Collapsed;
            return;
        }
        _syncedView.Visibility = Visibility.Collapsed;
        _plainView.Visibility = Visibility.Visible;
        _plain.Text = plain ?? "";
        _plainView.ScrollToTop();
    }

    private async Task Load(string key, string artist, string title, TimeSpan duration)
    {
        if (!Cache.TryGetValue(key, out var found))
        {
            found = await Fetch(artist, title, duration);
            Cache[key] = found;
        }
        if (key != _songKey) return;
        if (found.Synced.Count > 0) Show(found.Synced, null);
        else Show(null, found.Plain ?? "No hay letra para esta canción.");
    }

    private static async Task<(List<(TimeSpan, string)>, string?)> Fetch(string artist, string title, TimeSpan duration)
    {
        try
        {
            var query = $"artist_name={Uri.EscapeDataString(artist)}&track_name={Uri.EscapeDataString(title)}"
                        + (duration > TimeSpan.Zero ? $"&duration={(int)Math.Round(duration.TotalSeconds)}" : "");
            using var response = await Http.GetAsync("https://lrclib.net/api/get?" + query);
            JsonElement? hit = null;
            JsonDocument? doc = null;
            if (response.IsSuccessStatusCode)
            {
                doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                hit = doc.RootElement;
            }
            else
            {
                // No exact match (another album, a slightly different length): the best search hit.
                doc = JsonDocument.Parse(await Http.GetStringAsync(
                    $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}"));
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                    hit = doc.RootElement[0];
            }
            using (doc)
            {
                if (hit is not { } h) return (new(), null);
                var synced = h.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                var plain = h.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                return (Lrc.Parse(synced), plain);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            Log.Info($"lyrics: not available ({ex.GetType().Name})");
            return (new(), "No se pudo cargar la letra.");
        }
    }

    private static TextBlock Line(double size, double opacity) => new()
    {
        FontSize = size, Opacity = opacity, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2),
        FontWeight = size > 14 ? FontWeights.SemiBold : FontWeights.Normal,
    };

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
