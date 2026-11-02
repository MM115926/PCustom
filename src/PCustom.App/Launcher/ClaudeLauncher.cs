using System.Diagnostics;
using System.IO;
using System.Text;
using PCustom.App.Diagnostics;
using PCustom.Core.Launcher;

namespace PCustom.App.Launcher;

/// <summary>Finds recent Claude Code sessions and opens them in a Windows Terminal tab.</summary>
internal static class ClaudeLauncher
{
    public const int SessionCount = 5;

    public static List<ClaudeSession> Recent(int count, IReadOnlySet<string> pinned) =>
        ClaudeSessions.Recent(ClaudeSessions.DefaultRoot, count, ReadLines, pinned);

    /// <summary>Ids of the sessions whose Claude Code process is still running.</summary>
    public static HashSet<string> Running()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(ClaudeSessions.DefaultRoot, "sessions");
        if (!Directory.Exists(dir)) return result;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            string json;
            try
            {
                json = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (ClaudeSessions.ReadRunning(json) is { } r && IsClaude(r.Pid)) result.Add(r.SessionId);
        }
        return result;
    }

    public static void Resume(ClaudeSession s) => Open(s.Cwd, ClaudeCommand.ResumeTab(s.Cwd, s.Title, s.Id),
        $"{ClaudeCommand.ClaudeArgs} --resume {s.Id}");

    public static void NewSession(string cwd) =>
        Open(cwd, ClaudeCommand.NewTab(cwd, Path.GetFileName(cwd.TrimEnd('\\'))), ClaudeCommand.ClaudeArgs);

    // Windows Terminal first (a tab in the last window); without it, a plain PowerShell window.
    private static void Open(string cwd, string wtArgs, string claudeArgs)
    {
        if (!Directory.Exists(cwd))
        {
            Log.Info($"claude: folder gone: {cwd}");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo("wt.exe", wtArgs) { UseShellExecute = true });
            return;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("claude: windows terminal", ex);
        }
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe", $"-NoExit -Command claude {claudeArgs}")
            {
                UseShellExecute = true,
                WorkingDirectory = cwd,
            });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("claude: powershell", ex);
        }
    }

    // A pid in a stale record may since belong to another program.
    private static bool IsClaude(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited && p.ProcessName.Equals("claude", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    // The session being written right now is open by Claude Code: share the file, never lock it.
    private static IEnumerable<string> ReadLines(string path)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line) yield return line;
    }
}
