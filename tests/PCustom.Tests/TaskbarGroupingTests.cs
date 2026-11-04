using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.Tests;

public class TaskbarGroupingTests
{
    private const string ChromeExe = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string TerminalId = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";
    private const string NotepadExe = @"C:\Windows\notepad.exe";
    private const string FrameHost = @"C:\Windows\System32\ApplicationFrameHost.exe";
    private static readonly PinnedApp Chrome = new(PinKind.Shortcut, @"C:\pins\Google Chrome.lnk");
    private static readonly PinnedApp Terminal = new(PinKind.AppId, TerminalId);
    private static readonly PinKey ChromePin = new(Chrome, null, ChromeExe);
    private static readonly PinKey TerminalPin = new(Terminal, TerminalId, null);

    private static WindowInfo W(nint h, string? appId, string? exe, bool minimized = false) => new(h, appId, exe, minimized);

    [Fact]
    public void Key_prefers_app_id_and_ignores_case()
    {
        Assert.Equal("aumid:" + TerminalId.ToLowerInvariant(), TaskbarGrouping.KeyFor(TerminalId, @"C:\x.exe"));
        Assert.Equal(@"path:c:\windows\notepad.exe", TaskbarGrouping.KeyFor("  ", NotepadExe));
        Assert.Equal("", TaskbarGrouping.KeyFor(null, null));
    }

    [Fact]
    public void Shortcut_pin_matches_windows_by_exe_even_when_they_carry_an_app_id()
    {
        // Chrome windows set their own AppUserModelID; the pinned .lnk only resolves to chrome.exe.
        Assert.True(TaskbarGrouping.Matches(ChromePin, W(1, "Chrome", ChromeExe.ToUpperInvariant())));
        Assert.True(TaskbarGrouping.Matches(TerminalPin, W(2, TerminalId.ToLowerInvariant(), @"C:\wt\WindowsTerminal.exe")));
        Assert.False(TaskbarGrouping.Matches(TerminalPin, W(3, null, NotepadExe)));
        Assert.False(TaskbarGrouping.Matches(new PinKey(Chrome, null, null), W(4, null, null)));
    }

    [Fact]
    public void Pins_come_first_with_their_windows_then_unpinned_apps_in_window_order()
    {
        var items = TaskbarGrouping.Build(
            new[] { ChromePin, TerminalPin },
            new[] { W(1, null, NotepadExe), W(2, "Chrome", ChromeExe), W(3, null, NotepadExe), W(4, "Chrome", ChromeExe) });

        Assert.Equal(3, items.Count);
        Assert.Equal(Chrome, items[0].Pin);
        Assert.Equal("pin:" + Chrome.Target, items[0].Key);
        Assert.Equal(new nint[] { 2, 4 }, items[0].Windows.Select(w => w.Handle));
        Assert.Equal(Terminal, items[1].Pin);
        Assert.False(items[1].IsRunning);
        Assert.Null(items[2].Pin);
        Assert.Equal(new nint[] { 1, 3 }, items[2].Windows.Select(w => w.Handle));
    }

    [Fact]
    public void Unpinned_packaged_apps_sharing_a_host_exe_stay_separate()
    {
        var items = TaskbarGrouping.Build(Array.Empty<PinKey>(),
            new[] { W(1, "App.A_1234567890abc!App", FrameHost), W(2, "App.B_1234567890abc!App", FrameHost) });
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public void Windows_without_any_key_are_separate_items()
    {
        var items = TaskbarGrouping.Build(Array.Empty<PinKey>(), new[] { W(7, null, null), W(8, "", " ") });
        Assert.Equal(new[] { "hwnd:7", "hwnd:8" }, items.Select(i => i.Key));
    }

    [Fact]
    public void A_window_goes_to_the_first_matching_pin_only()
    {
        var second = new PinKey(new PinnedApp(PinKind.Shortcut, @"C:\pins\Chrome profile 2.lnk"), null, ChromeExe);
        var items = TaskbarGrouping.Build(new[] { ChromePin, second }, new[] { W(2, null, ChromeExe) });
        Assert.Single(items[0].Windows);
        Assert.Empty(items[1].Windows);
        Assert.Equal(2, items.Count);
    }
    [Fact]
    public void When_both_sides_have_an_app_id_only_the_app_id_decides()
    {
        // Chrome profiles share chrome.exe but each carries its own AppUserModelID, as the native taskbar groups them.
        var pin = new PinKey(Chrome, "Chrome", ChromeExe);
        Assert.True(TaskbarGrouping.Matches(pin, W(1, "chrome", ChromeExe)));
        Assert.False(TaskbarGrouping.Matches(pin, W(2, "Chrome.UserData.Profile7", ChromeExe)));
        Assert.True(TaskbarGrouping.Matches(pin, W(3, null, ChromeExe)));
        Assert.True(TaskbarGrouping.Matches(new PinKey(Chrome, null, ChromeExe), W(4, "Chrome.UserData.Profile7", ChromeExe)));
    }

    [Fact]
    public void Chrome_profile_windows_leave_the_default_profile_pin()
    {
        var pin = new PinKey(Chrome, "Chrome", ChromeExe);
        var items = TaskbarGrouping.Build(new[] { pin },
            new[] { W(1, "Chrome", ChromeExe), W(2, "Chrome.UserData.Profile7", ChromeExe), W(3, "Chrome", ChromeExe) });
        Assert.Equal(2, items.Count);
        Assert.Equal(new nint[] { 1, 3 }, items[0].Windows.Select(w => w.Handle));
        Assert.Equal("aumid:chrome.userdata.profile7", items[1].Key);
    }

    [Fact]
    public void File_Explorer_windows_take_the_shell_app_id()
    {
        Assert.Equal(TaskbarGrouping.ExplorerAppId, TaskbarGrouping.EffectiveAppId(null, @"C:\WINDOWS\explorer.exe"));
        Assert.Equal(TaskbarGrouping.ExplorerAppId, TaskbarGrouping.EffectiveAppId(" ", @"C:\Windows\Explorer.EXE"));
        Assert.Equal("Other.App", TaskbarGrouping.EffectiveAppId("Other.App", @"C:\Windows\explorer.exe"));
        Assert.Null(TaskbarGrouping.EffectiveAppId(null, NotepadExe));
        Assert.Null(TaskbarGrouping.EffectiveAppId("", null));

        var explorerPin = new PinKey(new PinnedApp(PinKind.Shortcut, @"C:\pins\File Explorer.lnk"), "Microsoft.Windows.Explorer", null);
        var window = W(5, TaskbarGrouping.EffectiveAppId(null, @"C:\Windows\explorer.exe"), @"C:\Windows\explorer.exe");
        Assert.True(TaskbarGrouping.Matches(explorerPin, window));
    }
}
