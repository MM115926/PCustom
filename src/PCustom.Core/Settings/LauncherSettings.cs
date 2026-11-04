namespace PCustom.Core.Settings;

/// <summary>An app opened recently; <see cref="Target"/> follows <see cref="PinnedApp"/> (AppUserModelID or .exe path).</summary>
public sealed class RecentApp
{
    public PinKind Kind { get; set; }
    public string Target { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset LastUsed { get; set; }
    public bool Pinned { get; set; }

    /// <summary>Use in minutes as of <see cref="ScoredAt"/>; it fades over time (see AppUsage).</summary>
    public double Score { get; set; }
    public DateTimeOffset ScoredAt { get; set; }

    /// <summary>Minutes in front on <see cref="Day"/> (yyyy-MM-dd).</summary>
    public double TodayMinutes { get; set; }
    public string? Day { get; set; }

    /// <summary>Minutes added to <see cref="Score"/> on <see cref="Day"/>, in front or open behind (capped per day).</summary>
    public double TodayCounted { get; set; }

    /// <summary>Minutes in front in the week starting on <see cref="Week"/> (a Monday, yyyy-MM-dd).</summary>
    public double WeekMinutes { get; set; }
    public string? Week { get; set; }

    /// <summary>Never offered in the menu, though its time still counts; survives clearing the history.</summary>
    public bool Hidden { get; set; }
}

/// <summary>All-time minutes in front for one app (kept apart from the history, which drops apps).</summary>
public sealed class ScreenTotal
{
    public string Name { get; set; } = "";
    public double Minutes { get; set; }
}

/// <summary>The floating launcher square: placement, size, pins and the app-use history.</summary>
public sealed class LauncherSettings : IFloatingSpot
{
    public const double MinSize = 10;
    public const double MaxSize = 40;
    public const double DefaultSize = 14;

    public bool Enabled { get; set; } = true;

    /// <summary>Windows device name of the monitor holding the square; null means the primary.</summary>
    public string? Monitor { get; set; }

    /// <summary>Center of the square as fractions (0..1) of the monitor's work area.</summary>
    public double X { get; set; } = 0.99;

    public double Y { get; set; } = 0.6;

    /// <summary>Side of the square, in DIP.</summary>
    public double Size { get; set; } = DefaultSize;

    /// <summary>Claude Code session ids kept at the top of the list.</summary>
    public List<string> PinnedSessions { get; set; } = new();

    public List<RecentApp> RecentApps { get; set; } = new();

    /// <summary>All-time screen time per app, keyed by "Kind|Target"; clearing the history keeps it.</summary>
    public Dictionary<string, ScreenTotal> ScreenTotals { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The day screen time started being counted (yyyy-MM-dd).</summary>
    public string? ScreenTimeSince { get; set; }

    /// <summary>Minutes in front per day (yyyy-MM-dd), per app ("Kind|Target"), for the last two weeks.</summary>
    public Dictionary<string, Dictionary<string, double>> ScreenDays { get; set; } = new();

    /// <summary>Where the lyrics window was left (screen DIP, top-left); null until moved.</summary>
    public double? LyricsLeft { get; set; }
    public double? LyricsTop { get; set; }

    /// <summary>The lyrics window stays above other windows.</summary>
    public bool LyricsOnTop { get; set; } = true;

    /// <summary>The quick note, as typed.</summary>
    public string Note { get; set; } = "";

    /// <summary>The week (its Monday) whose summary was last shown.</summary>
    public string? WeekSummaryShown { get; set; }

    /// <summary>Repairs hand-edited or corrupt values in place.</summary>
    public void Normalize()
    {
        X = double.IsFinite(X) ? Math.Clamp(X, 0, 1) : 0.99;
        Y = double.IsFinite(Y) ? Math.Clamp(Y, 0, 1) : 0.6;
        Size = double.IsFinite(Size) ? Math.Clamp(Size, MinSize, MaxSize) : DefaultSize;
        PinnedSessions ??= new();
        Note ??= "";
        RecentApps ??= new();
        RecentApps.RemoveAll(a => a is null || string.IsNullOrWhiteSpace(a.Target));
        ScreenTotals = ScreenTotals is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : new(ScreenTotals.Where(kv => kv.Value is not null && double.IsFinite(kv.Value.Minutes) && kv.Value.Minutes > 0),
                StringComparer.OrdinalIgnoreCase);
        // Time counted before the all-time total existed: what this week's figures still hold.
        foreach (var a in RecentApps.Where(a => a.WeekMinutes > 0))
        {
            var key = PCustom.Core.Launcher.ScreenTime.KeyOf(a);
            if (!ScreenTotals.ContainsKey(key)) ScreenTotals[key] = new ScreenTotal { Name = a.Name, Minutes = a.WeekMinutes };
        }
        ScreenTimeSince ??= RecentApps.Where(a => a.Day is not null).Select(a => a.Day!).Min();
        ScreenDays = ScreenDays is null
            ? new()
            : ScreenDays.Where(kv => kv.Value is not null)
                .ToDictionary(kv => kv.Key, kv => new Dictionary<string, double>(
                    kv.Value.Where(m => double.IsFinite(m.Value) && m.Value > 0), StringComparer.OrdinalIgnoreCase));
        // Days counted before the daily record existed: today's figures still hold them.
        if (ScreenDays.Count == 0)
        {
            foreach (var a in RecentApps.Where(a => a.Day is not null && a.TodayMinutes > 0))
            {
                if (!ScreenDays.TryGetValue(a.Day!, out var day))
                    ScreenDays[a.Day!] = day = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                day[PCustom.Core.Launcher.ScreenTime.KeyOf(a)] = a.TodayMinutes;
            }
        }
    }
}
