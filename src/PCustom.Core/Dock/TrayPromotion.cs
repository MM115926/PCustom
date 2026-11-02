namespace PCustom.Core.Dock;

/// <summary>
/// Which tray icons the user chose to show on the Windows 11 taskbar ("Other system tray icons"
/// switches), read from <c>HKCU\Control Panel\NotifyIconSettings\*</c>: each entry has an
/// ExecutablePath (often prefixed by a known-folder GUID) and IsPromoted = 1 when shown.
/// </summary>
public static class TrayPromotion
{
    /// <summary>
    /// Expands a leading <c>{GUID}</c> known-folder prefix. Returns null for an unknown GUID or an
    /// empty path; plain paths come back unchanged.
    /// </summary>
    public static string? ResolvePath(string? raw, IReadOnlyDictionary<Guid, string> knownFolders)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (!raw.StartsWith('{')) return raw;
        var close = raw.IndexOf('}');
        if (close < 0 || !Guid.TryParse(raw.AsSpan(0, close + 1), out var id)) return null;
        if (!knownFolders.TryGetValue(id, out var folder)) return null;
        var rest = raw[(close + 1)..].TrimStart('\\');
        return Path.Combine(folder, rest);
    }

    /// <summary>Executable paths (case-insensitive) of all promoted entries that resolve.</summary>
    public static HashSet<string> PromotedPaths(
        IEnumerable<(string? ExecutablePath, int? IsPromoted)> entries, IReadOnlyDictionary<Guid, string> knownFolders)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, promoted) in entries)
        {
            if (promoted != 1) continue;
            var resolved = ResolvePath(path, knownFolders);
            if (resolved is not null) set.Add(resolved);
        }
        return set;
    }
}
