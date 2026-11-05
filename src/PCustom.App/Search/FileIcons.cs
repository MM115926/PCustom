using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCustom.App.Search;

/// <summary>Windows' icon for a kind of file (by extension), kept once per kind.</summary>
internal static class FileIcons
{
    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiSmallIcon = 0x1;
    private const uint ShgfiUseFileAttributes = 0x10;
    private const uint FileAttributeNormal = 0x80;
    private const uint FileAttributeDirectory = 0x10;
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? For(string path, bool isFolder)
    {
        var ext = isFolder ? "<folder>" : Path.GetExtension(path);
        // These carry their own icon: ask for the file itself.
        var own = !isFolder && ext.ToLowerInvariant() is ".exe" or ".lnk" or ".ico" or ".url";
        var key = own ? path : ext;
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var info = new SHFILEINFO();
        var flags = ShgfiIcon | ShgfiSmallIcon | (own ? 0 : ShgfiUseFileAttributes);
        var name = own ? path : isFolder ? "folder" : "file" + ext;
        ImageSource? image = null;
        if (SHGetFileInfo(name, isFolder ? FileAttributeDirectory : FileAttributeNormal, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags) != IntPtr.Zero
            && info.hIcon != IntPtr.Zero)
        {
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                image = source;
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }
        if (Cache.Count < 500) Cache[key] = image;
        return image;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
