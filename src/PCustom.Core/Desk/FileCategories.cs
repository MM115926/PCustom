namespace PCustom.Core.Desk;

/// <summary>The kinds of desktop items organizing sorts into boxes, by extension.</summary>
public static class FileCategories
{
    public const string Images = "Imágenes";
    public const string Documents = "Documentos";
    public const string Videos = "Vídeos";
    public const string Music = "Música";
    public const string Archives = "Comprimidos";
    public const string Installers = "Instaladores";
    public const string Code = "Código";
    public const string Shortcuts = "Accesos directos";
    public const string Folders = "Carpetas";
    public const string Other = "Otros";

    /// <summary>In the order boxes are laid out.</summary>
    public static readonly IReadOnlyList<string> All =
        new[] { Shortcuts, Documents, Images, Videos, Music, Archives, Installers, Code, Folders, Other };

    private static readonly Dictionary<string, string> ByExtension = Build();

    public static string Of(string name, bool isFolder)
    {
        if (isFolder) return Folders;
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ByExtension.GetValueOrDefault(ext, Other);
    }

    /// <summary>Files still being written or that belong to the desktop itself: never moved.</summary>
    public static bool IsTransient(string name)
    {
        var lower = name.ToLowerInvariant();
        return lower is "desktop.ini" or "thumbs.db"
               || lower.StartsWith("~$", StringComparison.Ordinal)
               || lower.EndsWith(".crdownload", StringComparison.Ordinal) || lower.EndsWith(".part", StringComparison.Ordinal)
               || lower.EndsWith(".partial", StringComparison.Ordinal) || lower.EndsWith(".tmp", StringComparison.Ordinal)
               || lower.EndsWith(".download", StringComparison.Ordinal) || lower.EndsWith(".opdownload", StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>();
        void Add(string category, string extensions)
        {
            foreach (var e in extensions.Split(' ')) map["." + e] = category;
        }
        Add(Images, "png jpg jpeg gif bmp webp tif tiff heic heif svg ico raw cr2 nef psd avif jfif");
        Add(Documents, "pdf doc docx odt rtf txt md xls xlsx ods csv ppt pptx odp epub");
        Add(Videos, "mp4 mkv avi mov wmv webm flv m4v mpg mpeg 3gp");
        Add(Music, "mp3 wav flac ogg m4a aac wma opus mid midi");
        Add(Archives, "zip rar 7z tar gz bz2 xz tgz iso cab");
        Add(Installers, "exe msi msix msixbundle appx appxbundle");
        Add(Code, "cs py js ts jsx tsx java c cpp h hpp go rs rb php html css json xml yml yaml ps1 bat cmd sh sql ipynb");
        Add(Shortcuts, "lnk url website appref-ms");
        return map;
    }
}
