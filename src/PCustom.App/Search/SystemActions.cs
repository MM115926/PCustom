using System.IO;
using System.Runtime.InteropServices;
using PCustom.App.Desk;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Search;

namespace PCustom.App.Search;

/// <summary>What the search box can do besides opening things: power, session, recycle bin, known folders, a note or a box.</summary>
internal static class SystemActions
{
    private sealed record Action(string Title, string Detail, string Glyph, string[] Words, System.Action Run);

    private static readonly Action[] All =
    {
        new("Apagar", "Apaga el equipo", "", new[] { "apagar", "shutdown", "apagar equipo" },
            () => Confirmed("¿Apagar el equipo?", "Se cerrarán todas las aplicaciones.", "Apagar", () => Shutdown("/s /t 0"))),
        new("Reiniciar", "Reinicia el equipo", "", new[] { "reiniciar", "restart", "reboot" },
            () => Confirmed("¿Reiniciar el equipo?", "Se cerrarán todas las aplicaciones.", "Reiniciar", () => Shutdown("/r /t 0"))),
        new("Suspender", "Pone el equipo en suspensión", "", new[] { "suspender", "dormir", "sleep" },
            () => SetSuspendState(false, false, false)),
        new("Bloquear", "Bloquea la sesión", "", new[] { "bloquear", "lock" }, () => LockWorkStation()),
        new("Cerrar sesión", "Cierra la sesión de Windows", "", new[] { "cerrar sesion", "logout", "salir" },
            () => Confirmed("¿Cerrar la sesión?", "Se cerrarán todas las aplicaciones.", "Cerrar sesión", () => Shutdown("/l"))),
        new("Vaciar la papelera", "Windows pide confirmación", "", new[] { "vaciar papelera", "papelera", "empty recycle bin" },
            () => SHEmptyRecycleBin(IntPtr.Zero, null, 0)),
        new("Papelera de reciclaje", "Carpeta", "", new[] { "papelera" }, () => SearchSources.Launch("shell:RecycleBinFolder")),
        new("Descargas", "Carpeta", "", new[] { "descargas", "downloads" }, () => SearchSources.Launch(KnownFolders.Downloads)),
        new("Documentos", "Carpeta", "", new[] { "documentos", "documents" },
            () => SearchSources.Launch(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments))),
        new("Imágenes", "Carpeta", "", new[] { "imagenes", "fotos", "pictures" },
            () => SearchSources.Launch(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))),
        new("Música", "Carpeta", "", new[] { "musica", "music" },
            () => SearchSources.Launch(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic))),
        new("Vídeos", "Carpeta", "", new[] { "videos" },
            () => SearchSources.Launch(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos))),
        new("Escritorio", "Carpeta", "", new[] { "escritorio", "desktop" },
            () => SearchSources.Launch(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))),
        new("Este equipo", "Unidades y dispositivos", "", new[] { "este equipo", "mi pc", "this pc" },
            () => SearchSources.Launch("shell:MyComputerFolder")),
        new("Carpeta personal", "Carpeta", "", new[] { "carpeta personal", "usuario", "home" },
            () => SearchSources.Launch(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))),
        new("Nueva nota", "Una nota en el escritorio", "", new[] { "nueva nota", "nota", "note" }, NewNote),
        new("Nueva caja", "Una caja en el escritorio", "", new[] { "nueva caja", "caja", "box" }, NewBox),
    };

    public static IEnumerable<SearchResult> Find(string query)
    {
        var q = query.Trim();
        if (q.Length < 2) yield break;
        foreach (var a in All)
        {
            var score = Math.Max(SearchRanking.Score(a.Title, q), a.Words.Max(w => SearchRanking.Score(w, q)));
            if (score > 0) yield return new SearchResult(ResultKind.Action, a.Title, a.Detail, score + 150, a.Run, Glyph: a.Glyph);
        }
    }

    private static void Confirmed(string title, string text, string ok, System.Action run)
    {
        if (DarkDialog.Confirm(null, title, text, ok, danger: true)) run();
    }

    private static void Shutdown(string arguments)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments) { CreateNoWindow = true, UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("search: shutdown", ex);
        }
    }

    private static void NewNote()
    {
        if (DeskHost.Current is not { } host) return;
        host.NewNote();
    }

    private static void NewBox()
    {
        if (DeskHost.Current is not { } host) return;
        var title = DarkDialog.Ask(null, "Nueva caja", "Caja", 4, "Crear");
        if (string.IsNullOrWhiteSpace(title)) return;
        try
        {
            host.NewBox(title.Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DarkDialog.Inform(null, "No se pudo crear la carpeta de la caja", ex.Message);
            return;
        }
        host.Desk.Enabled = true;
        host.Changed();
    }

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll")]
    private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWakeEvents);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);
}
