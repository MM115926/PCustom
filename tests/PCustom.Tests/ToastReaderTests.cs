using PCustom.Core.Notifications;

namespace PCustom.Tests;

public class ToastReaderTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 1, 21, 4, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Direct_message_uses_first_text_as_title()
    {
        var m = ToastReader.Read(5, new[] { "Marta", "¿Al final quedamos a las 8?" }, T)!;
        Assert.Equal(5u, m.Id);
        Assert.Equal("Marta", m.Title);
        Assert.Equal("¿Al final quedamos a las 8?", m.Body);
        Assert.Equal(T, m.Time);
    }

    [Fact]
    public void Group_message_keeps_sender_prefix_and_joins_extra_lines()
    {
        var m = ToastReader.Read(1, new[] { "Familia", "Papá: mirad", "la foto" }, T)!;
        Assert.Equal("Familia", m.Title);
        Assert.Equal("Papá: mirad la foto", m.Body);
    }

    [Fact]
    public void Hidden_preview_gets_placeholder_body()
    {
        var m = ToastReader.Read(1, new[] { "Javi" }, T)!;
        Assert.Equal(ToastReader.HiddenPreviewBody, m.Body);
    }

    [Fact]
    public void Empty_or_blank_texts_return_null()
    {
        Assert.Null(ToastReader.Read(1, Array.Empty<string>(), T));
        Assert.Null(ToastReader.Read(1, new[] { " ", "" }, T));
    }
}
