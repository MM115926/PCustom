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
    public void Text_without_a_publisher_hash_is_not_an_app_id() =>
        Assert.Empty(PinSeed.Order("not_an!id and Chrome.exe!x", Array.Empty<string>()));
}
