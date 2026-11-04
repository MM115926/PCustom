using PCustom.Core.Settings;

namespace PCustom.Tests;

public class DockSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcustom-dock-" + Guid.NewGuid());
    private string PathJson => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Dock_is_off_and_unseeded_by_default()
    {
        var s = new SettingsStore(PathJson).Load();
        Assert.False(s.Dock.Enabled);
        Assert.Null(s.Dock.Pins);
    }

    [Fact]
    public void Phase_one_file_without_dock_section_loads_with_dock_off()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, """{ "Edge": "Left", "LaunchAtStartup": true, "Modules": { "whatsapp": true } }""");
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Left, s.Edge);
        Assert.False(s.Dock.Enabled);
    }

    [Fact]
    public void Explicit_null_dock_section_becomes_defaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, """{ "Edge": "Right", "Modules": {}, "Dock": null }""");
        Assert.False(new SettingsStore(PathJson).Load().Dock.Enabled);
    }

    [Fact]
    public void Dock_settings_round_trip_with_readable_kinds()
    {
        var store = new SettingsStore(PathJson);
        var s = store.Load();
        s.Dock.Enabled = true;
        s.Dock.Pins = new List<PinnedApp>
        {
            new(PinKind.AppId, "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
            new(PinKind.Shortcut, @"C:\pins\Brave.lnk"),
        };
        store.Save(s);

        var loaded = new SettingsStore(PathJson).Load();
        Assert.True(loaded.Dock.Enabled);
        Assert.Equal(s.Dock.Pins, loaded.Dock.Pins);
        Assert.Contains("\"AppId\"", File.ReadAllText(PathJson));
    }
}
