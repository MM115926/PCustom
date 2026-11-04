using PCustom.Core.Shell;
using Xunit;

namespace PCustom.Tests;

public class HotkeyComboTests
{
    [Fact]
    public void Stores_and_parses_back()
    {
        var combo = new HotkeyCombo(HotkeyCombo.Win | HotkeyCombo.Alt, 'A');
        Assert.Equal(combo, HotkeyCombo.Parse(combo.Store()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("8")]
    [InlineData("x:65")]
    [InlineData("8:-1")]
    [InlineData("0:65")]
    [InlineData("8:91")]
    public void Rejects_bad_or_unusable_text(string? stored) => Assert.Null(HotkeyCombo.Parse(stored));

    [Fact]
    public void A_function_key_alone_is_usable_but_a_letter_or_modifier_alone_is_not()
    {
        Assert.True(new HotkeyCombo(0, 0x78).IsUsable);
        Assert.False(new HotkeyCombo(0, 'A').IsUsable);
        Assert.False(new HotkeyCombo(HotkeyCombo.Control, 0xA2).IsUsable);
        Assert.True(new HotkeyCombo(HotkeyCombo.Control, 'A').IsUsable);
    }

    [Fact]
    public void Modifier_keys_map_to_their_flags()
    {
        Assert.Equal(HotkeyCombo.Win, HotkeyCombo.FlagOf(0x5B));
        Assert.Equal(HotkeyCombo.Control, HotkeyCombo.FlagOf(0xA3));
        Assert.Equal(HotkeyCombo.Alt, HotkeyCombo.FlagOf(0xA4));
        Assert.Equal(HotkeyCombo.Shift, HotkeyCombo.FlagOf(0x10));
        Assert.Equal(0u, HotkeyCombo.FlagOf('A'));
    }

    [Fact]
    public void Describes_in_windows_order_with_spanish_names()
    {
        var all = HotkeyCombo.Win | HotkeyCombo.Control | HotkeyCombo.Alt | HotkeyCombo.Shift;
        Assert.Equal("Win + Ctrl + Alt + Mayús + T", new HotkeyCombo(all, 'T').Describe());
        Assert.Equal("F9", new HotkeyCombo(0, 0x78).Describe());
        Assert.Equal("Ctrl + Espacio", new HotkeyCombo(HotkeyCombo.Control, 0x20).Describe());
        Assert.Equal("Alt + Ñ", new HotkeyCombo(HotkeyCombo.Alt, 0xC0).Describe(_ => "Ñ"));
    }
}
