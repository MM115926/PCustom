using System.IO;

namespace PCustom.App.Diagnostics;

/// <summary>
/// File flags in %LocalAppData%\PCustom\debug (MSIX-redirected for the packaged app; see
/// scripts/dock-debug.ps1). They let an agent drive the dock without moving the user's cursor.
/// </summary>
internal static class DebugFlags
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCustom", "debug");

    /// <summary>A persistent flag: true while the file exists.</summary>
    public static bool IsSet(string name)
    {
        try
        {
            return File.Exists(Path.Combine(Dir, name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A one-shot flag: true once, and the file is deleted.</summary>
    public static bool Consume(string name)
    {
        try
        {
            var path = Path.Combine(Dir, name);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
