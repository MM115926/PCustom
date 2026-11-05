using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCustom.Core.Settings;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        // Lets a stray NaN/Infinity offset round-trip instead of failing Save or discarding the whole file on Load.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly string _path;

    public SettingsStore(string path) => _path = path;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCustom", "settings.json");

    public AppSettings Load()
    {
        string json;
        try
        {
            if (!File.Exists(_path)) return SaveDefaults();
            json = File.ReadAllText(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Locked or unreadable, not corrupt: the file may be fine, so never overwrite it.
            return new AppSettings();
        }

        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(json, Options);
            if (s?.Modules is not null && Enum.IsDefined(s.Edge))
            {
                s.Offset = double.IsFinite(s.Offset) ? Math.Clamp(s.Offset, 0, 1) : AppSettings.DefaultOffset;
                // An explicit null (hand-edited file) means "no dock settings": defaults, dock off.
                s.Dock ??= new DockSettings();
                s.Launcher ??= new LauncherSettings();
                s.Launcher.Normalize();
                s.Clock ??= new ClockSettings();
                s.Clock.Normalize();
                s.Info ??= new();
                s.Info.Normalize();
                s.Desk ??= new();
                s.Desk.Normalize();
                s.Search ??= new();
                s.Cards ??= new();
                s.Cards.Normalize();
                s.Updates ??= new();
                s.Todos ??= new();
                PCustom.Core.Tasks.TodoSchedule.Normalize(s.Todos);
                s.Osd ??= new OsdSettings();
                s.CollapsedSections ??= new List<string>();
                s.Alarms ??= new List<PCustom.Core.Alarms.AlarmItem>();
                PCustom.Core.Alarms.AlarmSchedule.Normalize(s.Alarms, DateTimeOffset.Now);
                return s;
            }
        }
        catch (JsonException)
        {
            // Corrupt: fall through and replace it with defaults.
        }
        return SaveDefaults();
    }

    private AppSettings SaveDefaults()
    {
        var defaults = new AppSettings();
        try
        {
            Save(defaults);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Failing to persist defaults must not prevent startup; the next Save retries.
        }
        return defaults;
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, _path, overwrite: true);
    }
}
