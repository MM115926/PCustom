using System.Globalization;
using PCustom.Core.Settings;

namespace PCustom.Core.Launcher;

/// <summary>The launcher's app history, ranked by use; pinned and hidden entries are never dropped for space.</summary>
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
            var drop = apps.Where(a => !a.Pinned && !a.Hidden && a != keep).MinBy(a => (AppUsage.Score(a, now), a.LastUsed));
            if (drop is null) break;
            apps.Remove(drop);
        }
        return changed;
    }

    /// <summary>What the menu shows: pinned first, then the most used, <paramref name="count"/> in all (pins always shown).</summary>
    public static List<RecentApp> Visible(IEnumerable<RecentApp> apps, int count, DateTimeOffset now)
    {
        var list = apps.ToList();
        var pinned = list.Where(a => a.Pinned && !a.Hidden).ToList();
        var used = list.Where(a => !a.Pinned && !a.Hidden)
            .OrderByDescending(a => AppUsage.Score(a, now))
            .ThenByDescending(a => a.LastUsed)
            .Take(Math.Max(0, count - pinned.Count));
        return pinned.Concat(used).ToList();
    }

    /// <summary>Forgets the history except pins and hidden apps (hiding is meant to last).</summary>
    public static void ClearHistory(List<RecentApp> apps) => apps.RemoveAll(a => !a.Pinned && !a.Hidden);

    /// <summary>Apps with time in front today or this week, most first (hidden ones included).</summary>
    public static List<(RecentApp App, double Minutes)> ScreenTime(IEnumerable<RecentApp> apps, DateTimeOffset now, bool week) =>
        apps.Select(a => (a, week ? AppUsage.MinutesThisWeek(a, now) : AppUsage.MinutesToday(a, now)))
            .Where(x => x.Item2 > 0)
            .OrderByDescending(x => x.Item2)
            .ToList();
}

/// <summary>All-time screen time, which outlives the app history.</summary>
public static class ScreenTime
{
    public const int MaxApps = 300;

    public static string KeyOf(RecentApp app) => $"{app.Kind}|{app.Target}";

    public static void Add(LauncherSettings settings, RecentApp app, TimeSpan span, DateTimeOffset now)
    {
        if (span <= TimeSpan.Zero) return;
        settings.ScreenTimeSince ??= now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var key = KeyOf(app);
        if (!settings.ScreenTotals.TryGetValue(key, out var total))
        {
            // Full: the smallest total gives way (it is the least telling).
            if (settings.ScreenTotals.Count >= MaxApps)
                settings.ScreenTotals.Remove(settings.ScreenTotals.MinBy(kv => kv.Value.Minutes).Key);
            total = new ScreenTotal();
            settings.ScreenTotals[key] = total;
        }
        if (!string.IsNullOrWhiteSpace(app.Name)) total.Name = app.Name;
        total.Minutes += span.TotalMinutes;

        var today = DayKey(now);
        if (!settings.ScreenDays.TryGetValue(today, out var day))
        {
            settings.ScreenDays[today] = day = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var oldest = DayKey(now.AddDays(-KeptDays + 1));
            foreach (var old in settings.ScreenDays.Keys.Where(d => string.CompareOrdinal(d, oldest) < 0).ToList())
                settings.ScreenDays.Remove(old);
        }
        day[key] = day.GetValueOrDefault(key) + span.TotalMinutes;
    }

    /// <summary>Days kept in <see cref="LauncherSettings.ScreenDays"/>: this week and the one before.</summary>
    public const int KeptDays = 14;

    /// <summary>The Monday starting the week of <paramref name="t"/>.</summary>
    public static DateTime MondayOf(DateTimeOffset t) => t.Date.AddDays(-(((int)t.DayOfWeek + 6) % 7));

    /// <summary>Minutes in front on each day of the week starting on <paramref name="monday"/>, Monday first.</summary>
    public static double[] DayTotals(LauncherSettings settings, DateTime monday) =>
        Enumerable.Range(0, 7)
            .Select(i => settings.ScreenDays.TryGetValue(DayKey(monday.AddDays(i)), out var d) ? d.Values.Sum() : 0)
            .ToArray();

