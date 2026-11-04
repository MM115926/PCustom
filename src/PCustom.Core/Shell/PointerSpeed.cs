namespace PCustom.Core.Shell;

public static class PointerSpeed
{
    private const double MinElapsedMs = 1;

    /// <summary>
    /// Pointer speed in px per ms. Elapsed time is floored at 1 ms so a zero or negative interval
    /// (two samples in the same clock tick) neither divides by zero nor reads as infinitely fast
    /// for a stationary pointer.
    /// </summary>
    public static double PxPerMs(double displacementPx, TimeSpan elapsed) =>
        displacementPx / Math.Max(elapsed.TotalMilliseconds, MinElapsedMs);
}
