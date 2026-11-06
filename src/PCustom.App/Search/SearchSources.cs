using System.Data.OleDb;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using ManagedShell.ShellFolders;
using PCustom.App.Diagnostics;
using PCustom.Core.Search;
using PCustom.Core.Tasks;

namespace PCustom.App.Search;

internal enum ResultKind { App, Setting, File, Folder, Task, Note, Calc, Web, Action, History }

internal sealed record SearchResult(ResultKind Kind, string Title, string Detail, int Score, Action Open, string? Path = null,
    ShellItem? Icon = null, string Glyph = "");

/// <summary>Where the search box looks: apps, Windows settings, the task list and note, files (Windows' own index), sums, the web.</summary>
internal static class SearchSources
{
    private static readonly TimeSpan AppsLife = TimeSpan.FromMinutes(10);
    private static List<ShellItem>? _apps;
    private static DateTime _appsAt;
    private static ShellFolder? _appsFolder;

    private static readonly (string Name, string Uri)[] Settings =
    {
        ("Wi-Fi", "ms-settings:network-wifi"), ("Bluetooth y dispositivos", "ms-settings:bluetooth"), ("Pantalla", "ms-settings:display"),
        ("Sonido", "ms-settings:sound"), ("Notificaciones", "ms-settings:notifications"), ("Energía y batería", "ms-settings:powersleep"),
        ("Almacenamiento", "ms-settings:storagesense"), ("Fondo de escritorio", "ms-settings:personalization-background"),
        ("Colores y modo oscuro", "ms-settings:colors"), ("Temas", "ms-settings:themes"), ("Barra de tareas", "ms-settings:taskbar"),
        ("Inicio (menú)", "ms-settings:personalization-start"), ("Aplicaciones instaladas", "ms-settings:appsfeatures"),
        ("Aplicaciones predeterminadas", "ms-settings:defaultapps"), ("Aplicaciones de inicio", "ms-settings:startupapps"),
        ("Cuentas", "ms-settings:accounts"), ("Fecha y hora", "ms-settings:dateandtime"), ("Idioma y región", "ms-settings:regionlanguage"),
        ("Privacidad y seguridad", "ms-settings:privacy"), ("Windows Update", "ms-settings:windowsupdate"), ("Ratón", "ms-settings:mousetouchpad"),
        ("Teclado", "ms-settings:keyboard"), ("Impresoras y escáneres", "ms-settings:printers"), ("Red e internet", "ms-settings:network"),
        ("VPN", "ms-settings:network-vpn"), ("Proxy", "ms-settings:network-proxy"), ("Modo avión", "ms-settings:network-airplanemode"),
        ("Accesibilidad", "ms-settings:easeofaccess"), ("Juegos", "ms-settings:gaming"), ("Recuperación", "ms-settings:recovery"),
        ("Acerca de este PC", "ms-settings:about"), ("Micrófono (privacidad)", "ms-settings:privacy-microphone"),
        ("Cámara (privacidad)", "ms-settings:privacy-webcam"), ("Ubicación", "ms-settings:privacy-location"),
        ("Luz nocturna", "ms-settings:nightlight"), ("Multitarea", "ms-settings:multitasking"), ("Seguridad de Windows", "windowsdefender:"),
        ("Panel de control", "control"), ("Administrador de tareas", "taskmgr"),
    };

    /// <summary>Everything quick (no files): apps, settings, tasks, note, sum.</summary>
    public static List<SearchResult> Quick(string query, IEnumerable<TodoItem> todos, string note)
    {
        var results = new List<SearchResult>();
        if (Calculator.TryEvaluate(query) is { } value)
        {
            var text = Calculator.Format(value);
            results.Add(new SearchResult(ResultKind.Calc, $"= {text}", "Enter copia el resultado", 2000,
                () => System.Windows.Clipboard.SetText(text), Glyph: ""));
        }
        results.AddRange(SystemActions.Find(query));
        foreach (var app in Apps())
        {
            var score = SearchRanking.Score(app.DisplayName, query);
            if (score > 0) results.Add(new SearchResult(ResultKind.App, app.DisplayName, "Aplicación", score + 100, () => Launch($"shell:AppsFolder\\{app.Path}"), Icon: app));
        }
        foreach (var (name, uri) in Settings)
        {
            var score = SearchRanking.Score(name, query);
            if (score > 0) results.Add(new SearchResult(ResultKind.Setting, name, "Configuración", score, () => Launch(uri), Glyph: ""));
        }
        foreach (var t in todos)
        {
            var score = SearchRanking.Score(t.Title, query);
            if (score > 0) results.Add(new SearchResult(ResultKind.Task, t.Title, t.Done ? "Tarea hecha" : "Tarea", score - 50, () => { }, Glyph: t.Done ? "" : ""));
        }
        foreach (var line in note.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(400))
        {
            if (!SearchRanking.Fold(line).Contains(SearchRanking.Fold(query.Trim()), StringComparison.Ordinal) || query.Trim().Length < 2) continue;
            results.Add(new SearchResult(ResultKind.Note, line.Length > 80 ? line[..80] + "…" : line, "En tu nota", 250, () => System.Windows.Clipboard.SetText(line), Glyph: ""));
        }
        return results.OrderByDescending(r => r.Score).ToList();
    }

