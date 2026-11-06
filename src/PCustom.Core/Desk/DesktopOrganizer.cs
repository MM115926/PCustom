namespace PCustom.Core.Desk;

/// <summary>One desktop item and where organizing would put it.</summary>
public sealed record PlannedMove(string Source, string Target, string Category, bool IsFolder);

/// <summary>
/// Works out, before anything moves, where each desktop item goes: its category's folder, under a
/// free name ("name (2).ext") when that one is taken. Nothing is touched here.
/// </summary>
public static class DesktopOrganizer
{
    /// <param name="items">Desktop items (full path, whether it is a folder).</param>
    /// <param name="folderFor">The folder of a category's box, or null to leave that category alone.</param>
    /// <param name="exists">Whether a path is taken (file or folder).</param>
    /// <param name="excluded">Folders never moved (the boxes' own, when they sit on the desktop).</param>
    /// <param name="ruleFor">Checked first: the folder (and how to name the reason) a rule sends an item to.</param>
    public static List<PlannedMove> Plan(IEnumerable<(string Path, bool IsFolder)> items, Func<string, string?> folderFor,
        Func<string, bool> exists, bool includeFolders, ICollection<string>? excluded = null,
        Func<string, bool, (string Folder, string Label)?>? ruleFor = null)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var moves = new List<PlannedMove>();
        foreach (var (path, isFolder) in items.OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(path);
            if (name.Length == 0 || FileCategories.IsTransient(name)) continue;
            if (isFolder && (!includeFolders || excluded?.Any(e => SamePath(e, path) || IsInside(e, path)) == true)) continue;
            string category;
            string? folder;
            if (ruleFor?.Invoke(path, isFolder) is { } rule)
                (folder, category) = (rule.Folder, rule.Label);
            else
            {
                category = FileCategories.Of(name, isFolder);
                folder = folderFor(category);
            }
            if (folder is null || SamePath(folder, Path.GetDirectoryName(path) ?? "")) continue;
            if (isFolder && IsInside(path, folder)) continue;
            var target = FreeName(folder, name, isFolder, p => exists(p) || taken.Contains(p));
            taken.Add(target);
            moves.Add(new PlannedMove(path, target, category, isFolder));
        }
        return moves;
    }

    /// <summary>The name itself if free, else "name (2).ext", "name (3).ext"…</summary>
    public static string FreeName(string folder, string name, bool isFolder, Func<string, bool> taken)
    {
        var first = Path.Combine(folder, name);
        if (!taken(first)) return first;
        var stem = isFolder ? name : Path.GetFileNameWithoutExtension(name);
        var ext = isFolder ? "" : Path.GetExtension(name);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!taken(candidate)) return candidate;
        }
    }

    /// <summary>A name usable as a folder name (invalid characters dropped).</summary>
    public static string SafeFolderName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(title.Where(c => !invalid.Contains(c)).ToArray()).Trim().TrimEnd('.');
        return clean.Length == 0 ? "Caja" : clean;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    // Whether child sits inside parent (or is it).
    private static bool IsInside(string parent, string child)
    {
        var p = Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar;
        return SamePath(parent, child) || child.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }
}
