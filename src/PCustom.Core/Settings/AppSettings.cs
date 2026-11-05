namespace PCustom.Core.Settings;

public enum EdgeSide { Right, Left, Top, Bottom }

public sealed class AppSettings
{
    public const double DefaultOffset = 0.35;

    public EdgeSide Edge { get; set; } = EdgeSide.Right;

    /// <summary>Windows device name of the monitor holding the strip (e.g. \\.\DISPLAY1); null means the primary.</summary>
    public string? Monitor { get; set; }

    /// <summary>Center of the strip along its edge, as a fraction (0..1) of the edge length of the monitor's work area.</summary>
    public double Offset { get; set; } = DefaultOffset;

    public bool LaunchAtStartup { get; set; } = true;

    /// <summary>Keep the widget panel open instead of opening it on hover.</summary>
    public bool AlwaysOpen { get; set; }

    public DockSettings Dock { get; set; } = new();

    public Dictionary<string, bool> Modules { get; set; } = new()
    {
        ["whatsapp"] = true,
        ["instagram"] = true,
        ["claude"] = true,
        ["pcstats"] = true,
        ["media"] = false,
        ["clock"] = false,
        ["system"] = false,
    };

    public LauncherSettings Launcher { get; set; } = new();

    public ClockSettings Clock { get; set; } = new();

    public InfoSettings Info { get; set; } = new();

    public PCustom.Core.Desk.DeskSettings Desk { get; set; } = new();

    public PCustom.Core.Search.SearchSettings Search { get; set; } = new();

    public CardSettings Cards { get; set; } = new();

    public PCustom.Core.Updates.UpdateSettings Updates { get; set; } = new();

    public OsdSettings Osd { get; set; } = new();

    /// <summary>Panel modules folded to their header (module ids).</summary>
    public List<string> CollapsedSections { get; set; } = new();

    /// <summary>Alarms and timers, kept across restarts.</summary>
    public List<PCustom.Core.Alarms.AlarmItem> Alarms { get; set; } = new();

    /// <summary>The task list.</summary>
    public List<PCustom.Core.Tasks.TodoItem> Todos { get; set; } = new();

    public bool IsModuleEnabled(string id) =>
        Modules.TryGetValue(id, out var on) ? on : id is "whatsapp" or "instagram" or "claude" or "pcstats";
}