    public static SearchResult Web(string query) =>
        new(ResultKind.Web, $"Buscar «{query.Trim()}» en la web", "Navegador", -1,
            () => Launch("https://www.google.com/search?q=" + Uri.EscapeDataString(query.Trim())), Glyph: "");

    /// <summary>Files and folders by name from Windows Search's index (the user's folders).</summary>
    public static List<SearchResult> Files(string query, CancellationToken cancel)
    {
        var results = new List<SearchResult>();
        var q = query.Trim();
        if (q.Length < 2) return results;
        // Words of the name starting with what was typed (Windows Search's own word index), newest first,
        // leaving out the folders full of files nobody looks for by name.
        var words = string.Join(" AND ", q.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => $"\"{w.Replace("\"", "").Replace("'", "''")}*\""));
        var scope = new Uri(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).AbsoluteUri.Replace("'", "''");
        var noise = string.Concat(Noise.Select(n => $" AND NOT System.ItemPathDisplay LIKE '%{n}%'"));
        var sql = "SELECT TOP 40 System.ItemPathDisplay, System.ItemNameDisplay FROM SystemIndex " +
                  $"WHERE SCOPE='{scope}' AND CONTAINS(System.ItemNameDisplay, '{words}'){noise} ORDER BY System.Search.Rank DESC, System.DateModified DESC";
        try
        {
            using var connection = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            connection.Open();
            using var command = new OleDbCommand(sql, connection);
            using var reader = command.ExecuteReader();
            while (reader is not null && reader.Read())
            {
                if (cancel.IsCancellationRequested) break;
                var path = reader.GetValue(0) as string;
                var name = reader.GetValue(1) as string;
                if (path is null || name is null) continue;
                var isFolder = Directory.Exists(path);
                var score = Math.Max(SearchRanking.Score(name, q), SearchRanking.Score(Path.GetFileNameWithoutExtension(name), q));
                if (score == 0) continue;
                var folder = Path.GetDirectoryName(path) ?? "";
                results.Add(new SearchResult(isFolder ? ResultKind.Folder : ResultKind.File, name, Shorten(folder), Math.Max(score, 100) - 200,
                    () => Launch(path), path, Glyph: isFolder ? "" : ""));
            }
        }
        catch (Exception ex) when (ex is OleDbException or InvalidOperationException or COMException)
        {
            Log.Error("search: windows index", ex);
        }
        return results.OrderByDescending(r => r.Score).Take(15).ToList();
    }

    private static readonly string[] Noise =
    {
        @"\AppData\", @"\node_modules\", @"\.venv\", @"\venv\", @"\site-packages\", @"\.git\", @"\__pycache__\",
        @"\.gradle\", @"\.nuget\", @"\.cache\", @"\bin\Debug\", @"\obj\", @"\.vs\",
    };

    public static void Reveal(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("search: reveal", ex);
        }
    }

    public static void Launch(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("search: open", ex);
        }
    }

    /// <summary>Loads the app list ahead of the first search.</summary>
    public static void Warm() => _ = Apps();

    // Every app the Start menu lists (desktop and Store), read from the Applications folder.
    private static List<ShellItem> Apps()
    {
        if (_apps is not null && DateTime.Now - _appsAt < AppsLife) return _apps;
        try
        {
            // Kept open: its items load their icons lazily.
            var folder = new ShellFolder("shell:AppsFolder", IntPtr.Zero, false, false);
            var old = _appsFolder;
            _appsFolder = folder;
            old?.Dispose();
            _apps = folder.Files.Cast<ShellItem>().Where(f => !string.IsNullOrWhiteSpace(f.DisplayName))
                .GroupBy(f => f.DisplayName, StringComparer.CurrentCultureIgnoreCase).Select(g => g.First()).ToList();
            _appsAt = DateTime.Now;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            Log.Error("search: apps", ex);
            _apps ??= new List<ShellItem>();
        }
        return _apps;
    }

    private static string Shorten(string folder)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return folder.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + folder[home.Length..] : folder;
    }
}
