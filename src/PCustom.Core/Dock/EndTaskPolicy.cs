namespace PCustom.Core.Dock;

/// <summary>Which programs "Finalizar tarea" may kill: never the shell, Windows itself or PCustom.</summary>
public static class EndTaskPolicy
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ApplicationFrameHost", "dwm", "csrss", "winlogon", "wininit", "services", "lsass", "smss", "svchost",
        "sihost", "fontdrvhost", "ctfmon", "RuntimeBroker", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
        "TextInputHost", "LockApp", "PCustom.App",
    };

    /// <param name="processName">The name without its extension, as the system reports it.</param>
    public static bool CanEnd(string? processName) => !string.IsNullOrWhiteSpace(processName) && !Protected.Contains(processName);
}
