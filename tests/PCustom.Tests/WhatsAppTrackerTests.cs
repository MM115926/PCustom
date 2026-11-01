using PCustom.Core.Notifications;

namespace PCustom.Tests;

public class WhatsAppTrackerTests
{
    private const string Wa = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm";
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 20, 0, 0, TimeSpan.Zero);

    private static RawToast Toast(uint id, string family, string title, int minute) =>
        new(id, family, new[] { title, "hola" }, T0.AddMinutes(minute));

    [Fact]
    public void First_apply_loads_existing_messages_without_new_count()
    {
        var t = new WhatsAppTracker();
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(2, Wa, "B", 2) });
        Assert.True(u.Changed);
        Assert.Equal(0, u.NewMessages);
        Assert.Equal(new[] { "B", "A" }, t.Messages.Select(m => m.Title));
    }

    [Fact]
    public void Later_additions_count_as_new_and_go_on_top()
    {
        var t = new WhatsAppTracker();
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(3, Wa, "C", 5) });
        Assert.Equal(1, u.NewMessages);
        Assert.Equal("C", t.Messages[0].Title);
    }

    [Fact]
    public void Removed_from_action_center_disappears()
    {
        var t = new WhatsAppTracker();
        t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(2, Wa, "B", 2) });
        var u = t.Apply(new[] { Toast(2, Wa, "B", 2) });
        Assert.True(u.Changed);
        Assert.Equal(0, u.NewMessages);
        Assert.Single(t.Messages);
        Assert.Equal("B", t.Messages[0].Title);
    }

    [Fact]
    public void Other_apps_are_ignored()
    {
        var t = new WhatsAppTracker();
        t.Apply(Array.Empty<RawToast>());
        var u = t.Apply(new[] { Toast(9, "Microsoft.Outlook_8wekyb3d8bbwe", "Mail", 1) });
        Assert.False(u.Changed);
        Assert.Empty(t.Messages);
    }

    [Fact]
    public void No_change_when_same_set()
    {
        var t = new WhatsAppTracker();
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1) });
        Assert.False(u.Changed);
        Assert.Equal(0, u.NewMessages);
    }

    [Fact]
    public void Duplicate_ids_in_one_snapshot_yield_one_message()
    {
        var t = new WhatsAppTracker();
        t.Apply(Array.Empty<RawToast>());
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(1, Wa, "A", 1) });
        Assert.Single(t.Messages);
        Assert.Equal(1, u.NewMessages);
    }

    [Fact]
    public void Unreadable_toasts_do_not_count_as_new()
    {
        var t = new WhatsAppTracker();
        t.Apply(Array.Empty<RawToast>());
        var u = t.Apply(new[] { new RawToast(5, Wa, new[] { " ", "" }, T0) });
        Assert.Equal(0, u.NewMessages);
        Assert.Empty(t.Messages);
    }

    [Fact]
    public void Reset_makes_next_apply_a_first_run()
    {
        var t = new WhatsAppTracker();
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        t.Reset();
        Assert.Empty(t.Messages);
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(2, Wa, "B", 2) });
        Assert.Equal(0, u.NewMessages);
        Assert.Equal(new[] { "B", "A" }, t.Messages.Select(m => m.Title));
    }
}
