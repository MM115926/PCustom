using System.Globalization;

namespace PCustom.Core.Dock;

/// <summary>Clock texts, fixed formats independent of the current culture.</summary>
public static class DockText
{
    public static string Time(DateTime t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Date(DateTime t) => t.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>Delay until the next minute boundary, so the clock flips on time.</summary>
    public static TimeSpan UntilNextMinute(DateTime now) =>
        TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond);
}
