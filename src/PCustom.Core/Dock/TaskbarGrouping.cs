using PCustom.Core.Settings;

namespace PCustom.Core.Dock;

/// <summary>
/// A top-level window as the dock sees it: its AppUserModelID (window property, else the process's
/// package app id) and its executable path, either possibly unknown.
/// </summary>
public readonly record struct WindowInfo(nint Handle, string? AppId, string? ExePath, bool IsMinimized);

/// <summary>
/// A pin with what its windows will carry: the AppUserModelID (AppId pins, or a shortcut's
/// System.AppUserModel.ID) and/or the shortcut's target executable.
/// </summary>
public readonly record struct PinKey(PinnedApp Pin, string? AppId, string? ExePath);

/// <summary>One dock button: a pinned app, a running app, or both.</summary>
public sealed record TaskbarItem(string Key, PinnedApp? Pin, IReadOnlyList<WindowInfo> Windows)
{
    public bool IsRunning => Windows.Count > 0;
}

public static class TaskbarGrouping
{
    /// <summary>
    /// Group key for windows that no pin claims: the AppUserModelID when known (packaged apps share
    /// one host executable, so the path would merge unrelated apps), else the executable path,
    /// case-insensitively; empty when neither is known.
    /// </summary>
    public static string KeyFor(string? appId, string? exePath)
    {
        if (!string.IsNullOrWhiteSpace(appId)) return "aumid:" + appId.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(exePath)) return "path:" + exePath.Trim().ToLowerInvariant();
        return "";
    }

    /// <summary>The AppUserModelID the native taskbar gives File Explorer (its pinned shortcut carries it).</summary>
    public const string ExplorerAppId = "Microsoft.Windows.Explorer";

    /// <summary>
    /// The app id a window is grouped by: its own, else File Explorer's for explorer.exe windows,
    /// which carry none of their own.
    /// </summary>
    public static string? EffectiveAppId(string? appId, string? exePath)
    {
        if (!string.IsNullOrWhiteSpace(appId)) return appId;
        if (!string.IsNullOrWhiteSpace(exePath)
            && string.Equals(Path.GetFileName(exePath.Trim()), "explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return ExplorerAppId;
        }
        return null;
    }

    /// <summary>
    /// A window belongs to a pin by AppUserModelID when both carry one (Chrome profiles share
    /// chrome.exe but not their id); otherwise by executable path.
    /// </summary>
    public static bool Matches(PinKey pin, WindowInfo window)
    {
        if (!string.IsNullOrWhiteSpace(pin.AppId) && !string.IsNullOrWhiteSpace(window.AppId))
            return SameNonEmpty(pin.AppId, window.AppId);
        return SameNonEmpty(pin.ExePath, window.ExePath);
    }

    /// <summary>
    /// Pins first, in their order, each with the windows that match it (a window goes to the first
    /// matching pin); then one item per remaining app in order of its first window. Windows keep
    /// their input order inside an item. A window with no key at all is its own item.
    /// </summary>
    public static IReadOnlyList<TaskbarItem> Build(IReadOnlyList<PinKey> pins, IReadOnlyList<WindowInfo> windows)
    {
        var claimed = new HashSet<nint>();
        var items = new List<TaskbarItem>();
        foreach (var p in pins)
        {
            var mine = new List<WindowInfo>();
            foreach (var w in windows)
            {
                if (!claimed.Contains(w.Handle) && Matches(p, w))
                {
                    mine.Add(w);
                    claimed.Add(w.Handle);
                }
            }
            items.Add(new TaskbarItem("pin:" + p.Pin.Target, p.Pin, mine));
        }

        var byKey = new Dictionary<string, List<WindowInfo>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var w in windows)
        {
            if (claimed.Contains(w.Handle)) continue;
            var key = KeyFor(w.AppId, w.ExePath);
            if (key.Length == 0) key = "hwnd:" + w.Handle;
            if (!byKey.TryGetValue(key, out var list))
            {
                byKey[key] = list = new List<WindowInfo>();
                order.Add(key);
            }
            list.Add(w);
        }
        foreach (var key in order) items.Add(new TaskbarItem(key, null, byKey[key]));
        return items;
    }

    private static bool SameNonEmpty(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b)
        && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
