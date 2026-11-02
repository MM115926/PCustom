using System.Globalization;
using System.Text.Json;

namespace PCustom.Core.Launcher;

/// <summary>One answer of the model, as Claude Code records it in a transcript.</summary>
public sealed record UsageEntry(string MessageId, DateTimeOffset Time, long Tokens);

public sealed record UsagePeriod(long Tokens, int Sessions);

public sealed record ProjectTokens(string Project, long Tokens);

public sealed record UsageBreakdown(
    IReadOnlyList<ProjectTokens> Today, IReadOnlyList<ProjectTokens> Week, IReadOnlyList<ProjectTokens> Total);

/// <summary>A summary and where its tokens went.</summary>
public sealed record UsageReport(UsageSummary Summary, UsageBreakdown Breakdown);

public sealed record UsageSummary(UsagePeriod Today, UsagePeriod Week, UsagePeriod Total, string? TopProjectToday);

/// <summary>Reads token usage out of Claude Code transcript lines.</summary>
public static class ClaudeUsage
{
    // The answer's own usage block starts with input_tokens; "iterations" entries repeat the fields
    // but are not introduced by "usage".
    private const string UsageKey = "\"usage\":{\"input_tokens\":";

    /// <summary>
    /// The usage of an assistant line, or null. Lines can be megabytes long, so the few fields are
    /// picked out by position instead of parsing the whole line.
    /// </summary>
    public static UsageEntry? Parse(string line)
    {
        if (!line.Contains("\"type\":\"assistant\"", StringComparison.Ordinal)) return null;
        var usage = line.LastIndexOf(UsageKey, StringComparison.Ordinal);
        if (usage < 0) return null;
        var id = StringAfter(line, "\"id\":\"msg_", 0);
        // The record's own timestamp is the last one: tool inputs earlier in the line may hold others.
        var timeAt = line.LastIndexOf("\"timestamp\":\"", StringComparison.Ordinal);
        if (id is null || timeAt < 0) return null;
        var time = StringAfter(line, "\"timestamp\":\"", timeAt);
        if (!DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
            return null;

        // The four counters sit at the start of the block; nested objects follow them.
        var block = line.AsSpan(usage, Math.Min(400, line.Length - usage));
        var tokens = Number(block, "\"input_tokens\":") + Number(block, "\"output_tokens\":")
                     + Number(block, "\"cache_creation_input_tokens\":") + Number(block, "\"cache_read_input_tokens\":");
        return new UsageEntry("msg_" + id, when, tokens);
    }

    /// <summary>The working folder a transcript line names, if any.</summary>
    public static string? Cwd(string line)
    {
        var raw = StringAfter(line, "\"cwd\":\"", 0);
        return raw is null ? null : raw.Replace("\\\\", "\\");
    }

    public static string FormatTokens(long tokens, CultureInfo culture) => tokens switch
    {
        < 1_000 => tokens.ToString(culture),
        < 1_000_000 => string.Format(culture, "{0:0.#} k", tokens / 1_000.0),
        _ => string.Format(culture, "{0:#,0.#} M", tokens / 1_000_000.0),
    };

    private static string? StringAfter(string line, string key, int from)
    {
        var start = line.IndexOf(key, from, StringComparison.Ordinal);
        if (start < 0) return null;
        start += key.Length;
        var end = line.IndexOf('"', start);
        return end < 0 ? null : line[start..end];
    }

    private static long Number(ReadOnlySpan<char> block, string key)
    {
        var at = block.IndexOf(key.AsSpan(), StringComparison.Ordinal);
        if (at < 0) return 0;
        var digits = block[(at + key.Length)..];
        var n = 0;
        while (n < digits.Length && char.IsAsciiDigit(digits[n])) n++;
        return long.TryParse(digits[..n], NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }
}

/// <summary>One session's tokens by local day, as kept in PCustom's own usage record.</summary>
public sealed record SessionUsage(string Session, string Project, IReadOnlyDictionary<DateOnly, long> Days);

/// <summary>
/// Token usage by local day, project and session; each answer counted once. Sessions read from the
/// transcripts win; sessions known only from the saved record (their transcripts since deleted by
/// Claude Code) are added from it, so the history outlives the transcripts.
/// </summary>
public sealed class UsageTally
{
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Live> _live = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SessionUsage> _saved = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Live(string project)
    {
        public string Project { get; set; } = project;
        public readonly Dictionary<DateOnly, long> Days = new();
    }

    /// <returns>False when the answer was already counted (a transcript repeats it per content block).</returns>
    public bool Add(string project, string session, UsageEntry entry)
    {
        if (!_seen.Add(entry.MessageId)) return false;
        var date = DateOnly.FromDateTime(entry.Time.ToLocalTime().DateTime);
        if (!_live.TryGetValue(session, out var live)) _live[session] = live = new Live(project);
        live.Days[date] = live.Days.GetValueOrDefault(date) + entry.Tokens;
        return true;
    }

    /// <summary>Sessions from the saved record; those also in the transcripts are ignored.</summary>
    public void Restore(IEnumerable<SessionUsage> saved)
    {
        foreach (var s in saved) _saved[s.Session] = s;
    }

    /// <summary>Everything known, for saving; projects named through <paramref name="name"/>.</summary>
    public IReadOnlyList<SessionUsage> Export(Func<string, string>? name = null) =>
        Sessions(name).ToList();

    private IEnumerable<SessionUsage> Sessions(Func<string, string>? name)
    {
        foreach (var (session, live) in _live)
            yield return new SessionUsage(session, name?.Invoke(live.Project) ?? live.Project,
                new Dictionary<DateOnly, long>(live.Days));
        foreach (var (session, saved) in _saved)
            if (!_live.ContainsKey(session)) yield return saved;
    }

    /// <summary>Today, the week since Monday, and everything recorded.</summary>
    public UsageSummary Summarize(DateTimeOffset now, Func<string, string>? name = null)
    {
        var (today, monday) = Bounds(now);
        var top = ByProject(day => day == today, name).FirstOrDefault()?.Project;
        return new UsageSummary(
            Period(day => day == today),
            Period(day => day >= monday && day <= today),
            Period(_ => true),
            top);
    }

    /// <summary>Tokens by project for today, the week and everything, largest first.</summary>
    public UsageBreakdown Breakdown(DateTimeOffset now, Func<string, string>? name = null)
    {
        var (today, monday) = Bounds(now);
        return new UsageBreakdown(
            ByProject(day => day == today, name),
            ByProject(day => day >= monday && day <= today, name),
            ByProject(_ => true, name));
    }

    private static (DateOnly Today, DateOnly Monday) Bounds(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.ToLocalTime().DateTime);
        return (today, today.AddDays(-(((int)today.DayOfWeek + 6) % 7)));
    }

    // Projects whose folders share a name (the same folder moved) are added together.
    private IReadOnlyList<ProjectTokens> ByProject(Func<DateOnly, bool> include, Func<string, string>? name)
    {
        var sums = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Sessions(name))
        {
            var tokens = s.Days.Where(d => include(d.Key)).Sum(d => d.Value);
            if (tokens > 0) sums[s.Project] = sums.GetValueOrDefault(s.Project) + tokens;
        }
        return sums.OrderByDescending(p => p.Value).Select(p => new ProjectTokens(p.Key, p.Value)).ToList();
    }

