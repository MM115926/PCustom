using System.Globalization;

namespace PCustom.Core.Presentation;

public static class AvatarStyle
{
    public static string Initial(string name)
    {
        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString();
        }
        return "#";
    }

    // FNV-1a: string.GetHashCode is randomized per process, colors must be stable across runs.
    public static int PaletteIndex(string name, int paletteSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(paletteSize);
        uint h = 2166136261;
        foreach (var ch in name)
        {
            h ^= ch;
            h *= 16777619;
        }
        return (int)(h % (uint)paletteSize);
    }

    public static string TimeText(DateTimeOffset time, DateTimeOffset now)
    {
        var t = time.ToLocalTime();
        return t.Date == now.ToLocalTime().Date
            ? t.ToString("HH:mm", CultureInfo.InvariantCulture)
            : t.ToString("dd/MM", CultureInfo.InvariantCulture);
    }
}
