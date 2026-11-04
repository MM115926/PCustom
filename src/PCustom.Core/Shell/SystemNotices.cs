namespace PCustom.Core.Shell;

public enum BatteryNotice
{
    None,
    PluggedIn,
    Unplugged,
    Low,
    Full,
}

/// <summary>
/// Decides when the battery is worth a pop-up: the charger plugged in or out, low once per
/// discharge, full once per charge. Laptops that stop charging early (battery care at 80 %) count
/// as full when they stop.
/// </summary>
public sealed class BatteryAlerts
{
    public const int LowAt = 20;
    public const int CareLimit = 80;
    private const int Hysteresis = 5;

    private bool? _plugged;
    private bool _lowShown;
    private bool _fullShown;

    public BatteryNotice Next(bool plugged, bool charging, int percent)
    {
        var full = plugged && (percent >= 100 || (!charging && percent >= CareLimit));
        if (_plugged is null)
        {
            // What PCustom finds at start is no news.
            _plugged = plugged;
            _lowShown = !plugged && percent <= LowAt;
            _fullShown = full;
            return BatteryNotice.None;
        }
        if (plugged != _plugged)
        {
            _plugged = plugged;
            if (plugged) _lowShown = false;
            else _fullShown = false;
            // Plugged in already full: the next "full" would only repeat it.
            if (plugged) _fullShown = full;
            return plugged ? BatteryNotice.PluggedIn : BatteryNotice.Unplugged;
        }
        if (!plugged)
        {
            if (percent > LowAt + Hysteresis) _lowShown = false;
            if (percent <= LowAt && !_lowShown)
            {
                _lowShown = true;
                return BatteryNotice.Low;
            }
            return BatteryNotice.None;
        }
        if (percent < CareLimit - Hysteresis) _fullShown = false;
        if (full && !_fullShown)
        {
            _fullShown = true;
            return BatteryNotice.Full;
        }
        return BatteryNotice.None;
    }

    /// <summary>"2 h 05 min" left, or null while Windows does not know yet.</summary>
    public static string? TimeLeft(int seconds)
    {
        if (seconds <= 0) return null;
        var minutes = seconds / 60;
        return minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60:00} min";
    }
}

/// <summary>What the network pop-up says: the network joined, or that the internet is gone.</summary>
public sealed record NetworkState(bool Connected, bool Internet, bool Wifi, string? Name);

public static class NetworkNotices
{
    /// <summary>A pop-up only when the network or the internet access changes; null otherwise.</summary>
    public static (string Title, string? Detail, bool Bad)? Describe(NetworkState? before, NetworkState now)
    {
        if (before is null || before == now) return null;
        if (!now.Connected) return ("Sin conexión", before.Name is { } n ? $"Desconectado de {n}" : null, true);
        if (!now.Internet) return ("Sin internet", now.Name, true);
        var kind = now.Wifi ? "Wi-Fi" : "Ethernet";
        if (before.Connected && before.Internet && before.Name == now.Name && before.Wifi == now.Wifi) return null;
        var title = before.Connected && !before.Internet && before.Name == now.Name ? "Internet de nuevo" : $"Conectado a {kind}";
        return (title, now.Name, false);
    }
}
