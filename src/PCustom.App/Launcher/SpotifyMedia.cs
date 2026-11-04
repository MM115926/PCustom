using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace PCustom.App.Launcher;

internal sealed record SpotifyState(string Title, string Artist, BitmapImage? Cover, bool IsPlaying,
    TimeSpan Position, TimeSpan Duration, bool CanSeek, DateTimeOffset PositionUpdatedAt);

/// <summary>
/// Spotify's playback, read and driven through the Windows media session (the same one the
/// volume flyout shows), so it works with the desktop app and the Microsoft Store version alike.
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
        var spotify = _manager.GetSessions()
            .FirstOrDefault(s => s.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase));
        if (spotify is not null && _session is not null && spotify.SourceAppUserModelId == _session.SourceAppUserModelId)
            return;
        Detach();
        _session = spotify;
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnSessionChanged;
            _session.PlaybackInfoChanged += OnSessionChanged;
            _session.TimelinePropertiesChanged += OnSessionChanged;
        }
        _ = RefreshAsync();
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
                timeline.LastUpdatedTime);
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
