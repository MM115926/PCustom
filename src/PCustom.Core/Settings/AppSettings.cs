namespace PCustom.Core.Settings;

public enum EdgeSide { Right, Left, Top, Bottom }

public sealed class AppSettings
{
    public EdgeSide Edge { get; set; } = EdgeSide.Right;
    public bool LaunchAtStartup { get; set; } = true;

    public Dictionary<string, bool> Modules { get; set; } = new()
    {
        ["whatsapp"] = true,
        ["media"] = false,
        ["clock"] = false,
        ["system"] = false,
    };

    public bool IsModuleEnabled(string id) =>
        Modules.TryGetValue(id, out var on) ? on : id == "whatsapp";
}
