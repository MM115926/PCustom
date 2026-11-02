using System.Diagnostics;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Launcher;

namespace PCustom.App.Launcher;

/// <summary>Finds recent Claude Code sessions and opens them in a Windows Terminal tab.</summary>
internal static class ClaudeLauncher
{
    public const int SessionCount = 5;

    public static List<ClaudeSession> Recent(int count, IReadOnlySet<string> pinned) =>
        ClaudeSessions.Recent(ClaudeSessions.DefaultRoot, count, ReadLines, pinned);

    /// <summary>Ids and states of the sessions whose Claude Code process is still running.</summary>
    public static Dictionary<string, ClaudeRunning> Running() =>
        RunningSessions().GroupBy(r => r.SessionId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    public static List<ClaudeRunning> RunningSessions()
    {
        var result = new List<ClaudeRunning>();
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
            if (ClaudeSessions.ReadRunning(json) is { } r && IsClaude(r.Pid)) result.Add(r);
        }
        return result;
    }

    public static List<ClaudeProject> Projects(int count) =>
        ClaudeSessions.Projects(ClaudeSessions.DefaultRoot, count, ReadLines, Directory.Exists);

    /// <summary>
    /// Brings to the front the window hosting a running session: the first ancestor process of
    /// Claude Code with a window (Windows Terminal, VS Code...). The tab inside cannot be chosen.
    /// </summary>
    public static void Focus(int claudePid)
    {
        var parents = ProcessTree.Parents();
        var pid = claudePid;
        for (var depth = 0; depth < 8 && parents.TryGetValue(pid, out var parent) && parent > 4; depth++)
        {
            pid = parent;
            try
            {
                using var p = Process.GetProcessById(pid);
                var hwnd = p.MainWindowHandle;
                if (hwnd == IntPtr.Zero) continue;
                if (TaskbarNative.SetForegroundWindow(hwnd)) return;
                TaskbarNative.SwitchToThisWindow(hwnd, true);
                return;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // That ancestor already exited; keep walking with what the snapshot recorded.
            }
        }
        Log.Info($"claude: no window found for pid {claudePid}");
    }

    public static void OpenExplorer(string cwd) => Start("explorer.exe", $"\"{cwd}\"", "explorer");

    public static void OpenVsCode(string cwd)
    {
        var code = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Microsoft VS Code\Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft VS Code\Code.exe"),
        }.FirstOrDefault(File.Exists);
        if (code is null)
        {
            Log.Info("claude: VS Code not found");
            return;
        }
        Start(code, $"\"{TrimForQuotes(cwd)}\"", "vs code");
    }

    // A trailing backslash would escape the closing quote.
    private static string TrimForQuotes(string path) => path.EndsWith('\\') ? path + "." : path;

    private static void Start(string file, string args, string what)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error($"claude: open {what}", ex);
        }
    }

    public static void Resume(ClaudeSession s) => Open(s.Cwd, ClaudeCommand.ResumeTab(s.Cwd, s.Title, s.Id),
        $"-NoExit -Command claude {ClaudeCommand.ClaudeArgs} --resume {s.Id}");

    public static void NewSession(string cwd) =>
        Open(cwd, ClaudeCommand.NewTab(cwd, Path.GetFileName(cwd.TrimEnd('\\'))),
            $"-NoExit -Command claude {ClaudeCommand.ClaudeArgs}");

    public static void OpenTerminal(string cwd) =>
        Open(cwd, $"-w new new-tab -d \"{TrimForQuotes(cwd)}\" powershell.exe -NoExit", "-NoExit");

    // Windows Terminal first (a tab in the last window); without it, a plain PowerShell window.
    private static void Open(string cwd, string wtArgs, string powershellArgs)
    {
        if (!Directory.Exists(cwd))
        {
            Log.Info($"claude: folder gone: {cwd}");
            return;
        }
        try
        {
            var pid = AppActivation.Activate(AppActivation.WindowsTerminal, wtArgs);
            Log.Info($"claude: terminal pid={pid} {wtArgs}");
            return;
        }
        catch (COMException ex)
        {
            Log.Error("claude: windows terminal", ex);
        }
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe", powershellArgs)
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
