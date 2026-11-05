namespace PCustom.Core.Settings;

/// <summary>
/// Copies of the settings file: one automatic copy a day (the last <see cref="Keep"/> kept), plus
/// exports the user makes. They live in Documents, so they survive uninstalling PCustom.
/// </summary>
public static class SettingsBackup
{
    public const int Keep = 14;
    private const string Prefix = "ajustes-";

    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCustom", "Copias de ajustes");

    /// <summary>Today's automatic copy of <paramref name="json"/>, once a day; older copies beyond <see cref="Keep"/> go.</summary>
    /// <returns>The file written, or null when today's copy already existed.</returns>
    public static string? Daily(string folder, string json, DateTime now)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"{Prefix}{now:yyyy-MM-dd}.json");
        string? written = null;
        if (!File.Exists(file))
        {
            File.WriteAllText(file, json);
            written = file;
        }
        foreach (var old in Automatic(folder).Skip(Keep))
            File.Delete(old);
        return written;
    }

    /// <summary>The automatic copies, newest first.</summary>
    public static IEnumerable<string> Automatic(string folder) =>
        Directory.Exists(folder)
            ? Directory.GetFiles(folder, Prefix + "????-??-??.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            : Enumerable.Empty<string>();

    /// <summary>Reads a file meant to be imported: the settings in it, or null when it is not PCustom's.</summary>
    public static AppSettings? Read(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length > 16 * 1024 * 1024) return null;
        var json = File.ReadAllText(file);
        // A file of PCustom's carries at least its module list; anything else would reset every setting.
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object || !doc.RootElement.TryGetProperty("Modules", out _)) return null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        return SettingsStore.Parse(json);
    }
}
