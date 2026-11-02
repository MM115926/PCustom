using PCustom.Core.Dock;

namespace PCustom.Tests;

public class TrayWindowWatchTests
{
    [Fact]
    public void A_live_tray_window_stays_alive()
    {
        var w = new TrayWindowWatch();
        Assert.Equal(TrayCheck.Alive, w.Check(trackedAlive: true, replacementExists: false));
        Assert.Equal(TrayCheck.Alive, w.Check(trackedAlive: true, replacementExists: false));
    }

    [Fact]
    public void A_recreated_tray_window_is_adopted_not_lost()
    {
        var w = new TrayWindowWatch();
        Assert.Equal(TrayCheck.Adopt, w.Check(trackedAlive: false, replacementExists: true));
    }

    [Fact]
    public void One_miss_waits_and_the_second_consecutive_miss_is_lost()
    {
        var w = new TrayWindowWatch();
        Assert.Equal(TrayCheck.Waiting, w.Check(trackedAlive: false, replacementExists: false));
        Assert.Equal(TrayCheck.Lost, w.Check(trackedAlive: false, replacementExists: false));
    }

    [Fact]
    public void A_window_found_between_misses_resets_the_count()
    {
        var w = new TrayWindowWatch();
        Assert.Equal(TrayCheck.Waiting, w.Check(false, false));
        Assert.Equal(TrayCheck.Adopt, w.Check(false, true));
        Assert.Equal(TrayCheck.Waiting, w.Check(false, false));
        Assert.Equal(TrayCheck.Alive, w.Check(true, false));
        Assert.Equal(TrayCheck.Waiting, w.Check(false, false));
        Assert.Equal(TrayCheck.Lost, w.Check(false, false));
    }

    [Fact]
    public void Lost_stays_lost()
    {
        var w = new TrayWindowWatch();
        w.Check(false, false);
        w.Check(false, false);
        Assert.Equal(TrayCheck.Lost, w.Check(false, false));
    }
}
