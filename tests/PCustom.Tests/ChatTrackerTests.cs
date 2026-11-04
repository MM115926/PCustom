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

    [Theory]
    [InlineData("Tienes notificaciones no leídas.", true)]
    [InlineData("You have unread notifications", true)]
    [InlineData("Hola", false)]
    [InlineData("Tienes 2 mensajes nuevos", true)]
    [InlineData("Tienes un mensaje nuevo.", true)]
    [InlineData("1 mensaje nuevo", true)]
    [InlineData("You have 3 new messages", true)]
    [InlineData("Nuevo mensaje", true)]
    [InlineData("Tienes una solicitud de mensaje", true)]
    [InlineData("ana_23: tienes mensajes nuevos?", false)]
    [InlineData("hola, ¿quedamos?", false)]
    public void Summary_notice_is_told_apart_from_a_message(string body, bool summary)
    {
        var t = new RawToast(1, "", new[] { "Instagram", body, "instagram.com" }, T0, "Instagram");
        Assert.Equal(summary, ChatTracker.IsSummaryNotice(t));
        Assert.Equal(!summary, ChatTracker.IsInstagramMessage(t));
    }

    [Fact]
    public void Messages_group_by_chat_newest_first()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(new[] { Toast(1, Wa, "Grupo", 1), Toast(2, Wa, "Ana", 2), Toast(3, Wa, "grupo", 3) });
        var groups = ChatTracker.Group(t.Messages);
        Assert.Equal(new[] { "grupo", "Ana" }, groups.Select(g => g.Title));
        Assert.Equal(new uint[] { 3, 1 }, groups[0].Messages.Select(m => m.Id));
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
    public void Replaced_toast_keeps_its_message()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(new[] { Toast(1, Wa, "Ana", 1) });
        var u = t.Apply(new[] { Toast(2, Wa, "Grupo", 2) });
        Assert.Equal(1, u.NewMessages);
        Assert.Equal(new[] { "Grupo", "Ana" }, t.Messages.Select(m => m.Title));
        t.Apply(new[] { Toast(3, Wa, "Grupo", 3) });
        Assert.Equal(new uint[] { 3, 2, 1 }, t.Messages.Select(m => m.Id));
    }

    [Fact]
    public void No_toast_left_clears_every_message()
    {
        var t = new ChatTracker(ChatTracker.IsWhatsApp);
        t.Apply(new[] { Toast(1, Wa, "A", 1) });
        t.Apply(new[] { Toast(2, Wa, "B", 2) });
        var u = t.Apply(Array.Empty<RawToast>());
        Assert.True(u.Changed);
        Assert.Empty(t.Messages);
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

    [Fact]
    public void A_message_with_an_instagram_link_stays_with_its_own_app()
    {
        var link = "mira esto https://www.instagram.com/reel/abc/";
        Assert.False(ChatTracker.IsInstagram(new RawToast(1, Wa, new[] { "Ana", link }, T0, "WhatsApp")));
        Assert.False(ChatTracker.IsInstagram(new RawToast(2, "", new[] { "Ana", link }, T0, "Telegram")));
        Assert.True(ChatTracker.IsWhatsApp(new RawToast(3, Wa, new[] { "Ana", link }, T0, "WhatsApp")));
    }
}
