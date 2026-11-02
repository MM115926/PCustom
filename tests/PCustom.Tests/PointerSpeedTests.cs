using PCustom.Core.Shell;

namespace PCustom.Tests;

public class PointerSpeedTests
{
    private const double Rest = 0.75;

    [Fact]
    public void SameDisplacementOver16msIsFastButOver48msIsResting()
    {
        var fast = PointerSpeed.PxPerMs(20, TimeSpan.FromMilliseconds(16));
        var slow = PointerSpeed.PxPerMs(20, TimeSpan.FromMilliseconds(48));
        Assert.True(fast > Rest);
        Assert.True(slow <= Rest);
    }

    [Fact]
    public void ThresholdMatchesTwelveDipPer16ms() =>
        Assert.Equal(Rest, PointerSpeed.PxPerMs(12, TimeSpan.FromMilliseconds(16)), 9);

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void NonPositiveElapsedDoesNotDivideByZero(double ms)
    {
        Assert.Equal(0, PointerSpeed.PxPerMs(0, TimeSpan.FromMilliseconds(ms)));
        Assert.True(double.IsFinite(PointerSpeed.PxPerMs(10, TimeSpan.FromMilliseconds(ms))));
    }
}
