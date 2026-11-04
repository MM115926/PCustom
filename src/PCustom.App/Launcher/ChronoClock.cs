using PCustom.Core.Shell;

namespace PCustom.App.Launcher;

/// <summary>The one stopwatch, shared by the launcher (where it is driven) and the clock (where it shows).</summary>
internal static class ChronoClock
{
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    public static Chrono Current { get; } = new();

    /// <summary>Monotonic: changing the PC's time does not move the stopwatch.</summary>
    public static TimeSpan Now => Clock.Elapsed;

    /// <summary>Started, paused, lapped or reset.</summary>
    public static event Action? Changed;

    public static void Notify() => Changed?.Invoke();
}
