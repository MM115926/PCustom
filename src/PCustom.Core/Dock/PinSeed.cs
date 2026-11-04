using System.Text;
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
    public static IReadOnlyList<PinnedApp> Order(string? taskbandText, IReadOnlyList<string> shortcutPaths) =>
        Order(new[] { (taskbandText ?? "", 0) }, shortcutPaths);

    /// <summary>
    /// <see cref="Order(string?, IReadOnlyList{string})"/> over the raw Favorites value. Its entries
    /// are not 2-byte aligned, so the UTF-16 names and ids are searched at even and odd byte
    /// offsets and ordered by byte position.
    /// </summary>
    public static IReadOnlyList<PinnedApp> FromFavorites(byte[]? favorites, IReadOnlyList<string> shortcutPaths)
    {
        if (favorites is null || favorites.Length < 2) return Order((string?)null, shortcutPaths);
        return Order(new[]
        {
            (Encoding.Unicode.GetString(favorites), 0),
            (Encoding.Unicode.GetString(favorites, 1, favorites.Length - 1), 1),
        }, shortcutPaths);
    }

    // Each view is the blob decoded from byte Offset; character i sits at byte 2 * i + Offset.
    // A single plain text uses Offset 0, which keeps the character order.
    private static IReadOnlyList<PinnedApp> Order(IReadOnlyList<(string Text, int Offset)> views, IReadOnlyList<string> shortcutPaths)
    {
        var ids = new Dictionary<string, (long Position, string Id)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (text, offset) in views)
        {
            foreach (Match m in AppIdPattern().Matches(text))
            {
                var at = 2L * m.Index + offset;
                if (!ids.TryGetValue(m.Value, out var seen) || at < seen.Position) ids[m.Value] = (at, m.Value);
            }
        }

        var found = ids.Values.Select(v => (v.Position, Name: v.Id, Pin: new PinnedApp(PinKind.AppId, v.Id))).ToList();
        foreach (var path in shortcutPaths)
        {
            var name = Path.GetFileName(path);
            var position = long.MaxValue;
            if (name.Length > 0)
            {
                foreach (var (text, offset) in views)
                {
                    var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
                    if (at >= 0) position = Math.Min(position, 2L * at + offset);
                }
            }
            found.Add((position, name, new PinnedApp(PinKind.Shortcut, path)));
        }
        return found
            .OrderBy(f => f.Position)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Pin)
            .ToList();
    }
}
