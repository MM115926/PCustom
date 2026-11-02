using System.Globalization;

namespace PCustom.Core.Launcher;

public static class RelativeTime
{
    public static string Format(DateTimeOffset time, DateTimeOffset now)
    {
        var ago = now - time;
        if (ago < TimeSpan.FromMinutes(1)) return "ahora";
        if (ago < TimeSpan.FromHours(1)) return $"hace {(int)ago.TotalMinutes} min";
        if (ago < TimeSpan.FromHours(24) && time.ToLocalTime().Date == now.ToLocalTime().Date)
            return $"hace {(int)ago.TotalHours} h";
        var days = (now.ToLocalTime().Date - time.ToLocalTime().Date).Days;
        if (days <= 1) return "ayer";
        if (days < 7) return $"hace {days} días";
        return time.ToLocalTime().ToString("d MMM", CultureInfo.GetCultureInfo("es-ES"));
    }
}
