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

    /// <summary>Bar colour for the share of a limit used: Claude's orange, red past three quarters.</summary>
    public static Brush UsedBrush(double usedPercent) => usedPercent > 75 ? Low : Plenty;

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static string LimitsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "pcustom-limits.json");

    /// <summary>
    /// PCustom's own record of the usage, kept next to Claude Code's files (it outlives a reinstall of
    /// PCustom): Claude Code deletes old transcripts, the record keeps their totals.
    /// </summary>
    public static string LedgerPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "pcustom-usage.json");

    private static Timer? _background;

    /// <summary>
    /// Keeps the record current even when the menu is never opened, so sessions are saved before
    /// Claude Code deletes their transcripts: shortly after startup, then every few hours.
    /// </summary>
    public static void StartBackground() =>
        _background ??= new Timer(_ =>
        {
            try
            {
                Shared.Refresh();
            }
            catch (Exception ex)
            {
                Log.Error("claude usage: background", ex);
            }
        }, null, TimeSpan.FromMinutes(2), TimeSpan.FromHours(6));

    private bool _restored;
    private bool _dirty;
    // Reused by every read (always under the lock): new buffers per changed transcript would pile up
    // on the large-object heap, which is only swept by a full collection.
    private readonly byte[] _buffer = new byte[64 * 1024];
    private MemoryStream _line = new();
    private const int KeptLineCapacity = 256 * 1024;

    /// <summary>Reads what was added since the last call. Thread-safe; slow on the first call.</summary>
    public UsageReport Refresh()
    {
        lock (_gate)
        {
            if (!_restored)
            {
                _restored = true;
                _dirty = true;
                try
                {
                    if (File.Exists(LedgerPath)) _tally.Restore(UsageLedger.Parse(File.ReadAllText(LedgerPath)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Error("claude usage: read record", ex);
                }
            }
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
            if (_dirty) SaveLedger();
            var now = DateTimeOffset.Now;
            return new UsageReport(_tally.Summarize(now, NameOf), _tally.Breakdown(now, NameOf));
        }
    }

    private void SaveLedger()
    {
        try
        {
            var tmp = LedgerPath + ".tmp";
            File.WriteAllText(tmp, UsageLedger.Serialize(_tally.Export(NameOf)));
            File.Move(tmp, LedgerPath, overwrite: true);
            _dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("claude usage: save record", ex);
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
        var buffer = _buffer;
        var line = _line;
        line.SetLength(0);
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
        // One huge tool output must not keep its buffer alive for good.
        if (line.Capacity > KeptLineCapacity) _line = new MemoryStream();
    }

    private void HandleLine(ReadOnlySpan<byte> bytes, string project, string session)
    {
        if (!_projectNames.ContainsKey(project) && bytes.IndexOf(CwdMark) >= 0
            && ClaudeUsage.Cwd(Encoding.UTF8.GetString(bytes)) is { Length: > 0 } cwd)
            _projectNames[project] = Path.GetFileName(cwd.TrimEnd('\\')) is { Length: > 0 } name ? name : cwd;
        if (bytes.IndexOf(UsageMark) < 0) return;
        if (ClaudeUsage.Parse(Encoding.UTF8.GetString(bytes)) is { } entry && _tally.Add(project, session, entry)) _dirty = true;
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