    private UsagePeriod Period(Func<DateOnly, bool> include)
    {
        long tokens = 0;
        var sessions = 0;
        foreach (var s in Sessions(null))
        {
            var t = s.Days.Where(d => include(d.Key)).Sum(d => d.Value);
            if (!s.Days.Keys.Any(include)) continue;
            tokens += t;
            sessions++;
        }
        return new UsagePeriod(tokens, sessions);
    }
}

/// <summary>Reads and writes PCustom's usage record: a small JSON file, a few kilobytes a year.</summary>
public static class UsageLedger
{
    private sealed record Row(string Session, string Project, Dictionary<string, long> Days);

    public static string Serialize(IEnumerable<SessionUsage> sessions) =>
        JsonSerializer.Serialize(sessions.Select(s => new Row(s.Session, s.Project,
            s.Days.OrderBy(d => d.Key).ToDictionary(d => d.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), d => d.Value))));

    public static IReadOnlyList<SessionUsage> Parse(string json)
    {
        try
        {
            var rows = JsonSerializer.Deserialize<List<Row>>(json) ?? new List<Row>();
            return rows.Where(r => r.Session is { Length: > 0 } && r.Project is not null && r.Days is not null)
                .Select(r => new SessionUsage(r.Session, r.Project, r.Days
                    .Where(d => DateOnly.TryParseExact(d.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    .ToDictionary(d => DateOnly.ParseExact(d.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture), d => d.Value)))
                .ToList();
        }
        catch (JsonException)
        {
            return Array.Empty<SessionUsage>();
        }
    }
}

public sealed record LimitWindow(double UsedPercent, DateTimeOffset? ResetsAt)
{
    /// <summary>Use left now; a window whose reset time has passed starts over.</summary>
    public double LeftPercent(DateTimeOffset now) =>
        ResetsAt is { } r && r <= now ? 100 : Math.Clamp(100 - UsedPercent, 0, 100);
}

/// <summary>
/// The plan's 5-hour and weekly limits, as Claude Code last handed them to its status line (PCustom's
/// status line script saves them; nothing else exposes them without the account's login token).
/// </summary>
public sealed record ClaudeLimits(LimitWindow? FiveHour, LimitWindow? Week, DateTimeOffset Updated)
{
    public static ClaudeLimits? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("updated", out var updated) || !updated.TryGetInt64(out var ms)) return null;
            if (!root.TryGetProperty("rate_limits", out var limits) || limits.ValueKind != JsonValueKind.Object)
                return new ClaudeLimits(null, null, DateTimeOffset.FromUnixTimeMilliseconds(ms));
            return new ClaudeLimits(Window(limits, "five_hour"), Window(limits, "seven_day"),
                DateTimeOffset.FromUnixTimeMilliseconds(ms));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static LimitWindow? Window(JsonElement limits, string name)
    {
        if (!limits.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        if (!w.TryGetProperty("used_percentage", out var used) || !used.TryGetDouble(out var pct)) return null;
        DateTimeOffset? resets = null;
        if (w.TryGetProperty("resets_at", out var r))
        {
            if (r.ValueKind == JsonValueKind.Number && r.TryGetInt64(out var t))
                resets = t > 100_000_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds(t) : DateTimeOffset.FromUnixTimeSeconds(t);
            else if (r.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture,
                         DateTimeStyles.AssumeUniversal, out var parsed))
                resets = parsed;
        }
        return new LimitWindow(pct, resets);
    }
}
