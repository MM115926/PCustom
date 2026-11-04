using PCustom.Core.Launcher;
using PCustom.Core.Settings;

namespace PCustom.Tests;

public class LauncherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 18, 0, 0, TimeSpan.Zero);
    private const string Id = "48c58dd5-3fc0-4c44-810b-e11528fbe5f7";

    [Fact]
    public void Summarize_takes_the_cwd_and_the_last_ai_title()
    {
        var (cwd, title) = ClaudeSessions.Summarize(new[]
        {
            "{\"type\":\"mode\",\"mode\":\"normal\"}",
            "{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"hola\"},\"cwd\":\"C:\\\\Users\\\\m\\\\Game\"}",
            "{\"type\":\"ai-title\",\"aiTitle\":\"Primero\"}",
            "{\"type\":\"ai-title\",\"aiTitle\":\"Estado del juego\"}",
        });
        Assert.Equal(@"C:\Users\m\Game", cwd);
        Assert.Equal("Estado del juego", title);
    }

    [Fact]
    public void Summarize_falls_back_to_the_first_typed_prompt()
    {
        var (_, title) = ClaudeSessions.Summarize(new[]
        {
            "{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"<command-name>/clear</command-name>\"},\"cwd\":\"C:\\\\x\"}",
            "{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":[{\"type\":\"tool_result\"}]}}",
            "{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"  arregla\\n el   dock \"}}",
        });
        Assert.Equal("arregla el dock", title);
    }

    [Fact]
    public void Summarize_survives_a_truncated_line_and_no_title()
    {
        var (cwd, title) = ClaudeSessions.Summarize(new[] { "{\"type\":\"ai-title\",\"aiTi", "{\"cwd\":" });
        Assert.Null(cwd);
        Assert.Equal(ClaudeSessions.UntitledTitle, title);
    }

    [Fact]
    public void Running_record_is_read_and_garbage_is_ignored()
    {
        var r = ClaudeSessions.ReadRunning(
            $"{{\"pid\":33800,\"sessionId\":\"{Id}\",\"cwd\":\"C:\\\\x\",\"name\":\"pc\",\"status\":\"busy\"}}");
        Assert.Equal(new ClaudeRunning(Id, 33800, "busy", @"C:\x", "pc"), r);
        Assert.True(r!.IsBusy);
        Assert.Equal("", ClaudeSessions.ReadRunning($"{{\"pid\":1,\"sessionId\":\"{Id}\"}}")!.Status);
        Assert.Null(ClaudeSessions.ReadRunning("{\"pid\":\"x\"}"));
        Assert.Null(ClaudeSessions.ReadRunning("not json"));
    }

    private static ClaudeRunning Run(string id, string status) =>
        new(id, int.Parse(id[1..]), status, @"C:\x", id);

    [Fact]
    public void Attention_alerts_when_a_working_session_stops_and_clears_when_it_works_again()
    {
        var a = new ClaudeAttention();
        Assert.Equal((false, 0), a.Apply(new[] { Run("s1", "busy"), Run("s2", "idle") }, T0));
        // s2 was already idle at start: no alert. s1 stops working: alert.
        Assert.Equal((true, 1), a.Apply(new[] { Run("s1", "idle"), Run("s2", "idle") }, T0.AddMinutes(1)));
        Assert.Equal("s1", Assert.Single(a.Waiting).Session.SessionId);
        Assert.Equal((false, 0), a.Apply(new[] { Run("s1", "waiting"), Run("s2", "idle") }, T0.AddMinutes(2)));
        Assert.Equal((true, 0), a.Apply(new[] { Run("s1", "busy") }, T0.AddMinutes(3)));
        Assert.Empty(a.Waiting);
    }

    [Fact]
    public void Attention_forgets_ended_and_dismissed_sessions()
    {
        var a = new ClaudeAttention();
        a.Apply(new[] { Run("s1", "busy"), Run("s2", "busy") }, T0);
        a.Apply(new[] { Run("s1", "idle"), Run("s2", "idle") }, T0);
        Assert.Equal(2, a.Waiting.Count);
        Assert.True(a.Dismiss(2));
        Assert.Equal((true, 0), a.Apply(new[] { Run("s2", "idle") }, T0));
        Assert.Empty(a.Waiting);
    }

    [Fact]
    public void Song_change_skips_the_song_at_start_and_repeats_of_the_same_song()
    {
        var s = new SongChange();
        Assert.False(s.IsNew("A", "X"));
        Assert.False(s.IsNew("A", "X"));
        Assert.False(s.IsNew(null, null));
        Assert.False(s.IsNew("A", "X"));
        Assert.True(s.IsNew("B", "X"));
        Assert.True(s.IsNew("B", "Y"));
        Assert.True(s.IsNew("A", "X"));
    }

    [Fact]
    public void Attention_drops_an_alert_left_unseen_for_half_an_hour()
    {
        var a = new ClaudeAttention();
        a.Apply(new[] { Run("s1", "busy") }, T0);
        a.Apply(new[] { Run("s1", "idle") }, T0);
        Assert.Equal((false, 0), a.Apply(new[] { Run("s1", "idle") }, T0.AddMinutes(29)));
        Assert.Single(a.Waiting);
        Assert.Equal((true, 0), a.Apply(new[] { Run("s1", "idle") }, T0 + ClaudeAttention.MaxAge));
        Assert.Empty(a.Waiting);
        // It stays gone while the session sits idle; the next finished turn alerts again.
        Assert.Equal((false, 0), a.Apply(new[] { Run("s1", "idle") }, T0.AddMinutes(40)));
        a.Apply(new[] { Run("s1", "busy") }, T0.AddMinutes(41));
        Assert.Equal((true, 1), a.Apply(new[] { Run("s1", "idle") }, T0.AddMinutes(42)));
    }

    [Fact]
    public void Attention_tracks_each_process_of_a_session_resumed_twice()
    {
        var a = new ClaudeAttention();
        var stale = new ClaudeRunning("s1", 10, "idle", @"C:\x", "old-tab");
        var live = new ClaudeRunning("s1", 20, "busy", @"C:\x", "new-tab");
        a.Apply(new[] { stale, live }, T0);
        // The busy terminal stops: the alert names it, not the idle twin.
        Assert.Equal((true, 1), a.Apply(new[] { stale, live with { Status = "idle" } }, T0.AddMinutes(1)));
        var w = Assert.Single(a.Waiting);
        Assert.Equal(20, w.Session.Pid);
        Assert.Equal("new-tab", w.Session.Name);
    }

    [Theory]
    [InlineData("claude", true)]
    [InlineData("Claude", true)]
    [InlineData("claude.exe.old.1793724427313.2788", true)]
    [InlineData("claude-helper", false)]
    [InlineData("node", false)]
    public void Claude_process_names_include_one_renamed_by_an_update(string name, bool expected) =>
        Assert.Equal(expected, ClaudeSessions.IsClaudeProcessName(name));

    [Fact]
    public void First_cwd_stops_at_the_first_line_naming_a_folder()
    {
        IEnumerable<string> Lines()
        {
            yield return "{\"type\":\"mode\"}";
            yield return "{\"cwd\":\"C:\\\\a\"}";
            throw new InvalidOperationException("read past the first cwd");
        }
        Assert.Equal(@"C:\a", ClaudeSessions.FirstCwd(Lines()));
    }

    [Fact]
    public void Resume_tab_quotes_the_folder_and_strips_separators_from_the_title()
    {
        var args = ClaudeCommand.ResumeTab(@"C:\Users\m\My Game", "a;b \"c\"", Id);
        Assert.Equal(
            "-w 0 new-tab -d \"C:\\Users\\m\\My Game\" --title \"a,b c\" " +
            $"powershell.exe -NoExit -Command claude --dangerously-skip-permissions --resume {Id}", args);
        Assert.Contains("-d \"D:\\.\"", ClaudeCommand.NewTab(@"D:\", "x"));
        Assert.Throws<ArgumentException>(() => ClaudeCommand.ResumeTab(@"C:\x", "t", "1; rm -rf"));
    }

    [Fact]
    public void Touch_adds_once_and_caps_the_history_dropping_the_least_used_but_never_pins()
    {
        var apps = new List<RecentApp>();
        Assert.True(RecentAppList.Touch(apps, PinKind.Shortcut, @"C:\a.exe", "A", T0));
        Assert.True(RecentAppList.Touch(apps, PinKind.AppId, "B!App", "B", T0.AddMinutes(1)));
        Assert.False(RecentAppList.Touch(apps, PinKind.Shortcut, @"c:\A.EXE", "A", T0.AddMinutes(2)));
        Assert.Equal(new[] { "A", "B" }, apps.Select(a => a.Name));
        Assert.Equal(T0.AddMinutes(2), apps[0].LastUsed);

        apps[1].Pinned = true;
        AppUsage.Accrue(apps[0], TimeSpan.FromMinutes(30), T0.AddMinutes(3));
        for (var i = 0; i < RecentAppList.MaxKept + 5; i++)
            RecentAppList.Touch(apps, PinKind.Shortcut, $@"C:\{i}.exe", $"{i}", T0.AddMinutes(10 + i));
        Assert.Equal(RecentAppList.MaxKept, apps.Count);
        Assert.Contains(apps, a => a.Name == "B");
        Assert.Contains(apps, a => a.Name == "A");
        Assert.Contains(apps, a => a.Name == $"{RecentAppList.MaxKept + 4}");
    }

    [Fact]
    public void Visible_puts_pins_first_then_the_most_used_and_clear_keeps_pins()
    {
        var apps = new List<RecentApp>
        {
            new() { Target = "1", Name = "once", LastUsed = T0.AddHours(2) },
            new() { Target = "2", Name = "daily", LastUsed = T0 },
            new() { Target = "3", Name = "pin", LastUsed = T0.AddHours(-5), Pinned = true },
        };
        for (var d = 0; d < 5; d++) AppUsage.Accrue(apps[1], TimeSpan.FromMinutes(40), T0.AddDays(d - 5));
        AppUsage.Accrue(apps[0], TimeSpan.FromMinutes(2), T0.AddHours(2));
        Assert.Equal(new[] { "pin", "daily" }, RecentAppList.Visible(apps, 2, T0.AddHours(3)).Select(a => a.Name));
        RecentAppList.ClearHistory(apps);
        Assert.Equal(new[] { "pin" }, apps.Select(a => a.Name));
    }

    [Fact]
    public void One_long_session_does_not_outrank_an_app_used_every_day()
    {
        var binge = new RecentApp { Name = "binge" };
        var daily = new RecentApp { Name = "daily" };
        AppUsage.Accrue(binge, TimeSpan.FromHours(6), T0);
        for (var d = 0; d < 7; d++) AppUsage.Accrue(daily, TimeSpan.FromMinutes(45), T0.AddDays(d - 6));
        Assert.Equal(AppUsage.DailyCapMinutes, AppUsage.Score(binge, T0), 3);
        Assert.True(AppUsage.Score(daily, T0) > AppUsage.Score(binge, T0));
    }

    [Fact]
    public void Hidden_apps_leave_the_menu_but_keep_their_time_and_survive_clearing()
    {
        var apps = new List<RecentApp>
        {
            new() { Target = "1", Name = "hidden", Hidden = true },
            new() { Target = "2", Name = "shown" },
        };
        AppUsage.Accrue(apps[0], TimeSpan.FromMinutes(50), T0);
        AppUsage.Accrue(apps[1], TimeSpan.FromMinutes(5), T0);
        Assert.Equal(new[] { "shown" }, RecentAppList.Visible(apps, 8, T0).Select(a => a.Name));
        Assert.Equal(new[] { "hidden", "shown" }, RecentAppList.ScreenTime(apps, T0, week: false).Select(x => x.App.Name));
        RecentAppList.ClearHistory(apps);
        Assert.Equal(new[] { "hidden" }, apps.Select(a => a.Name));
    }

    [Fact]
    public void All_time_total_outlives_the_history_and_records_its_start()
    {
        var s = new LauncherSettings();
        RecentAppList.Touch(s.RecentApps, PinKind.Shortcut, @"C:\a.exe", "A", T0, out var a);
        RecentAppList.Touch(s.RecentApps, PinKind.Shortcut, @"C:\b.exe", "B", T0, out var b);
        ScreenTime.Add(s, a, TimeSpan.FromMinutes(10), T0);
        ScreenTime.Add(s, b, TimeSpan.FromMinutes(30), T0.AddDays(2));
        ScreenTime.Add(s, a, TimeSpan.FromMinutes(5), T0.AddDays(9));
        RecentAppList.ClearHistory(s.RecentApps);
        Assert.Equal(new[] { ("B", 30.0), ("A", 15.0) }, ScreenTime.AllTime(s));
        Assert.Equal("2026-11-02", s.ScreenTimeSince);
    }

    [Fact]
    public void Normalize_seeds_the_total_from_time_counted_before_it_existed()
    {
        var app = new RecentApp { Kind = PinKind.AppId, Target = "X!App", Name = "X" };
        AppUsage.Accrue(app, TimeSpan.FromMinutes(12), T0);
        var s = new LauncherSettings { RecentApps = { app }, ScreenTotals = null! };
        s.Normalize();
        Assert.Equal(12, s.ScreenTotals["AppId|X!App"].Minutes, 3);
        Assert.Equal("2026-11-02", s.ScreenTimeSince);
        s.ScreenTotals["AppId|X!App"].Minutes = 50;
        s.Normalize();
        Assert.Equal(50, s.ScreenTotals["AppId|X!App"].Minutes, 3);
    }

    [Fact]
    public void Week_minutes_start_over_on_monday()
    {
        // T0 is Monday 2 November 2026.
        var app = new RecentApp();
        AppUsage.Accrue(app, TimeSpan.FromMinutes(20), T0.AddDays(-1));
        AppUsage.Accrue(app, TimeSpan.FromMinutes(15), T0);
        AppUsage.Accrue(app, TimeSpan.FromMinutes(10), T0.AddDays(3));
        Assert.Equal(25, AppUsage.MinutesThisWeek(app, T0.AddDays(3)), 3);
        Assert.Equal(0, AppUsage.MinutesThisWeek(app, T0.AddDays(7)));
        Assert.Empty(RecentAppList.ScreenTime(new[] { app }, T0.AddDays(7), week: true));
    }

    [Fact]
    public void Open_time_counts_a_quarter_shares_the_daily_cap_and_is_not_screen_time()
    {
        var app = new RecentApp();
        AppUsage.AccrueOpen(app, TimeSpan.FromHours(2), T0);
        Assert.Equal(30, AppUsage.Score(app, T0), 3);
        Assert.Equal(0, AppUsage.MinutesToday(app, T0));
        AppUsage.Accrue(app, TimeSpan.FromMinutes(100), T0.AddHours(2));
        AppUsage.AccrueOpen(app, TimeSpan.FromHours(4), T0.AddHours(3));
        Assert.Equal(AppUsage.DailyCapMinutes, AppUsage.Score(app, T0.AddHours(3)), 0);
        Assert.Equal(100, AppUsage.MinutesToday(app, T0.AddHours(3)), 3);
    }

    [Fact]
    public void Use_builds_up_over_days_instead_of_starting_over()
    {
        var app = new RecentApp();
        AppUsage.Accrue(app, TimeSpan.FromMinutes(60), T0);
        AppUsage.Accrue(app, TimeSpan.FromMinutes(60), T0.AddDays(1));
        // The new day adds to yesterday's use: only the one-month fade takes a little away.
        Assert.True(AppUsage.Score(app, T0.AddDays(1)) > 115);
    }

    [Fact]
    public void Use_fades_by_half_each_half_life_and_today_resets_at_midnight()
    {
        var app = new RecentApp();
        AppUsage.Accrue(app, TimeSpan.FromMinutes(30), T0);
        AppUsage.Accrue(app, TimeSpan.FromMinutes(10), T0.AddMinutes(30));
        Assert.Equal(40, AppUsage.MinutesToday(app, T0.AddMinutes(31)), 3);
        Assert.Equal(20, AppUsage.Score(app, T0.AddMinutes(30).AddDays(AppUsage.HalfLifeDays)), 1);
        Assert.Equal(0, AppUsage.MinutesToday(app, T0.AddDays(1)));
        Assert.Equal("<1 min", AppUsage.FormatMinutes(0.4));
        Assert.Equal("45 min", AppUsage.FormatMinutes(45));
        Assert.Equal("1 h 05 min", AppUsage.FormatMinutes(65));
    }

    [Fact]
    public void Relative_time_reads_naturally()
    {
        Assert.Equal("ahora", RelativeTime.Format(T0, T0.AddSeconds(30)));
        Assert.Equal("hace 5 min", RelativeTime.Format(T0, T0.AddMinutes(5)));
        Assert.Equal("hace 3 días", RelativeTime.Format(T0, T0.AddDays(3)));
    }

    [Fact]
    public void Normalize_repairs_out_of_range_values()
    {
        var s = new LauncherSettings { X = double.NaN, Y = 4, Size = 500, RecentApps = null!, PinnedSessions = null! };
        s.Normalize();
        Assert.Equal(0.99, s.X);
        Assert.Equal(1, s.Y);
        Assert.Equal(LauncherSettings.MaxSize, s.Size);
        Assert.NotNull(s.RecentApps);
        Assert.NotNull(s.PinnedSessions);
    }

    [Fact]
    public void Clock_normalize_repairs_out_of_range_values()
    {
        var s = new ClockSettings { X = double.PositiveInfinity, Y = -2, Size = 3, Opacity = 0 };
        s.Normalize();
        Assert.Equal(0.5, s.X);
        Assert.Equal(0, s.Y);
        Assert.Equal(ClockSettings.MinSize, s.Size);
        Assert.Equal(ClockSettings.MinOpacity, s.Opacity);
    }

    [Fact]
    public void Recent_reads_newest_transcripts_skips_subagents_and_keeps_pinned_older_ones()
    {
        var root = Path.Combine(Path.GetTempPath(), "pcustom-claude-" + Guid.NewGuid().ToString("N"));
        const string cwdLine = "{\"cwd\":\"C:\\\\x\"}";
        try
        {
            var project = Directory.CreateDirectory(Path.Combine(root, "projects", "C--x")).FullName;
            var subagents = Directory.CreateDirectory(Path.Combine(project, "sub", "subagents")).FullName;
            string Write(string id, int hoursAgo, string title)
            {
                var path = Path.Combine(project, id + ".jsonl");
                File.WriteAllLines(path, new[] { cwdLine, $"{{\"type\":\"ai-title\",\"aiTitle\":\"{title}\"}}" });
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-hoursAgo));
                return id;
            }
            var a = Write("aaaaaaaa-0000-0000-0000-000000000001", 1, "A");
            Write("aaaaaaaa-0000-0000-0000-000000000002", 2, "B");
            var c = Write("aaaaaaaa-0000-0000-0000-000000000003", 30, "C");
            File.WriteAllText(Path.Combine(subagents, "aaaaaaaa-0000-0000-0000-000000000009.jsonl"), cwdLine);
            File.WriteAllText(Path.Combine(project, "notes.jsonl"), cwdLine);

            var recent = ClaudeSessions.Recent(root, 1, File.ReadLines, new HashSet<string> { c });
            Assert.Equal(new[] { a, c }, recent.Select(s => s.Id));
            Assert.Equal(new[] { "A", "C" }, recent.Select(s => s.Title));
            Assert.Equal(@"C:\x", recent[0].Cwd);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
