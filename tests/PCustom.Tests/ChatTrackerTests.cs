using PCustom.Core.Notifications;

namespace PCustom.Tests;

public class ChatTrackerTests
{
    private const string Wa = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm";
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 20, 0, 0, TimeSpan.Zero);

    private static RawToast Toast(uint id, string family, string title, int minute) =>
        new(id, family, new[] { title, "hola" }, T0.AddMinutes(minute));

    [Fact]
    public void First_apply_loads_existing_messages_without_new_count()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(2, Wa, "B", 2) });
        Assert.True(u.Changed);
        Assert.Equal(0, u.NewMessages);
        Assert.Equal(new[] { "B", "A" }, t.Messages.Select(m => m.Title));
    }

    [Fact]
    public void Dismissed_message_does_not_come_back_while_its_toast_remains()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        var toasts = new[] { Toast(1, Wa, "A", 1), Toast(2, Wa, "B", 2) };
        t.Apply(toasts);
        Assert.True(t.Dismiss(1));
        Assert.False(t.Dismiss(1));
        var u = t.Apply(toasts);
        Assert.False(u.Changed);
        Assert.Equal(new[] { "B" }, t.Messages.Select(m => m.Title));
    }

    [Fact]
    public void Later_additions_count_as_new_and_go_on_top()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(3, Wa, "C", 5) });
        Assert.Equal(1, u.NewMessages);
        Assert.Equal("C", t.Messages[0].Title);
    }

    [Fact]
    public void Removed_from_action_center_disappears()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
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
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(Array.Empty<RawToast>());
        var u = t.Apply(new[] { Toast(9, "Microsoft.Outlook_8wekyb3d8bbwe", "Mail", 1) });
        Assert.False(u.Changed);
        Assert.Empty(t.Messages);
    }

    [Fact]
    public void No_change_when_same_set()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1) });
        Assert.False(u.Changed);
        Assert.Equal(0, u.NewMessages);
    }

    [Fact]
    public void Duplicate_ids_in_one_snapshot_yield_one_message()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(Array.Empty<RawToast>());
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(1, Wa, "A", 1) });
        Assert.Single(t.Messages);
        Assert.Equal(1, u.NewMessages);
    }

    [Fact]
    public void Unreadable_toasts_do_not_count_as_new()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(Array.Empty<RawToast>());
        var u = t.Apply(new[] { new RawToast(5, Wa, new[] { " ", "" }, T0) });
        Assert.Equal(0, u.NewMessages);
        Assert.Empty(t.Messages);
    }

    [Fact]
    public void Reset_makes_next_apply_a_first_run()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        t.Reset();
        Assert.Empty(t.Messages);
        var u = t.Apply(new[] { Toast(1, Wa, "A", 1), Toast(2, Wa, "B", 2) });
        Assert.Equal(0, u.NewMessages);
        Assert.Equal(new[] { "B", "A" }, t.Messages.Select(m => m.Title));
    }

    [Fact]
    public void Instagram_matches_a_chrome_tab_toast_by_its_site_and_drops_the_site_line()
    {
        var t = new ChatTracker(ChatTracker.IsInstagram);
        t.Apply(Array.Empty<RawToast>());
        var u = t.Apply(new[]
        {
            new RawToast(7, "", new[] { "ana_g", "te ha enviado un mensaje", "instagram.com" }, T0, "Google Chrome"),
            new RawToast(8, "", new[] { "Gmail", "nuevo correo", "mail.google.com" }, T0, "Google Chrome"),
        });
        Assert.Equal(1, u.NewMessages);
        Assert.Equal("ana_g", t.Messages[0].Title);
        Assert.Equal("te ha enviado un mensaje", t.Messages[0].Body);
    }

    [Fact]
    public void Instagram_matches_the_installed_app_by_sender_name()
    {
        Assert.True(ChatTracker.IsInstagram(new RawToast(1, "", new[] { "ana_g", "hola" }, T0, "Instagram")));
        Assert.False(ChatTracker.IsInstagram(new RawToast(2, Wa, new[] { "ana_g", "hola" }, T0, "WhatsApp")));
        Assert.False(ChatTracker.IsWhatsApp(new RawToast(3, "", new[] { "x" }, T0, "Instagram")));
    }
}
