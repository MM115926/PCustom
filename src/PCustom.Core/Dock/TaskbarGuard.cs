using System.Text.Json;

namespace PCustom.Core.Dock;

/// <summary>
/// Written before the native taskbar is hidden and deleted after it is restored. Its presence on
/// disk means "the native taskbar may be hidden by PCustom": whoever finds it (normal exit, the
/// watchdog, the next start, the rescue command) restores <see cref="OriginalState"/>.
/// </summary>
/// <param name="OriginalState">ABM_GETSTATE value before hiding (ABS_AUTOHIDE = 1, ABS_ALWAYSONTOP = 2).</param>
public sealed record TaskbarGuard(int OriginalState, int Pid, DateTime HiddenAtUtc);

public static class TaskbarGuardFile
{
    public const string FileName = "taskbar-guard.json";
    public const int UnknownState = -1;

    /// <summary>
    /// No ABS_AUTOHIDE: taskbar always shown. Windows 11 reports 0 for its default taskbar (ABM_GETSTATE
    /// measured on the target machine, 2026-11-02), so 0 is also the value to set back.
    /// </summary>
    public const int FallbackState = 0;

    /// <summary>Atomic write (temp file + move), so a crash mid-write never leaves a torn guard.</summary>
    public static void Write(string path, TaskbarGuard guard)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(guard));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Null when there is no guard. A guard that exists but cannot be read or parsed still counts:
    /// it comes back with <see cref="UnknownState"/>, so the taskbar is restored to the fallback.
    /// </summary>
    public static TaskbarGuard? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<TaskbarGuard>(File.ReadAllText(path))
                ?? new TaskbarGuard(UnknownState, 0, DateTime.MinValue);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new TaskbarGuard(UnknownState, 0, DateTime.MinValue);
        }
    }

    public static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind, it only causes one redundant restore at the next start.
        }
    }

    /// <summary>The state to restore: the recorded one, or the fallback when it is unknown.</summary>
    public static int StateToRestore(TaskbarGuard? guard) =>
        guard is { OriginalState: >= 0 } g ? g.OriginalState : FallbackState;

    /// <summary>
    /// Every place a guard can be: the unpackaged path, and the MSIX-redirected copy under each
    /// <c>Packages\PCustom_*</c> folder (a packaged process writing to %LocalAppData% lands there,
    /// an unpackaged rescue process does not).
    /// </summary>
    public static IReadOnlyList<string> CandidatePaths(string localAppData)
    {
        var paths = new List<string> { Path.Combine(localAppData, "PCustom", FileName) };
        var packages = Path.Combine(localAppData, "Packages");
        try
        {
            if (Directory.Exists(packages))
            {
                foreach (var dir in Directory.GetDirectories(packages, "PCustom_*"))
                    paths.Add(Path.Combine(dir, "LocalCache", "Local", "PCustom", FileName));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The unpackaged path is still checked.
        }
        return paths;
    }
}
