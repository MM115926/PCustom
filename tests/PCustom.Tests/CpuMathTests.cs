using PCustom.Core.Sys;

namespace PCustom.Tests;

public class CpuMathTests
{
    [Fact]
    public void Usage_is_busy_fraction_of_total()
    {
        // kernel time includes idle time: total = dKernel + dUser = 100, idle = 25 -> 75%.
        Assert.Equal(0.75, CpuMath.Usage(0, 0, 0, 25, 60, 40), 3);
    }

    [Fact]
    public void Zero_elapsed_returns_zero()
    {
        Assert.Equal(0, CpuMath.Usage(10, 10, 10, 10, 10, 10));
    }
}
