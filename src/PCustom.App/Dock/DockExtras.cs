using System.Globalization;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Shell;

namespace PCustom.App.Dock;

/// <summary>
/// Ping and network speed for the dock. Measured only while some dock is on screen: each shown dock
/// holds it, the last one hidden stops it.
/// </summary>
internal static class NetStats
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private static readonly Ping Pinger = new();
    private static int _holders;
    private static long _received;
    private static long _sent;
    private static DateTime _at;
    private static bool _pinging;
    private static int _tick;

    static NetStats() => Timer.Tick += async (_, _) => await Tick();

    /// <summary>"↓ 1,2 MB/s  ↑ 40 KB/s".</summary>
    public static string Speed { get; private set; } = "";

    /// <summary>Milliseconds to the internet, null without an answer.</summary>
    public static long? PingMs { get; private set; }

    /// <summary>Raised on the UI thread after each measure.</summary>
    public static event Action? Changed;

    public static void Hold()
    {
        if (_holders++ > 0) return;
        _at = default;
        Timer.Start();
        _ = Tick();
    }

    public static void Release()
    {
        if (_holders == 0 || --_holders > 0) return;
        Timer.Stop();
    }

    private static async Task Tick()
    {
        ReadSpeed();
        // A ping every other second is plenty and keeps the traffic negligible.
        if (_tick++ % 2 == 0 && !_pinging)
        {
            _pinging = true;
            try
            {
                var reply = await Pinger.SendPingAsync("1.1.1.1", 1000);
                PingMs = reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
            }
            catch (Exception ex) when (ex is PingException or InvalidOperationException)
            {
                PingMs = null;
            }
            finally
            {
                _pinging = false;
            }
        }
        Changed?.Invoke();
    }

    private static void ReadSpeed()
    {
        long received = 0, sent = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up
                    || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                var s = n.GetIPStatistics();
                received += s.BytesReceived;
                sent += s.BytesSent;
            }
        }
        catch (NetworkInformationException ex)
        {
            Log.Error("dock: network statistics", ex);
            return;
        }
        var now = DateTime.UtcNow;
        if (_at != default)
        {
            var seconds = Math.Max(0.2, (now - _at).TotalSeconds);
            Speed = $"↓ {NetFormat.Rate(Math.Max(0, received - _received) / seconds)}  ↑ {NetFormat.Rate(Math.Max(0, sent - _sent) / seconds)}";
        }
        (_received, _sent, _at) = (received, sent, now);
    }
}

/// <summary>
/// The weather where the PC is, from Open-Meteo (free, no account). Windows' location is often off,
/// so the place comes from the internet address (approximate, the nearest town).
/// </summary>
internal static class WeatherNow
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMinutes(20) };
    private static (double Lat, double Lon, string City)? _place;
    private static bool _on;

    static WeatherNow()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("PCustom/1.0");
        Timer.Tick += async (_, _) => await Refresh();
    }

    /// <summary>"☀ 15°", empty until known.</summary>
    public static string Text { get; private set; } = "";

    /// <summary>"Despejado · Cambrils".</summary>
    public static string Detail { get; private set; } = "";

    public static event Action? Changed;

    public static void SetEnabled(bool on)
    {
        if (on == _on) return;
        _on = on;
        if (on)
        {
            Timer.Start();
            _ = Refresh();
        }
        else
        {
            Timer.Stop();
            Text = Detail = "";
            Changed?.Invoke();
        }
    }

    private static async Task Refresh()
    {
        try
        {
            _place ??= await Place();
            if (_place is not { } p) return;
            var url = string.Create(CultureInfo.InvariantCulture,
                $"https://api.open-meteo.com/v1/forecast?latitude={p.Lat:0.###}&longitude={p.Lon:0.###}&current=temperature_2m,weather_code,is_day");
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var current = doc.RootElement.GetProperty("current");
            var temp = current.GetProperty("temperature_2m").GetDouble();
            var (symbol, text) = WeatherCodes.Describe(current.GetProperty("weather_code").GetInt32(),
                current.GetProperty("is_day").GetInt32() == 1);
            if (!_on) return;
            Text = $"{symbol} {Math.Round(temp):0}°";
            Detail = string.IsNullOrEmpty(p.City) ? text : $"{text} · {p.City}";
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                       or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            Log.Info($"weather: not available ({ex.GetType().Name})");
        }
    }

    private static async Task<(double, double, string)?> Place()
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://get.geojs.io/v1/ip/geo.json"));
        var r = doc.RootElement;
        if (!double.TryParse(r.GetProperty("latitude").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(r.GetProperty("longitude").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
            return null;
        var city = r.TryGetProperty("city", out var c) ? c.GetString() ?? "" : "";
        Log.Info("weather: place found");
        return (lat, lon, city);
    }
}
