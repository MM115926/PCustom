using PCustom.Core.Shell;
using Xunit;

namespace PCustom.Tests;

public class OsdTests
{
    [Fact]
    public void Lock_keys_have_spanish_names_and_other_keys_none()
    {
        Assert.Equal("Bloq Mayús", LockKeys.Name(LockKeys.CapsLock));
        Assert.Equal("Bloq Num", LockKeys.Name(LockKeys.NumLock));
        Assert.Equal("Bloq Despl", LockKeys.Name(LockKeys.ScrollLock));
        Assert.Null(LockKeys.Name(0x41));
    }

    [Fact]
    public void An_app_is_named_by_its_session_then_its_description_then_its_file()
    {
        var exe = @"C:\Apps\chrome.exe";
        Assert.Equal("Mi juego", AppVolumes.Identify(false, "Mi juego", exe, "Google Chrome").Name);
        Assert.Equal("Google Chrome", AppVolumes.Identify(false, @"@%SystemRoot%\x.dll,-1", exe, "Google Chrome").Name);
        Assert.Equal("chrome", AppVolumes.Identify(false, "", exe, null).Name);
        Assert.Equal(exe, AppVolumes.Identify(false, "", exe, null).Key);
        var system = AppVolumes.Identify(true, @"@%SystemRoot%\audiosrv.dll", null, null);
        Assert.Equal((AppVolumes.SystemKey, AppVolumes.SystemName), (system.Key, system.Name));
    }

    [Fact]
    public void Percent_and_wheel_steps_stay_within_bounds()
    {
        Assert.Equal(43, AppVolumes.Percent(0.426f));
        Assert.Equal(100, AppVolumes.Percent(1.2f));
        Assert.Equal(0.45f, AppVolumes.Step(0.43f, 120), 3);
        Assert.Equal(0.41f, AppVolumes.Step(0.43f, -120), 3);
        Assert.Equal(1f, AppVolumes.Step(0.99f, 120), 3);
        Assert.Equal(0f, AppVolumes.Step(0.01f, -120), 3);
    }
}

public class OsdSettingsTests
{
    [Fact]
    public void Windows_flyout_is_replaced_only_while_volume_or_brightness_is_on()
    {
        var s = new PCustom.Core.Settings.OsdSettings();
        Assert.True(s.ReplacesSystemFlyout);
        s.Volume = false;
        Assert.True(s.ReplacesSystemFlyout);
        s.Brightness = false;
        Assert.False(s.ReplacesSystemFlyout);
    }

