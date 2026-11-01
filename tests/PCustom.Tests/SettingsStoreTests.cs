using PCustom.Core.Settings;

namespace PCustom.Tests;

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcustom-tests-" + Guid.NewGuid());
    private string PathJson => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Missing_file_gives_defaults_and_writes_file()
    {
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Right, s.Edge);
        Assert.True(s.IsModuleEnabled("whatsapp"));
        Assert.False(s.IsModuleEnabled("media"));
        Assert.True(File.Exists(PathJson));
    }

    [Fact]
    public void Round_trip_preserves_values()
    {
        var store = new SettingsStore(PathJson);
        var s = store.Load();
        s.Edge = EdgeSide.Left;
        s.LaunchAtStartup = false;
        s.Modules["media"] = true;
        store.Save(s);

        var loaded = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Left, loaded.Edge);
        Assert.False(loaded.LaunchAtStartup);
        Assert.True(loaded.IsModuleEnabled("media"));
        Assert.Contains("\"Left\"", File.ReadAllText(PathJson));
    }

    [Fact]
    public void Corrupt_file_falls_back_to_defaults_and_is_rewritten()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, "{ not json");
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Right, s.Edge);
        Assert.Contains("whatsapp", File.ReadAllText(PathJson));
    }

    [Fact]
    public void Unknown_module_ids_default_to_off_except_whatsapp()
    {
        var s = new AppSettings { Modules = new Dictionary<string, bool>() };
        Assert.True(s.IsModuleEnabled("whatsapp"));
        Assert.False(s.IsModuleEnabled("clock"));
    }

    [Fact]
    public void Locked_file_returns_defaults_without_overwriting()
    {
        Directory.CreateDirectory(_dir);
        const string content = "{ \"Edge\": \"Left\", \"LaunchAtStartup\": false, \"Modules\": { \"whatsapp\": true } }";
        File.WriteAllText(PathJson, content);
        AppSettings s;
        using (new FileStream(PathJson, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            s = new SettingsStore(PathJson).Load();
        }
        Assert.Equal(EdgeSide.Right, s.Edge);
        Assert.Equal(content, File.ReadAllText(PathJson));
    }

    [Fact]
    public void Integer_edge_value_is_treated_as_corrupt()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, "{ \"Edge\": 1, \"LaunchAtStartup\": false, \"Modules\": { \"whatsapp\": true } }");
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Right, s.Edge);
        Assert.True(s.LaunchAtStartup);
        Assert.Contains("\"Right\"", File.ReadAllText(PathJson));
    }

    [Fact]
    public void Unwritable_location_still_returns_defaults()
    {
        // The settings "directory" is a file, so creating it and writing into it both fail.
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "blocker");
        File.WriteAllText(blocker, "");
        var s = new SettingsStore(Path.Combine(blocker, "settings.json")).Load();
        Assert.Equal(EdgeSide.Right, s.Edge);
    }
}
