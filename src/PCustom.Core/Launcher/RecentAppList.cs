using PCustom.Core.Settings;

namespace PCustom.Core.Launcher;

/// <summary>Most-recently-used list of apps; pinned entries are never dropped for space.</summary>
public static class RecentAppList
{
    public const int MaxKept = 30;

    /// <summary>Moves the app to the front (adding it if new). Returns false when nothing changed.</summary>
    public static bool Touch(List<RecentApp> apps, PinKind kind, string target, string name, DateTimeOffset now)
    {
        var existing = apps.FindIndex(a => a.Kind == kind && string.Equals(a.Target, target, StringComparison.OrdinalIgnoreCase));
        if (existing == 0 && apps[0].Name == name)
        {
            apps[0].LastUsed = now;
            return false;
        }
        RecentApp app;
        if (existing >= 0)
        {
            app = apps[existing];
            apps.RemoveAt(existing);
        }
        else
        {
            app = new RecentApp { Kind = kind, Target = target };
        }
        if (!string.IsNullOrWhiteSpace(name)) app.Name = name;
        app.LastUsed = now;
        apps.Insert(0, app);
        while (apps.Count > MaxKept)
        {
            var drop = apps.FindLastIndex(a => !a.Pinned);
            if (drop < 0) break;
            apps.RemoveAt(drop);
        }
        return true;
    }

    /// <summary>What the menu shows: pinned first, then the most recent, <paramref name="count"/> in all (pins always shown).</summary>
    public static List<RecentApp> Visible(IEnumerable<RecentApp> apps, int count)
    {
        var list = apps.ToList();
        var pinned = list.Where(a => a.Pinned).ToList();
        var recent = list.Where(a => !a.Pinned).OrderByDescending(a => a.LastUsed)
            .Take(Math.Max(0, count - pinned.Count));
        return pinned.Concat(recent).ToList();
    }

    /// <summary>Forgets the unpinned history.</summary>
    public static void ClearHistory(List<RecentApp> apps) => apps.RemoveAll(a => !a.Pinned);
}
