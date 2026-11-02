using System.Text;
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.Tests;

public class PinSeedTests
{
    private const string Folder = @"C:\Users\u\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar";

    [Fact]
    public void Orders_shortcuts_and_app_ids_by_position_in_the_taskband_text()
    {
        // Shape of the decoded Favorites blob: binary noise around names and AUMIDs.
        var text = "\u0001\u0002Brave.lnk\u0000junk\u0003Microsoft.WindowsTerminal_8wekyb3d8bbwe!App\u0000" +
                   "File Explorer.lnk\u0004Claude_pzs8sxrjxfjjc!Claude\u0000";
        var pins = PinSeed.Order(text, new[] { $@"{Folder}\File Explorer.lnk", $@"{Folder}\Brave.lnk" });

        Assert.Equal(new[]
        {
            new PinnedApp(PinKind.Shortcut, $@"{Folder}\Brave.lnk"),
            new PinnedApp(PinKind.AppId, "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
            new PinnedApp(PinKind.Shortcut, $@"{Folder}\File Explorer.lnk"),
            new PinnedApp(PinKind.AppId, "Claude_pzs8sxrjxfjjc!Claude"),
        }, pins);
    }

    [Fact]
    public void Shortcuts_missing_from_the_text_go_last_by_name()
    {
        var pins = PinSeed.Order("Microsoft.WindowsStore_8wekyb3d8bbwe!App",
            new[] { $@"{Folder}\Zed.lnk", $@"{Folder}\Alpha.lnk" });
        Assert.Equal(new[] { PinKind.AppId, PinKind.Shortcut, PinKind.Shortcut }, pins.Select(p => p.Kind));
        Assert.EndsWith("Alpha.lnk", pins[1].Target);
        Assert.EndsWith("Zed.lnk", pins[2].Target);
    }

    [Fact]
    public void Missing_text_still_gives_the_shortcuts_and_duplicate_ids_are_dropped()
    {
        Assert.Single(PinSeed.Order(null, new[] { $@"{Folder}\A.lnk" }));
        var twice = "Microsoft.WindowsStore_8wekyb3d8bbwe!App..Microsoft.WindowsStore_8wekyb3d8bbwe!App";
        Assert.Single(PinSeed.Order(twice, Array.Empty<string>()));
    }

    [Fact]
    public void Favorites_bytes_are_searched_at_odd_and_even_offsets_in_byte_order()
    {
        // Entries in the real blob are not 2-byte aligned: names and ids start at odd offsets too.
        var bytes = new List<byte> { 0x01 };
        bytes.AddRange(Encoding.Unicode.GetBytes("Brave.lnk"));
        bytes.Add(0x00);
        bytes.AddRange(Encoding.Unicode.GetBytes("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App\0"));
        bytes.Add(0x02);
        bytes.AddRange(Encoding.Unicode.GetBytes("OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0!ChatGPT\0"));

        var pins = PinSeed.FromFavorites(bytes.ToArray(), new[] { $@"{Folder}\Zed.lnk", $@"{Folder}\Brave.lnk" });

        Assert.Equal(new[]
        {
            new PinnedApp(PinKind.Shortcut, $@"{Folder}\Brave.lnk"),
            new PinnedApp(PinKind.AppId, "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
            new PinnedApp(PinKind.AppId, "OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0!ChatGPT"),
            new PinnedApp(PinKind.Shortcut, $@"{Folder}\Zed.lnk"),
        }, pins);
    }

    [Fact]
    public void Missing_or_empty_favorites_still_give_the_shortcuts()
    {
        Assert.Single(PinSeed.FromFavorites(null, new[] { $@"{Folder}\A.lnk" }));
        Assert.Single(PinSeed.FromFavorites(new byte[] { 0x41 }, new[] { $@"{Folder}\A.lnk" }));
    }

    [Fact]
    public void Text_without_a_publisher_hash_is_not_an_app_id() =>
        Assert.Empty(PinSeed.Order("not_an!id and Chrome.exe!x", Array.Empty<string>()));
}
