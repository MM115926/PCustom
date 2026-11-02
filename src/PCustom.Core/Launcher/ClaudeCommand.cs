namespace PCustom.Core.Launcher;

/// <summary>Windows Terminal arguments that open Claude Code in a new tab of the last terminal window.</summary>
public static class ClaudeCommand
{
    public const string ClaudeArgs = "--dangerously-skip-permissions";

    public static string ResumeTab(string cwd, string title, string sessionId)
    {
        if (!ClaudeSessions.IsSessionId(sessionId)) throw new ArgumentException("not a session id", nameof(sessionId));
        return Tab(cwd, title, $"{ClaudeArgs} --resume {sessionId}");
    }

    public static string NewTab(string cwd, string title) => Tab(cwd, title, ClaudeArgs);

    // wt splits its command line on ';' (a new subcommand) and has no escape for '"' inside a quoted
    // value, so both are removed from the free-text parts; a folder cannot contain '"' anyway.
    // A trailing backslash would escape the closing quote, so a drive root becomes "C:\.".
    private static string Tab(string cwd, string title, string claudeArgs)
    {
        var dir = Clean(cwd);
        if (dir.EndsWith('\\')) dir += ".";
        return $"-w 0 new-tab -d \"{dir}\" --title \"{Clean(title)}\" " +
            $"powershell.exe -NoExit -Command claude {claudeArgs}";
    }

    private static string Clean(string s) => s.Replace("\"", "").Replace(";", ",");
}
