using PCustom.Core.Presentation;

namespace PCustom.Tests;

public class AvatarStyleTests
{
    [Theory]
    [InlineData("marta", "M")]
    [InlineData("  ✨Javi", "J")]
    [InlineData("🎉🎉", "#")]
    public void Initial_is_first_letter_or_hash(string name, string expected) =>
        Assert.Equal(expected, AvatarStyle.Initial(name));

    [Fact]
    public void Palette_index_is_stable_and_in_range()
    {
        var a = AvatarStyle.PaletteIndex("Marta", 6);
        Assert.Equal(a, AvatarStyle.PaletteIndex("Marta", 6));
        Assert.InRange(a, 0, 5);
    }

    [Fact]
    public void Time_text_today_is_hours_otherwise_date()
    {
        var now = new DateTimeOffset(2026, 11, 1, 22, 0, 0, TimeSpan.Zero).ToLocalTime();
        Assert.Equal(now.AddHours(-1).ToString("HH:mm"), AvatarStyle.TimeText(now.AddHours(-1), now));
        Assert.Equal(now.AddDays(-3).ToString("dd/MM"), AvatarStyle.TimeText(now.AddDays(-3), now));
    }
}
