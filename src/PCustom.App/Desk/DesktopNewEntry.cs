using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;

namespace PCustom.App.Desk;

/// <summary>
/// "Caja de PCustom" in the desktop's right-click "New" menu. Explorer creates an empty .abox file;
/// PCustom removes it at once and makes a box there instead, asking for its name. The entry exists
/// only while PCustom runs (it is removed on the way out), so it never leaves files nobody handles.
/// </summary>
internal sealed class DesktopNewEntry
{
    // Explorer lists "New" entries by extension after its fixed Folder and Shortcut: ".abox" comes first.
    private const string Extension = ".abox";
    private const string OldExtension = ".pcbox";
    private const string ProgId = "PCustom.Caja";
    private const string Label = "Caja de PCustom";
    private const int ShcneAssocChanged = 0x08000000;

    private readonly DeskHost _host;
    private FileSystemWatcher? _watcher;
    private bool _registered;
    private bool _asking;

    public DesktopNewEntry(DeskHost host) => _host = host;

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
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{Extension}", throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{ProgId}", throwOnMissingSubKey: false);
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
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{OldExtension}", throwOnMissingSubKey: false);
                using (var ext = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Extension}"))
                {
                    ext.SetValue("", ProgId);
                    using var shellNew = ext.CreateSubKey("ShellNew");
                    shellNew.SetValue("NullFile", "");
                }
                using (var prog = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}"))
                {
                    prog.SetValue("", Label);
                    prog.SetValue("FriendlyTypeName", Label);
                    var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "Box.ico");
                    using var icon = prog.CreateSubKey("DefaultIcon");
                    icon.SetValue("", File.Exists(ico) ? $"\"{ico}\"" : $"\"{Environment.ProcessPath}\",0");
                }
                SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
                _registered = true;
                Log.Info("desk: new entry on");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Log.Error("desk: new entry", ex);
            }
        }
        if (_watcher is null && Directory.Exists(DeskHost.DesktopFolder))
        {
            _watcher = new FileSystemWatcher(DeskHost.DesktopFolder, "*" + Extension) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
            _watcher.Created += (_, e) => Arrived(e.FullPath);
            _watcher.Renamed += (_, e) => Arrived(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }
    }

    private void Arrived(string path) =>
        Application.Current?.Dispatcher.InvokeAsync(async () =>
        {
            if (!path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return;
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