    [Fact]
    public void Settings_without_indicator_switches_load_them_all_on()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pcustom-osd-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"Modules\":{\"whatsapp\":true},\"Edge\":\"Right\",\"Osd\":null}");
        try
        {
            var s = new PCustom.Core.Settings.SettingsStore(path).Load();
            Assert.True(s.Osd.Volume && s.Osd.Brightness && s.Osd.LockKeys && s.Osd.Microphone && s.Osd.SongPopup);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class SystemNoticeTests
{
    [Fact]
    public void Battery_pops_up_on_the_charger_low_once_and_full_once()
    {
        var a = new BatteryAlerts();
        Assert.Equal(BatteryNotice.None, a.Next(false, false, 50));
        Assert.Equal(BatteryNotice.None, a.Next(false, false, 49));
        Assert.Equal(BatteryNotice.Low, a.Next(false, false, 20));
        Assert.Equal(BatteryNotice.None, a.Next(false, false, 15));
        Assert.Equal(BatteryNotice.PluggedIn, a.Next(true, true, 15));
        Assert.Equal(BatteryNotice.None, a.Next(true, true, 99));
        Assert.Equal(BatteryNotice.Full, a.Next(true, false, 100));
        Assert.Equal(BatteryNotice.None, a.Next(true, false, 100));
        Assert.Equal(BatteryNotice.Unplugged, a.Next(false, false, 100));
    }

    [Fact]
    public void Battery_that_stops_charging_at_80_counts_as_full()
    {
        var a = new BatteryAlerts();
        a.Next(true, true, 60);
        Assert.Equal(BatteryNotice.None, a.Next(true, true, 79));
        Assert.Equal(BatteryNotice.Full, a.Next(true, false, 80));
    }

    [Fact]
    public void Low_battery_already_at_start_is_not_news()
    {
        var a = new BatteryAlerts();
        Assert.Equal(BatteryNotice.None, a.Next(false, false, 10));
        Assert.Equal(BatteryNotice.None, a.Next(false, false, 9));
        Assert.Null(BatteryAlerts.TimeLeft(-1));
        Assert.Equal("2 h 05 min", BatteryAlerts.TimeLeft(125 * 60));
    }

    [Fact]
    public void Network_pop_ups_only_on_a_change_of_network_or_internet()
    {
        var home = new NetworkState(true, true, true, "Casa");
        Assert.Null(NetworkNotices.Describe(null, home));
        Assert.Null(NetworkNotices.Describe(home, home));
        Assert.Equal("Sin internet", NetworkNotices.Describe(home, home with { Internet = false })!.Value.Title);
        Assert.Equal("Internet de nuevo", NetworkNotices.Describe(home with { Internet = false }, home)!.Value.Title);
        var off = NetworkNotices.Describe(home, new NetworkState(false, false, false, null))!.Value;
        Assert.Equal(("Sin conexión", "Desconectado de Casa", true), off);
        var cable = NetworkNotices.Describe(home, new NetworkState(true, true, false, "Red 2"))!.Value;
        Assert.Equal(("Conectado a Ethernet", "Red 2", false), cable);
    }
}

public class WeekScreenTimeTests
{
    private static readonly PCustom.Core.Settings.RecentApp Term =
        new() { Kind = PCustom.Core.Settings.PinKind.Shortcut, Target = @"C:\t\wt.exe", Name = "Terminal" };

    [Fact]
    public void Days_add_up_per_day_and_compare_with_last_week()
    {
        var s = new PCustom.Core.Settings.LauncherSettings();
        var lastMonday = new DateTimeOffset(2026, 10, 26, 10, 0, 0, TimeSpan.FromHours(1));
        PCustom.Core.Launcher.ScreenTime.Add(s, Term, TimeSpan.FromMinutes(100), lastMonday);
        var monday = lastMonday.AddDays(7);
        PCustom.Core.Launcher.ScreenTime.Add(s, Term, TimeSpan.FromMinutes(60), monday);
        PCustom.Core.Launcher.ScreenTime.Add(s, Term, TimeSpan.FromMinutes(60), monday.AddHours(2));
        var days = PCustom.Core.Launcher.ScreenTime.DayTotals(s, monday.Date);
        Assert.Equal(120, days[0], 3);
        Assert.Equal(0, days[1], 3);
        Assert.Equal("+20 % que la semana pasada", PCustom.Core.Launcher.ScreenTime.Compare(s, monday));
    }

    [Fact]
    public void Last_weeks_summary_shows_once()
    {
        var s = new PCustom.Core.Settings.LauncherSettings();
        var friday = new DateTimeOffset(2026, 10, 30, 10, 0, 0, TimeSpan.FromHours(1));
        PCustom.Core.Launcher.ScreenTime.Add(s, Term, TimeSpan.FromMinutes(125), friday);
        Assert.Null(PCustom.Core.Launcher.ScreenTime.TakeWeekSummary(s, friday));
        var monday = friday.AddDays(3);
        var summary = PCustom.Core.Launcher.ScreenTime.TakeWeekSummary(s, monday);
        Assert.Equal(("La semana pasada: 2 h 05 min", "Terminal 2 h 05 min"), summary);
        Assert.Null(PCustom.Core.Launcher.ScreenTime.TakeWeekSummary(s, monday.AddHours(1)));
    }

    [Fact]
    public void Days_older_than_two_weeks_are_dropped()
    {
        var s = new PCustom.Core.Settings.LauncherSettings();
        var start = new DateTimeOffset(2026, 10, 1, 10, 0, 0, TimeSpan.FromHours(1));
        for (var i = 0; i < 20; i++) PCustom.Core.Launcher.ScreenTime.Add(s, Term, TimeSpan.FromMinutes(5), start.AddDays(i));
        Assert.Equal(PCustom.Core.Launcher.ScreenTime.KeptDays, s.ScreenDays.Count);
    }
}

public class MoreNoticeTests
{
    [Fact]
    public void Weather_codes_read_as_symbols()
    {
        Assert.Equal(("☀", "Despejado"), WeatherCodes.Describe(0, true));
        Assert.Equal("☾", WeatherCodes.Describe(0, false).Symbol);
        Assert.Equal("Lluvia", WeatherCodes.Describe(63, true).Text);
        Assert.Equal("Tormenta", WeatherCodes.Describe(95, true).Text);
    }

    [Fact]
    public void Heat_warns_once_after_a_sustained_peak()
    {
        var h = new HeatAlert();
        var t = DateTimeOffset.UnixEpoch;
        Assert.False(h.Next(90, t));
        Assert.False(h.Next(91, t.AddSeconds(20)));
        Assert.True(h.Next(91, t.AddSeconds(31)));
        Assert.False(h.Next(92, t.AddSeconds(90)));
        Assert.False(h.Next(70, t.AddSeconds(100)));
        Assert.False(h.Next(90, t.AddSeconds(110)));
        Assert.True(h.Next(90, t.AddSeconds(150)));
    }

    [Fact]
    public void Downloads_in_progress_are_not_finished()
    {
        Assert.True(Downloads.IsFinished("informe.pdf"));
        Assert.False(Downloads.IsFinished("Unconfirmed 1234.crdownload"));
        Assert.False(Downloads.IsFinished("video.mp4.part"));
        Assert.False(Downloads.IsFinished("desktop.ini"));
        Assert.False(Downloads.IsFinished("~$doc.docx"));
    }

    [Fact]
    public void Rates_and_disk_space_read_short()
    {
        Assert.Equal("0 KB/s", NetFormat.Rate(100));
        Assert.Equal("850 KB/s", NetFormat.Rate(850 * 1024));
        Assert.Equal("1,2 MB/s", NetFormat.Rate(1.2 * 1024 * 1024));
        Assert.Equal("12 MB/s", NetFormat.Rate(12 * 1024 * 1024));
        Assert.True(DiskSpace.IsLow(9, 100));
        Assert.False(DiskSpace.IsLow(11, 100));
    }

    [Fact]
    public void Synced_lyrics_follow_the_position()
    {
        var lines = Lrc.Parse("[ti:x]\n[00:01.50] Uno\n[00:04.00]Dos\n[00:10.25][00:20.00] Tres");
        Assert.Equal(4, lines.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), lines[0].At);
        Assert.Equal(-1, Lrc.IndexAt(lines, TimeSpan.FromSeconds(1)));
        Assert.Equal("Dos", lines[Lrc.IndexAt(lines, TimeSpan.FromSeconds(5))].Text);
        Assert.Equal(3, Lrc.IndexAt(lines, TimeSpan.FromSeconds(25)));
        Assert.Empty(Lrc.Parse(null));
    }

    [Fact]
    public void Next_alarm_reads_minutes_then_time()
    {
        var now = new DateTimeOffset(2026, 11, 4, 18, 0, 0, TimeSpan.Zero);
        var soon = new PCustom.Core.Alarms.AlarmItem { DueAt = now.AddMinutes(24.5) };
        var later = new PCustom.Core.Alarms.AlarmItem { DueAt = now.AddHours(3) };
        var off = new PCustom.Core.Alarms.AlarmItem { DueAt = now.AddMinutes(5), Enabled = false };
        Assert.Equal("en 25 min", NextAlarm.Describe(new[] { later, soon, off }, now));
        Assert.Equal(later.DueAt!.Value.ToLocalTime().ToString("HH:mm"), NextAlarm.Describe(new[] { later }, now));
        Assert.Null(NextAlarm.Describe(new[] { new PCustom.Core.Alarms.AlarmItem { DueAt = now.AddHours(13) } }, now));
    }
}