    /// <summary>Every app's minutes in the week starting on <paramref name="monday"/>, most first.</summary>
    public static List<(string Name, double Minutes)> WeekApps(LauncherSettings settings, DateTime monday)
    {
        var sums = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < 7; i++)
        {
            if (!settings.ScreenDays.TryGetValue(DayKey(monday.AddDays(i)), out var d)) continue;
            foreach (var (key, minutes) in d) sums[key] = sums.GetValueOrDefault(key) + minutes;
        }
        return sums.Where(kv => kv.Value > 0)
            .Select(kv => (Name: settings.ScreenTotals.TryGetValue(kv.Key, out var t) && t.Name.Length > 0 ? t.Name : NameOf(kv.Key), kv.Value))
            .OrderByDescending(x => x.Value)
            .Select(x => (x.Name, x.Value))
            .ToList();
    }

    /// <summary>
    /// How this week compares with the last one so far: "+15 % que la semana pasada" against the
    /// same days of last week; null without last week's record.
    /// </summary>
    public static string? Compare(LauncherSettings settings, DateTimeOffset now)
    {
        var monday = MondayOf(now);
        var days = (now.Date - monday).Days + 1;
        var before = DayTotals(settings, monday.AddDays(-7)).Take(days).Sum();
        if (before < 1) return null;
        var current = DayTotals(settings, monday).Take(days).Sum();
        var change = (int)Math.Round((current - before) / before * 100);
        return change == 0 ? "Igual que la semana pasada"
            : $"{(change > 0 ? "+" : "−")}{Math.Abs(change)} % que la semana pasada";
    }

    /// <summary>
    /// The summary of the week that just ended, once per week (marks it shown): its total and the
    /// three apps used most. Null when it was shown already or nothing was counted.
    /// </summary>
    public static (string Title, string Detail)? TakeWeekSummary(LauncherSettings settings, DateTimeOffset now)
    {
        var monday = MondayOf(now);
        var thisWeek = DayKey(monday);
        if (settings.WeekSummaryShown == thisWeek) return null;
        var apps = WeekApps(settings, monday.AddDays(-7));
        var total = apps.Sum(a => a.Minutes);
        if (total < 1) return null;
        settings.WeekSummaryShown = thisWeek;
        var top = string.Join(" · ", apps.Take(3).Select(a => $"{a.Name} {AppUsage.FormatMinutes(a.Minutes)}"));
        return ($"La semana pasada: {AppUsage.FormatMinutes(total)}", top);
    }

    private static string NameOf(string key)
    {
        var target = key[(key.IndexOf('|') + 1)..];
        return Path.GetFileNameWithoutExtension(target);
    }

    private static string DayKey(DateTimeOffset t) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string DayKey(DateTime t) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Every app's all-time minutes, most first.</summary>
    public static List<(string Name, double Minutes)> AllTime(LauncherSettings settings) =>
        settings.ScreenTotals.Values.Where(t => t.Minutes > 0)
            .Select(t => (t.Name, t.Minutes)).OrderByDescending(t => t.Minutes).ToList();
}

/// <summary>
/// How much an app is used: minutes in front, plus a share of the minutes it stays open behind
/// (a terminal left working), carried from day to day and fading with a one-month half-life, so the
/// ranking builds up and only slowly forgets apps no longer used. A day adds at most
/// <see cref="DailyCapMinutes"/>, so one long session with an app opened once does not outrank the
/// apps used every day.
/// </summary>
public static class AppUsage
{
    public const double HalfLifeDays = 30;
    public const double DailyCapMinutes = 120;
    /// <summary>An open window behind others counts this much of a minute in front.</summary>
    public const double OpenWeight = 0.25;

    public static double Score(RecentApp app, DateTimeOffset now)
    {
        if (app.Score <= 0 || !double.IsFinite(app.Score)) return 0;
        var days = (now - app.ScoredAt).TotalDays;
        return days <= 0 ? app.Score : app.Score * Math.Pow(0.5, days / HalfLifeDays);
    }

    /// <summary>Time in front: counts in full, and as screen time.</summary>
    public static void Accrue(RecentApp app, TimeSpan span, DateTimeOffset now)
    {
        if (span <= TimeSpan.Zero) return;
        StartDay(app, now);
        var minutes = span.TotalMinutes;
        app.TodayMinutes += minutes;
        AddScore(app, minutes, now);
        var week = WeekOf(now);
        if (app.Week != week)
        {
            app.Week = week;
            app.WeekMinutes = 0;
        }
        app.WeekMinutes += minutes;
        app.LastUsed = now;
    }

    /// <summary>Time open behind other windows: counts at <see cref="OpenWeight"/>, never as screen time.</summary>
    public static void AccrueOpen(RecentApp app, TimeSpan span, DateTimeOffset now)
    {
        if (span <= TimeSpan.Zero) return;
        StartDay(app, now);
        AddScore(app, span.TotalMinutes * OpenWeight, now);
    }

    private static void StartDay(RecentApp app, DateTimeOffset now)
    {
        var day = DayOf(now);
        if (app.Day == day) return;
        app.Day = day;
        app.TodayMinutes = 0;
        app.TodayCounted = 0;
    }

    private static void AddScore(RecentApp app, double minutes, DateTimeOffset now)
    {
        var counted = Math.Clamp(DailyCapMinutes - app.TodayCounted, 0, minutes);
        app.TodayCounted += counted;
        app.Score = Score(app, now) + counted;
        app.ScoredAt = now;
    }

    public static double MinutesToday(RecentApp app, DateTimeOffset now) =>
        app.Day == DayOf(now) ? app.TodayMinutes : 0;

    public static double MinutesThisWeek(RecentApp app, DateTimeOffset now) =>
        app.Week == WeekOf(now) ? app.WeekMinutes : 0;

    /// <summary>"1 h 05 min", "12 min"; under a minute reads "<1 min".</summary>
    public static string FormatMinutes(double minutes)
    {
        if (minutes < 1) return "<1 min";
        var total = (int)Math.Round(minutes);
        return total < 60 ? $"{total} min" : $"{total / 60} h {total % 60:00} min";
    }

    private static string WeekOf(DateTimeOffset t) =>
        DayOf(t.AddDays(-(((int)t.DayOfWeek + 6) % 7)));

    private static string DayOf(DateTimeOffset t) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
