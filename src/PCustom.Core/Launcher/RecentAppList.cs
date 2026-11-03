using System.Globalization;
using PCustom.Core.Settings;

namespace PCustom.Core.Launcher;

/// <summary>The launcher's app history, ranked by use; pinned entries are never dropped for space.</summary>
public static class RecentAppList
{
    public const int MaxKept = 30;

    public static RecentApp? Find(List<RecentApp> apps, PinKind kind, string target) =>
        apps.Find(a => a.Kind == kind && string.Equals(a.Target, target, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Records that the app is in front (adding it if new). Returns true when the list changed shape
    /// (an app added, renamed or dropped); a plain timestamp update returns false.
    /// </summary>
    public static bool Touch(List<RecentApp> apps, PinKind kind, string target, string name, DateTimeOffset now) =>
        Touch(apps, kind, target, name, now, out _);

    public static bool Touch(List<RecentApp> apps, PinKind kind, string target, string name, DateTimeOffset now,
        out RecentApp app)
    {
        var changed = false;
        var found = Find(apps, kind, target);
        if (found is null)
        {
            found = new RecentApp { Kind = kind, Target = target };
            apps.Add(found);
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(name) && found.Name != name)
        {
            found.Name = name;
            changed = true;
        }
        found.LastUsed = now;
        app = found;
        // The least used app makes room, never the one just opened (it has no use yet).
        while (apps.Count > MaxKept)
        {
            var keep = found;
            var drop = apps.Where(a => !a.Pinned && a != keep).MinBy(a => (AppUsage.Score(a, now), a.LastUsed));
            if (drop is null) break;
            apps.Remove(drop);
        }
        return changed;
    }

    /// <summary>What the menu shows: pinned first, then the most used, <paramref name="count"/> in all (pins always shown).</summary>
    public static List<RecentApp> Visible(IEnumerable<RecentApp> apps, int count, DateTimeOffset now)
    {
        var list = apps.ToList();
        var pinned = list.Where(a => a.Pinned).ToList();
        var used = list.Where(a => !a.Pinned)
            .OrderByDescending(a => AppUsage.Score(a, now))
            .ThenByDescending(a => a.LastUsed)
            .Take(Math.Max(0, count - pinned.Count));
        return pinned.Concat(used).ToList();
    }

    /// <summary>Forgets the unpinned history.</summary>
    public static void ClearHistory(List<RecentApp> apps) => apps.RemoveAll(a => !a.Pinned);
}

/// <summary>
/// How much an app is used: minutes in front, fading with a one-week half-life so habits outrank
/// old binges. A day adds at most <see cref="DailyCapMinutes"/>, so one long session with an app
/// opened once does not outrank the apps used every day.
/// </summary>
public static class AppUsage
{
    public const double HalfLifeDays = 7;
    public const double DailyCapMinutes = 120;

    public static double Score(RecentApp app, DateTimeOffset now)
    {
        if (app.Score <= 0 || !double.IsFinite(app.Score)) return 0;
        var days = (now - app.ScoredAt).TotalDays;
        return days <= 0 ? app.Score : app.Score * Math.Pow(0.5, days / HalfLifeDays);
    }

    public static void Accrue(RecentApp app, TimeSpan span, DateTimeOffset now)
    {
        if (span <= TimeSpan.Zero) return;
        var day = DayOf(now);
        if (app.Day != day)
        {
            app.Day = day;
            app.TodayMinutes = 0;
        }
        var minutes = span.TotalMinutes;
        var counted = Math.Clamp(DailyCapMinutes - app.TodayMinutes, 0, minutes);
        app.TodayMinutes += minutes;
        app.Score = Score(app, now) + counted;
        app.ScoredAt = now;
        app.LastUsed = now;
    }

    public static double MinutesToday(RecentApp app, DateTimeOffset now) =>
        app.Day == DayOf(now) ? app.TodayMinutes : 0;

    /// <summary>"1 h 05 min", "12 min"; under a minute reads "<1 min".</summary>
    public static string FormatMinutes(double minutes)
    {
        if (minutes < 1) return "<1 min";
        var total = (int)Math.Round(minutes);
        return total < 60 ? $"{total} min" : $"{total / 60} h {total % 60:00} min";
    }

    private static string DayOf(DateTimeOffset t) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
