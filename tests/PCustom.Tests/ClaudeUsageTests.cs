using System.Globalization;
using PCustom.Core.Launcher;

namespace PCustom.Tests;

public class ClaudeUsageTests
{
    private static string Line(string id, string time, int input, int output, int create = 0, int read = 0) =>
        "{\"message\":{\"id\":\"" + id + "\",\"role\":\"assistant\",\"content\":[{\"type\":\"tool_use\",\"input\":{\"timestamp\":\"2020-01-01T00:00:00Z\"}}]," +
        "\"usage\":{\"input_tokens\":" + input + ",\"cache_creation_input_tokens\":" + create +
        ",\"cache_read_input_tokens\":" + read + ",\"output_tokens\":" + output +
        ",\"output_tokens_details\":{\"thinking_tokens\":1},\"iterations\":[{\"input_tokens\":999}]}}," +
        "\"type\":\"assistant\",\"timestamp\":\"" + time + "\"}";

    [Fact]
    public void Parse_reads_the_answer_usage_and_its_own_timestamp()
    {
        var e = ClaudeUsage.Parse(Line("msg_A1", "2026-11-02T19:34:00.000Z", 2, 1017, 53397, 35234));
        Assert.NotNull(e);
        Assert.Equal("msg_A1", e!.MessageId);
        Assert.Equal(2 + 1017 + 53397 + 35234, e.Tokens);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 19, 34, 0, TimeSpan.Zero), e.Time);
    }

    [Fact]
    public void Parse_ignores_lines_without_an_answer()
    {
        Assert.Null(ClaudeUsage.Parse("{\"type\":\"user\",\"message\":{\"content\":\"hola\"}}"));
    }

    [Fact]
    public void Cwd_unescapes_the_path()
    {
        Assert.Equal(@"C:\Users\mlara\Music\PCustom",
            ClaudeUsage.Cwd("{\"cwd\":\"C:\\\\Users\\\\mlara\\\\Music\\\\PCustom\",\"x\":1}"));
    }

    [Fact]
    public void Tally_splits_today_week_and_total_and_counts_each_answer_once()
    {
        var now = new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero); // Wednesday
        var tally = new UsageTally();
        tally.Add("p1", "s1", new UsageEntry("m1", now.AddHours(-1), 100));
        tally.Add("p1", "s1", new UsageEntry("m1", now.AddHours(-1), 100));
        tally.Add("p2", "s2", new UsageEntry("m2", now.AddHours(-2), 300));
        tally.Add("p1", "s3", new UsageEntry("m3", now.AddDays(-2), 50)); // Monday
        tally.Add("p1", "s4", new UsageEntry("m4", now.AddDays(-4), 7)); // previous week

        var s = tally.Summarize(now);
        Assert.Equal(new UsagePeriod(400, 2), s.Today);
        Assert.Equal(new UsagePeriod(450, 3), s.Week);
        Assert.Equal(new UsagePeriod(457, 4), s.Total);
        Assert.Equal("p2", s.TopProjectToday);
    }

    [Fact]
    public void Breakdown_sums_projects_by_name_largest_first()
    {
        var now = new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
        var tally = new UsageTally();
        tally.Add("dir-a", "s1", new UsageEntry("m1", now, 100));
        tally.Add("dir-a2", "s2", new UsageEntry("m2", now, 50));
        tally.Add("dir-b", "s3", new UsageEntry("m3", now, 120));
        tally.Add("dir-b", "s4", new UsageEntry("m4", now.AddDays(-10), 1000));
        var b = tally.Breakdown(now, dir => dir.StartsWith("dir-a") ? "A" : "B");
        Assert.Equal(new[] { new ProjectTokens("A", 150), new ProjectTokens("B", 120) }, b.Today);
        Assert.Equal(new[] { new ProjectTokens("B", 1120), new ProjectTokens("A", 150) }, b.Total);
    }

    [Fact]
    public void Record_keeps_sessions_whose_transcripts_are_gone_and_transcripts_win()
    {
        var now = new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
        var today = DateOnly.FromDateTime(now.ToLocalTime().DateTime);
        var tally = new UsageTally();
        tally.Restore(new[]
        {
            new SessionUsage("old", "Kronos", new Dictionary<DateOnly, long> { [today.AddDays(-90)] = 5000 }),
            new SessionUsage("s1", "PCustom", new Dictionary<DateOnly, long> { [today] = 10 }),
        });
        tally.Add("dir", "s1", new UsageEntry("m1", now, 300));

        var s = tally.Summarize(now);
        Assert.Equal(new UsagePeriod(300, 1), s.Today);
        Assert.Equal(new UsagePeriod(5300, 2), s.Total);

        var json = UsageLedger.Serialize(tally.Export(_ => "PCustom"));
        var back = UsageLedger.Parse(json);
        Assert.Equal(2, back.Count);
        Assert.Equal(300, back.Single(x => x.Session == "s1").Days[today]);
        Assert.Equal("PCustom", back.Single(x => x.Session == "s1").Project);
        Assert.Empty(UsageLedger.Parse("not json"));
    }

    [Fact]
    public void Tokens_format_short()
    {
        var es = CultureInfo.GetCultureInfo("es-ES");
        Assert.Equal("950", ClaudeUsage.FormatTokens(950, es));
        Assert.Equal("12,3 k", ClaudeUsage.FormatTokens(12_300, es));
        Assert.Equal("1.234,5 M", ClaudeUsage.FormatTokens(1_234_500_000, es));
    }

    [Fact]
    public void Limits_parse_the_saved_status_line_data()
    {
        var l = ClaudeLimits.Parse(
            "{\"updated\":1793650000000,\"rate_limits\":{\"five_hour\":{\"used_percentage\":23.5,\"resets_at\":1793660000}," +
            "\"seven_day\":{\"used_percentage\":41,\"resets_at\":1794000000}}}");
        Assert.NotNull(l);
        Assert.Equal(23.5, l!.FiveHour!.UsedPercent);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1793660000), l.FiveHour.ResetsAt);
        Assert.Equal(59, l.Week!.LeftPercent(DateTimeOffset.FromUnixTimeSeconds(1793650000)));
        // Past its reset the window starts over.
        Assert.Equal(100, l.FiveHour.LeftPercent(DateTimeOffset.FromUnixTimeSeconds(1793670000)));
    }

    [Fact]
    public void Limits_without_a_plan_have_no_windows()
    {
        var l = ClaudeLimits.Parse("{\"updated\":1793650000000,\"rate_limits\":null}");
        Assert.NotNull(l);
        Assert.Null(l!.FiveHour);
        Assert.Null(ClaudeLimits.Parse("no json"));
    }
}
