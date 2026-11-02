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
        s.AlwaysOpen = true;
        s.Modules["media"] = true;
        store.Save(s);

        var loaded = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Left, loaded.Edge);
        Assert.False(loaded.LaunchAtStartup);
        Assert.True(loaded.AlwaysOpen);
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

    [Fact]
    public void Defaults_place_the_strip_on_the_primary_monitor_at_035()
    {
        var s = new AppSettings();
        Assert.Null(s.Monitor);
        Assert.Equal(0.35, s.Offset);
        Assert.False(s.AlwaysOpen);
    }

    [Fact]
    public void Round_trip_preserves_placement()
    {
        var store = new SettingsStore(PathJson);
        var s = store.Load();
        s.Edge = EdgeSide.Top;
        s.Monitor = @"\\.\DISPLAY2";
        s.Offset = 0.8;
        store.Save(s);

        var loaded = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Top, loaded.Edge);
        Assert.Equal(@"\\.\DISPLAY2", loaded.Monitor);
        Assert.Equal(0.8, loaded.Offset);
        Assert.Contains("\"Top\"", File.ReadAllText(PathJson));
    }

    [Theory]
    [InlineData("Top", EdgeSide.Top)]
    [InlineData("Bottom", EdgeSide.Bottom)]
    public void New_edge_names_load(string name, EdgeSide expected)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, $"{{ \"Edge\": \"{name}\", \"Modules\": {{ \"whatsapp\": true }} }}");
        Assert.Equal(expected, new SettingsStore(PathJson).Load().Edge);
    }

    [Fact]
    public void Old_file_without_placement_loads_with_defaults_and_keeps_its_values()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson, "{ \"Edge\": \"Left\", \"LaunchAtStartup\": false, \"Modules\": { \"whatsapp\": true } }");
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(EdgeSide.Left, s.Edge);
        Assert.False(s.LaunchAtStartup);
        Assert.Null(s.Monitor);
        Assert.Equal(0.35, s.Offset);
        Assert.False(s.AlwaysOpen);
    }

    [Theory]
    [InlineData("1.7", 1.0)]
    [InlineData("-0.2", 0.0)]
    [InlineData("0.5", 0.5)]
    [InlineData("\"NaN\"", 0.35)]
    [InlineData("\"Infinity\"", 0.35)]
    [InlineData("\"-Infinity\"", 0.35)]
    public void Offset_is_sanitized_on_load_without_losing_other_values(string raw, double expected)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathJson,
            $"{{ \"Edge\": \"Bottom\", \"Monitor\": \"X\", \"Offset\": {raw}, \"LaunchAtStartup\": false, \"Modules\": {{ \"whatsapp\": true }} }}");
        var s = new SettingsStore(PathJson).Load();
        Assert.Equal(expected, s.Offset);
        Assert.Equal(EdgeSide.Bottom, s.Edge);
        Assert.Equal("X", s.Monitor);
        Assert.False(s.LaunchAtStartup);
    }

    [Fact]
    public void Saving_a_non_finite_offset_does_not_throw()
    {
        var store = new SettingsStore(PathJson);
        store.Save(new AppSettings { Offset = double.NaN });
        Assert.Equal(0.35, store.Load().Offset);
    }
}
