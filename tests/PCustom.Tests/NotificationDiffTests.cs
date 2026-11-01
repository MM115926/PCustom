using PCustom.Core.Notifications;

namespace PCustom.Tests;

public class NotificationDiffTests
{
    [Fact]
    public void Detects_added_and_removed_ids()
    {
        var r = NotificationDiff.Compute(new uint[] { 1, 2, 3 }, new uint[] { 2, 3, 4, 5 });
        Assert.Equal(new uint[] { 4, 5 }, r.Added);
        Assert.Equal(new uint[] { 1 }, r.Removed);
    }

    [Fact]
    public void Identical_sets_produce_no_changes()
    {
        var r = NotificationDiff.Compute(new uint[] { 7, 8 }, new uint[] { 8, 7 });
        Assert.Empty(r.Added);
        Assert.Empty(r.Removed);
    }

    [Fact]
    public void Empty_previous_means_everything_added()
    {
        var r = NotificationDiff.Compute(Array.Empty<uint>(), new uint[] { 1, 1, 2 });
        Assert.Equal(new uint[] { 1, 2 }, r.Added);
        Assert.Empty(r.Removed);
    }
}
