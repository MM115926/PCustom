using System.Globalization;
using System.Text.RegularExpressions;
using PCustom.Core.Alarms;

namespace PCustom.Core.Shell;

/// <summary>Open-Meteo's WMO weather codes as a symbol and a word.</summary>
public static class WeatherCodes
{
    public static (string Symbol, string Text) Describe(int code, bool day) => code switch
    {
        0 => (day ? "☀" : "☾", "Despejado"),
        1 or 2 => (day ? "⛅" : "☾", "Poco nuboso"),
        3 => ("☁", "Nublado"),
        45 or 48 => ("≡", "Niebla"),
        >= 51 and <= 57 => ("☂", "Llovizna"),
        >= 61 and <= 67 or >= 80 and <= 82 => ("☂", "Lluvia"),
        >= 71 and <= 77 or 85 or 86 => ("❄", "Nieve"),
        >= 95 => ("⚡", "Tormenta"),
        _ => ("☁", "Nublado"),
    };
}

/// <summary>
/// A temperature worth a warning: over <see cref="HotAt"/> for <see cref="Sustain"/> (a short peak
/// is normal), once, until it has cooled below <see cref="CoolAt"/>.
/// </summary>
public sealed class HeatAlert
{
    public const int HotAt = 87;
    public const int CoolAt = 80;
    public static readonly TimeSpan Sustain = TimeSpan.FromSeconds(30);

    private DateTimeOffset? _hotSince;
    private bool _warned;

    public bool Next(int celsius, DateTimeOffset now)
    {
        if (celsius < CoolAt) _warned = false;
        if (celsius < HotAt)
        {
            _hotSince = null;
            return false;
        }
        _hotSince ??= now;
        if (_warned || now - _hotSince < Sustain) return false;
        _warned = true;
        return true;
    }
}

public static class Downloads
{
    private static readonly HashSet<string> Partial = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload", ".!ut",
    };

    /// <summary>A finished download, not a browser's file in progress nor a hidden helper file.</summary>
    public static bool IsFinished(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.StartsWith('.') || fileName.StartsWith("~$")) return false;
        if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return false;
        // Chrome's "Unconfirmed 123.crdownload" and Edge's are caught by the extension.
        return !Partial.Contains(Path.GetExtension(fileName));
    }
}

public static class NetFormat
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    /// <summary>"0 KB/s", "850 KB/s", "1,2 MB/s", "12 MB/s".</summary>
    public static string Rate(double bytesPerSecond)
    {
        var kb = Math.Max(0, bytesPerSecond) / 1024;
        if (kb < 1000) return $"{Math.Round(kb):0} KB/s";
        var mb = kb / 1024;
        return mb < 10 ? mb.ToString("0.0", Es) + " MB/s" : $"{Math.Round(mb):0} MB/s";
    }
}

public static class DiskSpace
{
    /// <summary>Less than a tenth of the drive left.</summary>
    public static bool IsLow(long free, long total) => total > 0 && free < total / 10;

    public static string Gigabytes(long bytes) =>
        (bytes / 1024d / 1024 / 1024).ToString("0.#", CultureInfo.GetCultureInfo("es-ES")) + " GB";
}

/// <summary>Synced lyrics (LRC): "[01:23.45] line".</summary>
public static class Lrc
{
    private static readonly Regex Stamp = new(@"\[(\d+):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.CultureInvariant);

    public static List<(TimeSpan At, string Text)> Parse(string? synced)
    {
        var lines = new List<(TimeSpan, string)>();
        if (string.IsNullOrWhiteSpace(synced)) return lines;
        foreach (var raw in synced.Split('\n'))
        {
            var stamps = Stamp.Matches(raw);
            if (stamps.Count == 0) continue;
            var text = Stamp.Replace(raw, "").Trim();
            foreach (Match m in stamps)
            {
                var fraction = m.Groups[3].Success ? m.Groups[3].Value.PadRight(3, '0')[..3] : "0";
                var at = new TimeSpan(0, 0, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                    int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(fraction, CultureInfo.InvariantCulture));
                lines.Add((at, text));
            }
        }
        return lines.OrderBy(l => l.Item1).ToList();
    }

    /// <summary>The line being sung at <paramref name="position"/>; -1 before the first.</summary>
    public static int IndexAt(IReadOnlyList<(TimeSpan At, string Text)> lines, TimeSpan position)
    {
        var index = -1;
        for (var i = 0; i < lines.Count && lines[i].At <= position; i++) index = i;
        return index;
    }
}

public static class NextAlarm
{
    public static readonly TimeSpan Horizon = TimeSpan.FromHours(12);

    /// <summary>
    /// The next alarm or timer for under the clock: "en 25 min" within the hour, "07:30" later
    /// today or tomorrow; null when nothing rings within <see cref="Horizon"/>.
    /// </summary>
    public static string? Describe(IEnumerable<AlarmItem> items, DateTimeOffset now)
    {
        var due = items.Where(a => a.Enabled && a.DueAt is { } at && at > now).Select(a => a.DueAt!.Value).DefaultIfEmpty().Min();
        if (due == default || due - now > Horizon) return null;
        var left = due - now;
        if (left < TimeSpan.FromHours(1)) return $"en {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min";
        return due.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
    }
}
