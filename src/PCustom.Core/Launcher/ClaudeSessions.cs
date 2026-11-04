using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCustom.Core.Launcher;

public sealed record ClaudeSession(string Id, string Cwd, string Title, DateTimeOffset LastActive);

/// <summary>A running Claude Code process, from its record in <c>~/.claude/sessions</c>.</summary>
public sealed record ClaudeRunning(string SessionId, int Pid, string Status, string Cwd, string Name)
{
    public const string BusyStatus = "busy";

    public bool IsBusy => string.Equals(Status, BusyStatus, StringComparison.OrdinalIgnoreCase);
}

public sealed record ClaudeProject(string Cwd, DateTimeOffset LastActive);

/// <summary>
/// Reads Claude Code's own records: one transcript per session in
/// <c>~/.claude/projects/&lt;project&gt;/&lt;session-id&gt;.jsonl</c> (subagent transcripts live in subfolders),
/// and one <c>~/.claude/sessions/&lt;pid&gt;.json</c> per running session.
/// </summary>
public static partial class ClaudeSessions
{
    public const string UntitledTitle = "Sesión sin título";

    [GeneratedRegex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")]
    private static partial Regex SessionIdPattern();

    public static bool IsSessionId(string id) => SessionIdPattern().IsMatch(id);

    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

    /// <summary>
    /// Working folder and title of a transcript. The title is the last AI title, else the first
    /// prompt typed by the user.
    /// </summary>
    public static (string? Cwd, string Title) Summarize(IEnumerable<string> lines)
    {
        string? cwd = null, aiTitle = null, firstPrompt = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("{\"type\":\"ai-title\"", StringComparison.Ordinal))
            {
                aiTitle = ReadString(line, "aiTitle") ?? aiTitle;
                continue;
            }
            if (cwd is null && line.Contains("\"cwd\":", StringComparison.Ordinal))
                cwd = ReadString(line, "cwd");
            if (firstPrompt is null && aiTitle is null && line.Contains("\"type\":\"user\"", StringComparison.Ordinal))
                firstPrompt = TypedPrompt(line);
        }
        var title = aiTitle ?? firstPrompt;
        return (cwd, string.IsNullOrWhiteSpace(title) ? UntitledTitle : OneLine(title));
    }

    /// <summary>
    /// The <paramref name="count"/> most recently active sessions, newest first, plus any older one
    /// whose id is in <paramref name="keep"/> (pinned sessions).
    /// </summary>
    public static List<ClaudeSession> Recent(string root, int count, Func<string, IEnumerable<string>> readLines,
        IReadOnlySet<string>? keep = null)
    {
        keep ??= new HashSet<string>();
        var projects = Path.Combine(root, "projects");
        if (!Directory.Exists(projects)) return new();
        var files = Directory.EnumerateDirectories(projects)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl", SearchOption.TopDirectoryOnly))
            .Select(f => new FileInfo(f))
            .Where(f => IsSessionId(Path.GetFileNameWithoutExtension(f.Name)))
            .OrderByDescending(f => f.LastWriteTimeUtc);
        var result = new List<ClaudeSession>();
        var recent = 0;
        var keptFound = 0;
        foreach (var f in files)
        {
            var id = Path.GetFileNameWithoutExtension(f.Name);
            var kept = keep.Contains(id);
            if (recent >= count && !kept)
            {
                if (keptFound >= keep.Count) break;
                continue;
            }
            var (cwd, title) = Summarize(readLines(f.FullName));
            // A transcript without a working folder cannot be resumed (resume looks it up by folder).
            if (string.IsNullOrWhiteSpace(cwd)) continue;
            result.Add(new ClaudeSession(id, cwd, title, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)));
            if (kept) keptFound++;
            else recent++;
        }
        return result;
    }

    /// <summary>One running-session record, or null if unreadable.</summary>
    public static ClaudeRunning? ReadRunning(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("sessionId", out var id) || id.ValueKind != JsonValueKind.String) return null;
            if (!root.TryGetProperty("pid", out var pid) || !pid.TryGetInt32(out var p)) return null;
            return new ClaudeRunning(id.GetString()!, p, Text(root, "status"), Text(root, "cwd"), Text(root, "name"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a process name is Claude Code's. An update while it runs renames the running exe to
    /// <c>claude.exe.old.&lt;time&gt;.&lt;pid&gt;</c>, and the process keeps that name until it exits.
    /// </summary>
    public static bool IsClaudeProcessName(string name) =>
        name.Equals("claude", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("claude.exe.old.", StringComparison.OrdinalIgnoreCase);

    private static string Text(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <summary>
    /// Folders Claude Code has worked in, most recent first: per project, the folder of its newest
    /// transcript (read only up to the first line naming it).
    /// </summary>
    public static List<ClaudeProject> Projects(string root, int count, Func<string, IEnumerable<string>> readLines,
        Func<string, bool> folderExists)
    {
        var projects = Path.Combine(root, "projects");
        if (!Directory.Exists(projects)) return new();
        var newest = Directory.EnumerateDirectories(projects)
            .Select(d => Directory.EnumerateFiles(d, "*.jsonl", SearchOption.TopDirectoryOnly)
                .Select(f => new FileInfo(f))
                .Where(f => IsSessionId(Path.GetFileNameWithoutExtension(f.Name)))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault())
            .Where(f => f is not null)
            .OrderByDescending(f => f!.LastWriteTimeUtc);
        var result = new List<ClaudeProject>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in newest)
        {
            if (result.Count >= count) break;
            var cwd = FirstCwd(readLines(f!.FullName));
            if (string.IsNullOrWhiteSpace(cwd) || !folderExists(cwd) || !seen.Add(cwd.TrimEnd('\\'))) continue;
            result.Add(new ClaudeProject(cwd, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)));
        }
        return result;
    }

    /// <summary>The working folder named by the first line that has one; stops reading there.</summary>
    public static string? FirstCwd(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            if (!line.Contains("\"cwd\":", StringComparison.Ordinal)) continue;
            var cwd = ReadString(line, "cwd");
            if (!string.IsNullOrWhiteSpace(cwd)) return cwd;
        }
        return null;
    }

    private static string? ReadString(string line, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
        }
        catch (JsonException)
        {
            // A line cut short by a session still writing it.
            return null;
        }
    }

    // A prompt the user typed: plain string content, not a tool result or a slash-command wrapper.
    private static string? TypedPrompt(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("isMeta", out var meta) && meta.ValueKind == JsonValueKind.True) return null;
            if (!root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return null;
            if (!msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String) return null;
            var text = content.GetString()!.Trim();
            return text.Length == 0 || text.StartsWith('<') ? null : text;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string OneLine(string text)
    {
        var flat = Regex.Replace(text.Trim(), @"\s+", " ");
        return flat.Length <= 80 ? flat : flat[..79] + "…";
    }
}
