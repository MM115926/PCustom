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

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Palette_index_rejects_non_positive_size(int size) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AvatarStyle.PaletteIndex("Marta", size));

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute)
    {
        var dt = new DateTime(year, month, day, hour, minute, 0);
        return new DateTimeOffset(dt, TimeZoneInfo.Local.GetUtcOffset(dt));
    }

    [Fact]
    public void Time_text_today_is_hours_otherwise_date()
    {
        var now = Local(2026, 11, 1, 12, 0);
        WithCulture("fi-FI", () =>
        {
            Assert.Equal("11:00", AvatarStyle.TimeText(now.AddHours(-1), now));
            Assert.Equal("29/10", AvatarStyle.TimeText(now.AddDays(-3), now));
        });
    }

    [Fact]
    public void Time_text_crossing_midnight_switches_to_date()
    {
        var now = Local(2026, 11, 2, 0, 30);
        Assert.Equal("00:10", AvatarStyle.TimeText(Local(2026, 11, 2, 0, 10), now));
        Assert.Equal("01/11", AvatarStyle.TimeText(Local(2026, 11, 1, 23, 50), now));
    }

    // fi-FI uses '.' for both time and date separators, so culture-sensitive formatting shows up.
    private static void WithCulture(string name, Action body)
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(name);
        try { body(); }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }
}
