using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace PCustom.App.Launcher;

internal sealed record SpotifyState(string Title, string Artist, BitmapImage? Cover, bool IsPlaying,
    TimeSpan Position, TimeSpan Duration, bool CanSeek, DateTimeOffset PositionUpdatedAt, string Source = "", Color? Ambient = null);

/// <summary>
/// The music playing, read and driven through the Windows media sessions (the ones the volume
/// flyout shows): Spotify, a browser tab, any player that tells Windows what it plays. The one
/// playing wins; with none playing it keeps the last one, else Windows' current session.
/// </summary>
internal sealed class SpotifyMedia : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private BitmapImage? _cover;
    private string? _coverKey;
    private bool _disposed;

    public SpotifyMedia(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>Raised on the UI thread whenever the song, the play state or the position changes.</summary>
    public event Action? Changed;

    /// <summary>Null while Spotify is not playing anything Windows knows of (closed, or never started).</summary>
    public SpotifyState? State { get; private set; }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += (_, _) => Post(Attach);
            _manager.CurrentSessionChanged += (_, _) => Post(Attach);
            Attach();
        }
        catch (Exception ex)
        {
            Log.Error("spotify: media sessions", ex);
        }
    }

    public async void PlayPause() => await Try(s => s.TryTogglePlayPauseAsync().AsTask(), "play/pause");

    public async void Next() => await Try(s => s.TrySkipNextAsync().AsTask(), "next");

    public async void Previous() => await Try(s => s.TrySkipPreviousAsync().AsTask(), "previous");

    public async void Seek(TimeSpan position) =>
        await Try(s => s.TryChangePlaybackPositionAsync(position.Ticks).AsTask(), "seek");

    public void Dispose()
    {
        _disposed = true;
        Detach();
    }

    private void Attach()
    {
        if (_disposed || _manager is null) return;
        var chosen = Pick(_manager.GetSessions().ToList());
        WatchOthers();
        if (chosen is not null && _session is not null && chosen.SourceAppUserModelId == _session.SourceAppUserModelId)
            return;
        Detach();
        _session = chosen;
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnSessionChanged;
            _session.PlaybackInfoChanged += OnSessionChanged;
            _session.TimelinePropertiesChanged += OnSessionChanged;
        }
        _ = RefreshAsync();
    }

    private GlobalSystemMediaTransportControlsSession? Pick(List<GlobalSystemMediaTransportControlsSession> sessions)
    {
        static bool Playing(GlobalSystemMediaTransportControlsSession s)
        {
            try
            {
                return s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            }
            catch (Exception)
            {
                return false;
            }
        }
        // Keep the attached one while it plays; else the first playing; else the attached one; else Windows' pick.
        var attached = _session is null ? null : sessions.FirstOrDefault(s => s.SourceAppUserModelId == _session.SourceAppUserModelId);
        if (attached is not null && Playing(attached)) return attached;
        return sessions.FirstOrDefault(Playing) ?? attached ?? _manager?.GetCurrentSession() ?? sessions.FirstOrDefault();
    }

    // Another player starting to play takes over: every session's play state is watched.
    private readonly List<GlobalSystemMediaTransportControlsSession> _watched = new();

    private void WatchOthers()
    {
        foreach (var s in _watched) s.PlaybackInfoChanged -= OnAnyPlayback;
        _watched.Clear();
        if (_manager is null) return;
        foreach (var s in _manager.GetSessions())
        {
            s.PlaybackInfoChanged += OnAnyPlayback;
            _watched.Add(s);
        }
    }

    private void OnAnyPlayback(GlobalSystemMediaTransportControlsSession sender, object args) => Post(Attach);

    /// <summary>A readable name for the app behind a session ("Spotify", "Chrome"…).</summary>
    public static string SourceName(string aumid)
    {
        var id = aumid;
        var bang = id.IndexOf('!');
        if (bang >= 0) id = id[(bang + 1)..];
        id = Path.GetFileNameWithoutExtension(id.Split('\\').Last());
        var lower = id.ToLowerInvariant();
        return lower switch
        {
            var s when s.Contains("spotify") => "Spotify",
            var s when s.Contains("chrome") => "Chrome",
            var s when s.Contains("msedge") || s == "microsoftedge" => "Edge",
            var s when s.Contains("firefox") || s == "308046b0af4a39cb" => "Firefox",
            var s when s.Contains("opera") => "Opera",
            var s when s.Contains("brave") => "Brave",
            var s when s.Contains("vlc") => "VLC",
            var s when s.Contains("zunemusic") || s.Contains("zune") => "Reproductor multimedia",
            var s when s.Contains("applemusic") || s.Contains("apple") => "Apple Music",
            var s when s.Contains("deezer") => "Deezer",
            var s when s.Contains("tidal") => "TIDAL",
            var s when s.Contains("youtube") => "YouTube Music",
            _ => id.Length > 0 ? char.ToUpperInvariant(id[0]) + id[1..] : "Música",
        };
    }

    // The cover's average colour, brightened a little, for the progress bar.
    private static Color? AmbientOf(BitmapSource? cover)
    {
        if (cover is null) return null;
        try
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(cover, new ScaleTransform(8.0 / cover.PixelWidth, 8.0 / cover.PixelHeight)),
                PixelFormats.Bgra32, null, 0);
            var pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
            small.CopyPixels(pixels, small.PixelWidth * 4, 0);
            double r = 0, g = 0, b = 0, n = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var max = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
                var min = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
                var weight = 1 + (max - min) / 32.0;
                b += pixels[i] * weight;
                g += pixels[i + 1] * weight;
                r += pixels[i + 2] * weight;
                n += weight;
            }
            if (n == 0) return null;
            var c = Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
            var top = Math.Max(c.R, Math.Max(c.G, c.B));
            if (top < 40) return null;
            var lift = Math.Min(2.2, 210.0 / top);
            return Color.FromRgb((byte)Math.Min(255, c.R * lift), (byte)Math.Min(255, c.G * lift), (byte)Math.Min(255, c.B * lift));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private void Detach()
    {
        if (_session is null) return;
        _session.MediaPropertiesChanged -= OnSessionChanged;
        _session.PlaybackInfoChanged -= OnSessionChanged;
        _session.TimelinePropertiesChanged -= OnSessionChanged;
        _session = null;
    }

    // WinRT raises these on a pool thread.
    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args) =>
        Post(() => _ = RefreshAsync());

    private void Post(Action action) => _dispatcher.BeginInvoke(action);

    private async Task RefreshAsync()
    {
        var session = _session;
        if (session is null)
        {
            State = null;
            Changed?.Invoke();
            return;
        }
        try
        {
            var media = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            if (session != _session) return;
            var key = $"{media.Title}|{media.Artist}|{media.AlbumTitle}";
            if (key != _coverKey)
            {
                _cover = await LoadCoverAsync(media.Thumbnail);
                // No cover yet (it often follows the title): the next event of this song tries again.
                _coverKey = _cover is null ? null : key;
            }
            var duration = timeline.EndTime - timeline.StartTime;
            State = new SpotifyState(
                media.Title ?? "",
                media.Artist ?? "",
                _cover,
                playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                timeline.Position - timeline.StartTime,
                duration > TimeSpan.Zero ? duration : TimeSpan.Zero,
                playback.Controls.IsPlaybackPositionEnabled && duration > TimeSpan.Zero,
                timeline.LastUpdatedTime,
                SourceName(session.SourceAppUserModelId),
                AmbientOf(_cover));
        }
        catch (Exception ex)
        {
            // The session can vanish between the event and the read (Spotify closing).
            Log.Error("spotify: refresh", ex);
            State = null;
        }
        Changed?.Invoke();
    }

    private static async Task<BitmapImage?> LoadCoverAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null) return null;
        try
        {
            using var winrt = await thumbnail.OpenReadAsync();
            using var stream = winrt.AsStreamForRead();
            var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            memory.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 128;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Log.Error("spotify: cover", ex);
            return null;
        }
    }

    private async Task Try(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command, string what)
    {
        var session = _session;
        if (session is null) return;
        try
        {
            if (!await command(session)) Log.Info($"spotify: {what} refused");
        }
        catch (Exception ex)
        {
            Log.Error($"spotify: {what}", ex);
        }
    }
}
