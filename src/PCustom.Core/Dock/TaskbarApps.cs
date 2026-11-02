namespace PCustom.Core.Dock;

/// <summary>
/// Windows' "Show my taskbar apps on" setting (HKCU\...\Explorer\Advanced\MMTaskbarMode).
/// </summary>
public enum TaskbarAppsMode
{
    /// <summary>All taskbars (0, the default).</summary>
    AllTaskbars = 0,

    /// <summary>Main taskbar and the taskbar where the window is open (1).</summary>
    MainAndWhereOpen = 1,

    /// <summary>Only the taskbar where the window is open (2).</summary>
    WhereOpen = 2,
}

public static class TaskbarApps
{
    /// <summary>Maps the raw registry value; missing or unknown values mean the default.</summary>
    public static TaskbarAppsMode FromRegistry(object? value) => value switch
    {
        1 => TaskbarAppsMode.MainAndWhereOpen,
        2 => TaskbarAppsMode.WhereOpen,
        _ => TaskbarAppsMode.AllTaskbars,
    };

    /// <summary>Whether a window's button shows on the dock of one monitor.</summary>
    public static bool ShowsOn(TaskbarAppsMode mode, bool dockOnPrimary, bool windowOnDockMonitor) => mode switch
    {
        TaskbarAppsMode.MainAndWhereOpen => dockOnPrimary || windowOnDockMonitor,
        TaskbarAppsMode.WhereOpen => windowOnDockMonitor,
        _ => true,
    };
}
