namespace PCustom.Core.Sys;

public static class CpuMath
{
    /// <summary>GetSystemTimes deltas. Kernel time already includes idle time.</summary>
    public static double Usage(ulong idle0, ulong kernel0, ulong user0, ulong idle1, ulong kernel1, ulong user1)
    {
        var idle = idle1 - idle0;
        var total = (kernel1 - kernel0) + (user1 - user0);
        if (total == 0) return 0;
        return Math.Clamp(1.0 - (double)idle / total, 0, 1);
    }
}
