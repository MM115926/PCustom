using System.IO;
using System.Windows;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Desk;
using PCustom.Core.Settings;

namespace PCustom.App.Desk;

/// <summary>
/// Keeps one window per box (or group of boxes) on the desktop, creates and removes boxes, and
/// organizes the desktop into them: on request, with a preview, or by itself as new files settle.
/// </summary>
internal sealed class DeskHost
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly Dictionary<string, BoxWindow> _windows = new();
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Dictionary<string, (DateTime Seen, long Size)> _pending = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private DesktopNewEntry? _newEntry;
    private DesktopNewEntry? _newNote;
    private readonly Dictionary<string, NoteWindow> _notes = new();
    private DesktopToggle? _toggle;
    private readonly DispatcherTimer _debug = new() { Interval = TimeSpan.FromMilliseconds(400) };

    public DeskHost(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        Current = this;
        _settle.Tick += (_, _) => MoveSettled();
    }

    /// <summary>The running one (the settings page reaches it from here).</summary>
    public static DeskHost? Current { get; private set; }

    public DeskSettings Desk => _settings.Desk;

    public CardSettings Cards => _settings.Cards;

    public static string DesktopFolder => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>Where the boxes PCustom makes keep their files.</summary>
    public static string ManagedRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCustom", "Cajas");

    public void Apply()
    {
        var leaders = Desk.Enabled ? BoxGroups.Leaders(Desk.Boxes) : Array.Empty<BoxSettings>();
        foreach (var id in _windows.Keys.Where(id => leaders.All(l => l.Id != id)).ToList())
        {
            _windows[id].Close();
            _windows.Remove(id);
        }
        foreach (var leader in leaders)
        {
            if (_windows.TryGetValue(leader.Id, out var window))
            {
                window.Refresh();
                continue;
            }
            window = new BoxWindow(this, leader) { Width = leader.Width, Height = leader.Height };
            _windows[leader.Id] = window;
            window.Show();
        }
        ApplyWatcher();
        (_newEntry ??= new DesktopNewEntry(this, DesktopNewEntry.Box)).Apply(true);
        (_newNote ??= new DesktopNewEntry(this, DesktopNewEntry.Note)).Apply(true);
        ApplyNotes();
        (_toggle ??= new DesktopToggle(this)).Apply(Desk.DoubleClickHides);
        // Without the double click there is no way back, so turning it off shows everything again.
        if (Desk.Hidden) SetHidden(Desk.DoubleClickHides, save: false);
        if (!_debug.IsEnabled)
        {
            _debug.Tick += (_, _) => OnDebug();
            _debug.Start();
        }
    }

    // Agent checks without the pointer.
    private void OnDebug()
    {
        if (DebugFlags.Consume("desk-toggle")) SetHidden(!Desk.Hidden);
        if (DebugFlags.Consume("desk-new-note")) NewNote();
        if (DebugFlags.Consume("desk-icons-state"))
            Log.Info($"desk debug: hidden={Desk.Hidden} notes={_notes.Count} boxes={_windows.Count}");
    }

    // ---- Hiding everything (double click on the desktop) ----

    /// <summary>Hides (or shows again) the desktop icons, the boxes and the notes.</summary>
    public void SetHidden(bool hidden, bool save = true)
    {
        Desk.Hidden = hidden;
        DesktopToggle.SetIconsVisible(!hidden);
        foreach (var w in _windows.Values) w.SetShown(!hidden);
        foreach (var n in _notes.Values) n.SetShown(!hidden);
        if (save) Save();
        Log.Info(hidden ? "desk: hidden" : "desk: shown");
    }

    // ---- Notes ----

    private void ApplyNotes()
    {
        foreach (var id in _notes.Keys.Where(id => Desk.Notes.All(n => n.Id != id)).ToList())
        {
            _notes[id].Close();
            _notes.Remove(id);
        }
        foreach (var note in Desk.Notes)
        {
            if (_notes.TryGetValue(note.Id, out var window))
            {
                window.Refresh();
                continue;
            }
            window = new NoteWindow(this, note);
            _notes[note.Id] = window;
            window.Show();
            if (Desk.Hidden) window.SetShown(false);
        }
    }

    /// <summary>A new sticky note, at a screen point (device pixels) when given; it opens ready to type.</summary>
    public NoteSettings NewNote(int? x = null, int? y = null)
    {
        var note = new NoteSettings { Color = Desk.Notes.Count % NoteSettings.Colors.Length };
        var monitors = PCustom.App.Interop.Monitors.Enumerate();
        if (x is { } px && y is { } py && monitors.FirstOrDefault(a => px >= a.WorkArea.Left && px < a.WorkArea.Right && py >= a.WorkArea.Top && py < a.WorkArea.Bottom) is { } m)
        {
            var wa = m.WorkArea;
            note.Monitor = m.DeviceName;
            note.X = Math.Clamp((px - wa.Left) / (double)Math.Max(1, wa.Right - wa.Left), 0, 0.9);
            note.Y = Math.Clamp((py - wa.Top) / (double)Math.Max(1, wa.Bottom - wa.Top), 0, 0.9);
        }
        else
        {
            note.X = Math.Min(0.85, 0.35 + Desk.Notes.Count % 5 * 0.03);
            note.Y = Math.Min(0.85, 0.25 + Desk.Notes.Count % 5 * 0.04);
        }
        Desk.Notes.Add(note);
        if (Desk.Hidden) SetHidden(false, save: false);
        Save();
        ApplyNotes();
        if (_notes.TryGetValue(note.Id, out var window)) window.StartTyping();
        Log.Info("desk: new note");
        return note;
    }

    public void RemoveNote(NoteSettings note)
    {
        Desk.Notes.Remove(note);
        Save();
        ApplyNotes();
    }

    // ---- Layouts: where the boxes go for each set of monitors ----

    public static string LayoutKey() =>
        BoxLayouts.Key(PCustom.App.Interop.Monitors.Enumerate().Select(m => (m.DeviceName, m.WorkArea.Right - m.WorkArea.Left, m.WorkArea.Bottom - m.WorkArea.Top)));

    /// <summary>Puts a box where it was for the monitors now connected; true when it moved or resized.</summary>
    public bool RestoreLayout(BoxSettings box)
    {
        var key = LayoutKey();
        var devices = PCustom.App.Interop.Monitors.Enumerate().Select(m => m.DeviceName).ToList();
        var changed = BoxLayouts.Restore(box, key, devices);
        if (!box.Spots.ContainsKey(key)) BoxLayouts.Remember(box, key);
        if (changed) Save();
        return changed;
    }

    /// <summary>After the box moved or was resized by hand: remembered for this set of monitors.</summary>
    public void RememberLayout(BoxSettings box)
    {
        BoxLayouts.Remember(box, LayoutKey());
        Save();
    }

    /// <summary>The other boxes' windows, in device pixels (for snapping).</summary>
    public IEnumerable<PCustom.App.Interop.Native.RECT> OtherBoxRects(BoxWindow except) =>
        _windows.Values.Where(w => w != except && w.IsVisible).Select(w => w.ScreenRect());

    // ---- Rules ----

    // The box a rule sends an item to (its folder, and the reason shown in the preview).
    private (string Folder, string Label)? RuleFor(string path, bool isFolder)
    {
        if (Desk.Rules.Count == 0) return null;
        DateTime modified;
        try
        {
            modified = isFolder ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (BoxRules.BoxFor(Desk.Rules, Path.GetFileName(path), isFolder, modified, DateTime.UtcNow) is not { } id
            || Desk.Find(id) is not { } box || !Directory.Exists(box.Folder)) return null;
        return (box.Folder, $"Regla · {box.Title}");
    }

    public void Stop()
    {
        _newEntry?.Stop();
        _newNote?.Stop();
        _toggle?.Stop();
        _debug.Stop();
        // Never leave the desktop icons hidden once PCustom is gone.
        if (Desk.Hidden) DesktopToggle.SetIconsVisible(true);
        foreach (var n in _notes.Values) n.Close();
        _notes.Clear();
        foreach (var w in _windows.Values) w.Close();
        _windows.Clear();
        _watcher?.Dispose();
        _watcher = null;
        _settle.Stop();
    }

    /// <summary>After a change to the boxes (groups, names, folders): saves and re-syncs the windows.</summary>
    public void Changed()
    {
        Save();
        Apply();
    }

    public void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("desk: settings save", ex);
        }
    }

    // ---- Boxes ----

    /// <summary>A new box with a folder of its own (made under Documents\PCustom\Cajas).</summary>
    public BoxSettings NewBox(string title)
    {
        var folder = DesktopOrganizer.FreeName(ManagedRoot, DesktopOrganizer.SafeFolderName(title), true, p => Directory.Exists(p) || File.Exists(p));
        Directory.CreateDirectory(folder);
        var box = new BoxSettings { Title = title, Folder = folder, Managed = true };
        PlaceNew(box);
        Desk.Boxes.Add(box);
        Log.Info($"desk: new box {title}");
        return box;
    }

    /// <summary>A new box with its corner at a screen point (device pixels), e.g. where the desktop was right-clicked.</summary>
    public BoxSettings NewBoxAt(string title, int x, int y)
    {
        var box = NewBox(title);
        var monitors = PCustom.App.Interop.Monitors.Enumerate();
        var m = monitors.FirstOrDefault(a => x >= a.WorkArea.Left && x < a.WorkArea.Right && y >= a.WorkArea.Top && y < a.WorkArea.Bottom);
        if (m is not null)
        {
            var wa = m.WorkArea;
            box.Monitor = m.DeviceName;
            box.X = Math.Clamp((x - wa.Left) / (double)Math.Max(1, wa.Right - wa.Left), 0, 0.9);
            box.Y = Math.Clamp((y - wa.Top) / (double)Math.Max(1, wa.Bottom - wa.Top), 0, 0.9);
        }
        return box;
    }

    /// <summary>A box showing a known folder, newest first, optionally only recent files.</summary>
    public BoxSettings SpecialBox(string title, string folder, BoxFilter filter)
    {
        var box = MapFolder(folder);
        box.Title = title;
        box.Sort = BoxSort.Date;
        box.SortDescending = true;
        box.Filter = filter;
        box.ListView = true;
        return box;
    }

    /// <summary>The special boxes on offer: name, folder, filter.</summary>
    public static IEnumerable<(string Title, string Folder, BoxFilter Filter)> Specials()
    {
        var downloads = KnownFolders.Downloads;
        yield return ("Recientes", Environment.GetFolderPath(Environment.SpecialFolder.Recent), BoxFilter.Week);
        yield return ("Descargas de hoy", downloads, BoxFilter.Today);
        yield return ("Descargas", downloads, BoxFilter.All);
        yield return ("Capturas", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots"), BoxFilter.All);
    }

    /// <summary>A box showing one of your folders, untouched.</summary>
    public BoxSettings MapFolder(string folder)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        var box = new BoxSettings { Title = name.Length == 0 ? folder : name, Folder = folder, Managed = false };
        PlaceNew(box);
        Desk.Boxes.Add(box);
        Log.Info("desk: mapped a folder");
        return box;
    }

    public void ChooseFolder(BoxSettings box, Window? owner)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = $"Carpeta de «{box.Title}»" };
        if (Directory.Exists(box.Folder)) dialog.InitialDirectory = box.Folder;
        if (dialog.ShowDialog(owner) != true) return;
        box.Folder = dialog.FolderName;
        box.Managed = false;
        Changed();
    }

    public void Remove(BoxSettings box)
    {
        BoxGroups.Remove(Desk.Boxes, box);
        foreach (var key in Desk.CategoryBoxes.Where(p => p.Value == box.Id).Select(p => p.Key).ToList())
            Desk.CategoryBoxes.Remove(key);
        Changed();
    }

    // Cascades new boxes over the primary monitor's work area.
    private void PlaceNew(BoxSettings box)
    {
        var n = Desk.Boxes.Count;
        box.Monitor = null;
        box.X = Math.Min(0.9, 0.03 + n % 4 * 0.235);
        box.Y = Math.Min(0.9, 0.05 + n / 4 % 3 * 0.31);
    }

    // ---- Organizing ----

    /// <summary>The box a category goes to; with <paramref name="create"/>, a new box when it has none.</summary>
    public string? FolderFor(string category, bool create)
    {
        if (Desk.CategoryBoxes.TryGetValue(category, out var id) && Desk.Find(id) is { } box && Directory.Exists(box.Folder))
            return box.Folder;
        if (!create) return null;
        var made = NewBox(category);
        Desk.CategoryBoxes[category] = made.Id;
        return made.Folder;
    }

    public List<PlannedMove> PlanDesktop(Func<string, string?> folderFor)
    {
        var items = new List<(string, bool)>();
        try
        {
            foreach (var d in Directory.EnumerateDirectories(DesktopFolder)) items.Add((d, true));
            foreach (var f in Directory.EnumerateFiles(DesktopFolder))
                if ((File.GetAttributes(f) & (FileAttributes.Hidden | FileAttributes.System)) == 0) items.Add((f, false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("desk: read desktop", ex);
        }
        return DesktopOrganizer.Plan(items, folderFor, p => File.Exists(p) || Directory.Exists(p), Desk.OrganizeFolders,
            Desk.Boxes.Select(b => b.Folder).ToList(), RuleFor);
    }

    /// <summary>Moves the items; returns the ones that could not be moved, with why.</summary>
    public List<string> Perform(IEnumerable<PlannedMove> moves)
    {
        var failed = new List<string>();
        var done = 0;
        foreach (var m in moves)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(m.Target)!);
                if (m.IsFolder) Directory.Move(m.Source, m.Target);
                else File.Move(m.Source, m.Target);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add($"{Path.GetFileName(m.Source)}: {ex.Message}");
            }
        }
        Log.Info($"desk: organized {done}, {failed.Count} failed");
        return failed;
    }

    /// <summary>Opens the preview of organizing the desktop now.</summary>
    public void OrganizeNow() => new OrganizeWindow(this).Show();

    // New files on the desktop wait until they stop changing, then go to their box.
    private void ApplyWatcher()
    {
        var on = Desk.AutoOrganize && Directory.Exists(DesktopFolder);
        if (on && _watcher is null)
        {
            _watcher = new FileSystemWatcher(DesktopFolder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite };
            _watcher.Created += (_, e) => Note(e.FullPath);
            _watcher.Renamed += (_, e) => Note(e.FullPath);
            _watcher.Changed += (_, e) => Note(e.FullPath);
            _watcher.EnableRaisingEvents = true;
            _settle.Start();
            Log.Info("desk: auto organize on");
        }
        else if (!on && _watcher is not null)
        {
            _watcher.Dispose();
            _watcher = null;
            _settle.Stop();
            _pending.Clear();
            Log.Info("desk: auto organize off");
        }
    }

    private void Note(string path) => Application.Current?.Dispatcher.InvokeAsync(() => _pending[path] = (DateTime.Now, -1));

    private void MoveSettled()
    {
        if (_pending.Count == 0) return;
        var delay = TimeSpan.FromSeconds(Desk.OrganizeDelaySeconds);
        var ready = new List<(string, bool)>();
        foreach (var (path, (seen, size)) in _pending.ToList())
        {
            var isFolder = Directory.Exists(path);
            if (!isFolder && !File.Exists(path))
            {
                _pending.Remove(path);
                continue;
            }
            var now = isFolder ? 0 : SafeSize(path);
            if (now != size)
            {
                _pending[path] = (DateTime.Now, now);
                continue;
            }
            if (DateTime.Now - seen < delay || (!isFolder && IsLocked(path))) continue;
            _pending.Remove(path);
            ready.Add((path, isFolder));
        }
        if (ready.Count == 0) return;
        var moves = DesktopOrganizer.Plan(ready, c => FolderFor(c, create: true), p => File.Exists(p) || Directory.Exists(p),
            Desk.OrganizeFolders, Desk.Boxes.Select(b => b.Folder).ToList(), RuleFor);
        if (moves.Count == 0) return;
        Perform(moves);
        Changed();
    }

    private static long SafeSize(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -2;
        }
    }

    private static bool IsLocked(string path)
    {
        try
        {
            using var _ = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
