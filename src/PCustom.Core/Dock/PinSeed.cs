using System.Text.RegularExpressions;
using PCustom.Core.Settings;

namespace PCustom.Core.Dock;

public static partial class PinSeed
{
    // PackageFamilyName (name + "_" + 13-char publisher hash) + "!" + application id.
    [GeneratedRegex(@"[A-Za-z0-9][A-Za-z0-9.\-]*_[a-z0-9]{13}![A-Za-z0-9][A-Za-z0-9.\-_]*")]
    private static partial Regex AppIdPattern();

    /// <summary>
    /// Seeds the dock pins from the Windows taskbar. <paramref name="taskbandText"/> is the
    /// <c>HKCU\...\Explorer\Taskband\Favorites</c> value decoded as UTF-16; it names Store/packaged
    /// pins by AppUserModelID and desktop pins by .lnk file name, in taskbar order.
    /// <paramref name="shortcutPaths"/> are the .lnk files in the "User Pinned\TaskBar" folder.
    /// Items are ordered by first position in the text; shortcuts not found there go last, by name.
    /// Duplicate AppUserModelIDs are kept once.
    /// </summary>
    public static IReadOnlyList<PinnedApp> Order(string? taskbandText, IReadOnlyList<string> shortcutPaths)
    {
        var text = taskbandText ?? "";
        var found = new List<(int Position, string Name, PinnedApp Pin)>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in AppIdPattern().Matches(text))
        {
            if (seenIds.Add(m.Value)) found.Add((m.Index, m.Value, new PinnedApp(PinKind.AppId, m.Value)));
        }
        foreach (var path in shortcutPaths)
        {
            var name = Path.GetFileName(path);
            var at = name.Length == 0 ? -1 : text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            found.Add((at < 0 ? int.MaxValue : at, name, new PinnedApp(PinKind.Shortcut, path)));
        }
        return found
            .OrderBy(f => f.Position)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Pin)
            .ToList();
    }
}
