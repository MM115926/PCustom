using PCustom.Core.Settings;
using Xunit;

namespace PCustom.Tests;

public class CardTests
{
    [Fact]
    public void Panoramic_slice_matches_where_the_card_sits()
    {
        // A 1920x1080 picture on a 1920x1080 screen: the card's slice is its own rectangle.
        var (x, y, w, h) = CardSettings.PanoramicCrop(1920, 1080, 0, 0, 1920, 1080, 480, 270, 960, 540);
        Assert.Equal(0.25, x, 6);
        Assert.Equal(0.25, y, 6);
        Assert.Equal(0.5, w, 6);
        Assert.Equal(0.5, h, 6);
    }

    [Fact]
    public void Panoramic_picture_covers_the_screen_cropping_the_sides()
    {
        // A square picture on a wide screen is cut at the top and bottom, centred.
        var (x, y, w, h) = CardSettings.PanoramicCrop(1000, 1000, 0, 0, 2000, 1000, 0, 0, 2000, 1000);
        Assert.Equal(0, x, 6);
        Assert.Equal(0.25, y, 6);
        Assert.Equal(1, w, 6);
        Assert.Equal(0.5, h, 6);
    }

    [Fact]
    public void Screens_left_of_the_primary_are_counted()
    {
        var (x, _, w, _) = CardSettings.PanoramicCrop(3840, 1080, -1920, 0, 3840, 1080, -1920, 0, 1920, 1080);
        Assert.Equal(0, x, 6);
        Assert.Equal(0.5, w, 6);
    }

    [Fact]
    public void Normalize_repairs_bad_values()
    {
        var c = new CardSettings { Opacity = double.NaN, Corner = 99, Tint = "rojo", Image = " ", ImageShade = -1 };
        c.Normalize();
        Assert.Equal(0.72, c.Opacity);
        Assert.Equal(CardSettings.MaxCorner, c.Corner);
        Assert.Equal(CardSettings.DefaultTint, c.Tint);
        Assert.Null(c.Image);
        Assert.Equal(0, c.ImageShade);
    }

    [Theory]
    [InlineData("#1E1E22", true)]
    [InlineData("#zzzzzz", false)]
    [InlineData("1E1E22", false)]
    [InlineData(null, false)]
    public void Tints_are_hex_colours(string? hex, bool valid) => Assert.Equal(valid, CardSettings.ParseTint(hex) is not null);
}
