using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;

namespace PCustom.App.Desk;

/// <summary>
/// An entry of the desktop's right-click "New" menu ("Caja de PCustom", "Nota de PCustom"). Explorer
/// creates an empty file of that kind; PCustom removes it at once and makes a box (asking its name)
/// or a note there instead. The entry exists only while PCustom runs (it is removed on the way out),
/// so it never leaves files nobody handles.
/// </summary>
internal sealed class DesktopNewEntry
{
    /// <summary>What an entry makes. Explorer lists "New" entries by extension after its fixed Folder and Shortcut, so these come first.</summary>
    public sealed record Kind(string Extension, string ProgId, string Label, string Icon, string? OldExtension);

    public static readonly Kind Box = new(".abox", "PCustom.Caja", "Caja de PCustom", "Box.ico", ".pcbox");
    public static readonly Kind Note = new(".abpnote", "PCustom.Nota", "Nota de PCustom", "Note.ico", null);

    private const int ShcneAssocChanged = 0x08000000;

    private readonly DeskHost _host;
    private readonly Kind _kind;
    private FileSystemWatcher? _watcher;
    private bool _registered;
    private bool _asking;

    public DesktopNewEntry(DeskHost host, Kind kind)
    {
        _host = host;
        _kind = kind;
    }

    public void Apply(bool on)
    {
        if (on) Start();
        else Stop();
    }

    public void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (!_registered) return;
        _registered = false;
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{_kind.Extension}", throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{_kind.ProgId}", throwOnMissingSubKey: false);
            SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Error("desk: new entry removal", ex);
        }
    }

    private void Start()
    {
        if (!_registered)
        {
            try
            {
                if (_kind.OldExtension is { } old)
                    Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{old}", throwOnMissingSubKey: false);
                using (var ext = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{_kind.Extension}"))
                {
                    ext.SetValue("", _kind.ProgId);
                    using var shellNew = ext.CreateSubKey("ShellNew");
                    shellNew.SetValue("NullFile", "");
                }
                using (var prog = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{_kind.ProgId}"))
                {
                    prog.SetValue("", _kind.Label);
                    prog.SetValue("FriendlyTypeName", _kind.Label);
                    var ico = Path.Combine(AppContext.BaseDirectory, "Assets", _kind.Icon);
                    using var icon = prog.CreateSubKey("DefaultIcon");
                    icon.SetValue("", File.Exists(ico) ? $"\"{ico}\"" : $"\"{Environment.ProcessPath}\",0");
                }
                SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
                _registered = true;
                Log.Info($"desk: new entry {_kind.Extension} on");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Log.Error("desk: new entry", ex);
            }
        }
        if (_watcher is null && Directory.Exists(DeskHost.DesktopFolder))
        {
            _watcher = new FileSystemWatcher(DeskHost.DesktopFolder, "*" + _kind.Extension) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
            _watcher.Created += (_, e) => Arrived(e.FullPath);
            _watcher.Renamed += (_, e) => Arrived(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }
    }

    private void Arrived(string path) =>
        Application.Current?.Dispatcher.InvokeAsync(async () =>
        {
            if (!path.EndsWith(_kind.Extension, StringComparison.OrdinalIgnoreCase)) return;
            Native.GetCursorPos(out var at);
            // Explorer still holds the new file for a moment (it is about to let you rename it).
            for (var i = 0; i < 20 && File.Exists(path); i++)
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(100);
                }
            }
            if (_asking) return;
            _asking = true;
            try
            {
                if (_kind == Note)
                {
                    _host.NewNote(at.X, at.Y);
                    return;
                }
                var title = DarkDialog.Ask(null, "Nueva caja", "Caja", 4, "Crear");
                if (string.IsNullOrWhiteSpace(title)) return;
                try
                {
                    _host.NewBoxAt(title.Trim(), at.X, at.Y);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    DarkDialog.Inform(null, "No se pudo crear la carpeta de la caja", ex.Message);
                    return;
                }
                _host.Desk.Enabled = true;
                _host.Changed();
            }
            finally
            {
                _asking = false;
            }
        });

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
