using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.ShellFolders;
using Microsoft.Win32;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.App.Dock;

/// <summary>Pins: seeding from the Windows taskbar, match keys, icons, names and launching.</summary>
internal sealed class PinCatalog : IDisposable
{
    private readonly Dictionary<string, ShellItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PinKey> _keys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Windows 11 taskbar pins: .lnk files plus packaged-app ids from the Taskband blob.</summary>
    public static List<PinnedApp> SeedFromWindows()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        var shortcuts = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.lnk") : Array.Empty<string>();
        byte[]? favorites = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband");
            favorites = key?.GetValue("Favorites") as byte[];
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Error("dock: taskband read", ex);
        }
        var pins = PinSeed.FromFavorites(favorites, shortcuts).ToList();
        Log.Info($"dock: seeded {pins.Count} pins ({shortcuts.Length} shortcuts, taskband={(favorites is null ? "none" : "read")})");
        return pins;
    }

    /// <summary>Drops shortcut pins whose .lnk no longer exists (unpinned or uninstalled meanwhile).</summary>
    public static List<PinnedApp> WithoutMissing(IEnumerable<PinnedApp> pins) =>
        pins.Where(p => p.Kind == PinKind.AppId || File.Exists(p.Target)).ToList();

    public PinKey KeyFor(PinnedApp pin)
    {
        if (_keys.TryGetValue(pin.Target, out var cached)) return cached;
        // Shortcut pins hold a .lnk path, or an .exe path when pinned from a running window. A .lnk
        // may carry an AppUserModelID (Chrome's "Chrome", File Explorer's, which has no target path).
        var isExe = pin.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        var key = pin.Kind == PinKind.AppId
            ? new PinKey(pin, pin.Target, null)
            : isExe
                ? new PinKey(pin, null, pin.Target)
                : new PinKey(pin, ShortcutAppId(pin.Target), ResolveShortcutTarget(pin.Target));
        _keys[pin.Target] = key;
        return key;
    }

    /// <summary>Icon (loaded asynchronously by ManagedShell; bind to <see cref="ShellItem.LargeIcon"/>).</summary>
    public ShellItem ItemFor(PinnedApp pin)
    {
        if (_items.TryGetValue(pin.Target, out var item)) return item;
        item = new ShellItem(pin.Kind == PinKind.AppId ? @"shell:AppsFolder\" + pin.Target : pin.Target);
        _items[pin.Target] = item;
        return item;
    }

    public string NameFor(PinnedApp pin)
    {
        var name = ItemFor(pin).DisplayName;
        return string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(pin.Target) : name;
    }

    public ImageSource? IconFor(PinnedApp pin) => ItemFor(pin).LargeIcon;

    public static void Launch(PinnedApp pin)
    {
        try
        {
            if (pin.Kind == PinKind.AppId)
            {
                // Only packaged apps ("Family!App") can be activated; the ids the shell gives desktop apps
                // (Chrome, File Explorer) start from the Apps folder instead.
                if (!pin.Target.Contains('!') || !ShellHelper.ActivateApplication(pin.Target))
                    Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + pin.Target) { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo(pin.Target) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Log.Error("dock: launch", ex);
        }
    }

    /// <summary>Starts a new instance of an unpinned running app from its executable.</summary>
    public static void LaunchExe(string exePath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("dock: launch exe", ex);
        }
    }

    private static string? ShortcutAppId(string lnk)
    {
        var iid = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
        if (TaskbarNative.SHGetPropertyStoreFromParsingName(lnk, IntPtr.Zero, TaskbarNative.GPS_DEFAULT, ref iid,
                out var store) != 0 || store is null)
        {
            return null;
        }
        var key = new NativeMethods.PROPERTYKEY { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
        var value = new NativeMethods.PropVariant();
        try
        {
            store.GetValue(ref key, out value);
            return value.Value is string id && !string.IsNullOrWhiteSpace(id) ? id : null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            Log.Error("dock: shortcut app id", ex);
            return null;
        }
        finally
        {
            value.Clear();
            System.Runtime.InteropServices.Marshal.ReleaseComObject(store);
        }
    }

    private static string? ResolveShortcutTarget(string lnk)
    {
        try
        {
            var target = ShellLinkHelper.GetLinkTarget(IntPtr.Zero, lnk);
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            Log.Error("dock: resolve shortcut", ex);
            return null;
        }
    }

    public void Dispose()
    {
        foreach (var item in _items.Values) item.Dispose();
        _items.Clear();
    }
}
