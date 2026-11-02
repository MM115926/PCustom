using System.IO;
using System.Text;
using System.Windows.Media;
using PCustom.App.Diagnostics;
using PCustom.Core.Launcher;

namespace PCustom.App.Launcher;

/// <summary>
/// Token usage from every Claude Code transcript (~/.claude/projects, subagents included). The
/// transcripts only grow, so each file is read once and then only from where the last read stopped;
/// the first pass over a large history takes a few seconds and runs off the UI thread.
/// </summary>
internal sealed class ClaudeUsageReader
{
    private static readonly byte[] UsageMark = Encoding.UTF8.GetBytes("\"usage\":{\"input_tokens\":");
    private static readonly byte[] CwdMark = Encoding.UTF8.GetBytes("\"cwd\":\"");

    private readonly string _root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);
    // Project folder name -> the working folder its transcripts name, for a readable label.
    private readonly Dictionary<string, string> _projectNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly UsageTally _tally = new();
    private readonly object _gate = new();

    /// <summary>One reader for the panel and the launcher: the first pass over the history is costly.</summary>
    public static ClaudeUsageReader Shared { get; } = new();

    private static readonly Brush Plenty = Frozen(0xD9, 0x77, 0x57);
    private static readonly Brush Low = Frozen(0xE5, 0x53, 0x4B);

    /// <summary>Bar colour for the share of a limit left: Claude's orange, red when little is left.</summary>
    public static Brush LeftBrush(double leftPercent) => leftPercent < 25 ? Low : Plenty;

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static string LimitsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "pcustom-limits.json");

    /// <summary>Reads what was added since the last call. Thread-safe; slow on the first call.</summary>
    public UsageReport Refresh()
    {
        lock (_gate)
        {
            if (Directory.Exists(_root))
            {
                foreach (var file in Directory.EnumerateFiles(_root, "*.jsonl", SearchOption.AllDirectories))
                {
                    try
                    {
                        ReadNew(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Log.Error($"claude usage: {Path.GetFileName(file)}", ex);
                    }
                }
            }
            var now = DateTimeOffset.Now;
            var summary = _tally.Summarize(now);
            summary = summary with { TopProjectToday = summary.TopProjectToday is { } p ? NameOf(p) : null };
            return new UsageReport(summary, _tally.Breakdown(now, NameOf));
        }
    }

    private string NameOf(string project) => _projectNames.GetValueOrDefault(project, project);

    public static ClaudeLimits? ReadLimits()
    {
        try
        {
            return File.Exists(LimitsPath) ? ClaudeLimits.Parse(File.ReadAllText(LimitsPath)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ReadNew(string file)
    {
        var length = new FileInfo(file).Length;
        var offset = _offsets.GetValueOrDefault(file);
        if (length == offset) return;
        // A rewritten (shorter) file is read again; answers already counted are skipped by id.
        if (length < offset) offset = 0;

        var (project, session) = Identify(file);
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[1 << 20];
        var line = new MemoryStream();
        long consumed = offset;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            var start = 0;
            while (start < read)
            {
                var nl = Array.IndexOf(buffer, (byte)'\n', start, read - start);
                if (nl < 0)
                {
                    line.Write(buffer, start, read - start);
                    break;
                }
                line.Write(buffer, start, nl - start);
                consumed += line.Length + 1;
                HandleLine(line.GetBuffer().AsSpan(0, (int)line.Length), project, session);
                line.SetLength(0);
                start = nl + 1;
            }
        }
        // A line still being written is left for the next read.
        _offsets[file] = consumed;
    }

    private void HandleLine(ReadOnlySpan<byte> bytes, string project, string session)
    {
        if (!_projectNames.ContainsKey(project) && bytes.IndexOf(CwdMark) >= 0
            && ClaudeUsage.Cwd(Encoding.UTF8.GetString(bytes)) is { Length: > 0 } cwd)
            _projectNames[project] = Path.GetFileName(cwd.TrimEnd('\\')) is { Length: > 0 } name ? name : cwd;
        if (bytes.IndexOf(UsageMark) < 0) return;
        if (ClaudeUsage.Parse(Encoding.UTF8.GetString(bytes)) is { } entry) _tally.Add(project, session, entry);
    }

    // projects/<project>/<session>.jsonl, or projects/<project>/<session>/subagents/<agent>.jsonl.
    private (string Project, string Session) Identify(string file)
    {
        var relative = Path.GetRelativePath(_root, file).Split(Path.DirectorySeparatorChar);
        var project = relative[0];
        var session = relative.Length > 2 ? relative[1] : Path.GetFileNameWithoutExtension(file);
        return (project, session);
    }
}
