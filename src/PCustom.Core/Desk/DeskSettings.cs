namespace PCustom.Core.Desk;

/// <summary>How a box folded to its title (a capsule) opens.</summary>
public enum CapsuleOpen { Hover, Click }

/// <summary>
/// Boxes on the desktop: each one shows a real folder (one PCustom keeps, or one of yours), so the
/// files stay ordinary files. Boxes can be folded to a capsule and gathered in tabbed groups.
/// </summary>
public sealed class DeskSettings
{
    public const int MinOrganizeDelaySeconds = 5;
    public const int MaxOrganizeDelaySeconds = 12 * 60 * 60;

    /// <summary>Show the boxes (they are kept when off).</summary>
    public bool Enabled { get; set; } = true;

    public List<BoxSettings> Boxes { get; set; } = new();

    public CapsuleOpen CapsuleOpen { get; set; } = CapsuleOpen.Hover;

    /// <summary>Moves new files on the desktop into their category's box once they settle.</summary>
    public bool AutoOrganize { get; set; }

    /// <summary>How long a new desktop file must stay unchanged before it is moved.</summary>
    public int OrganizeDelaySeconds { get; set; } = 30;

    /// <summary>Organizing also moves folders (off: only files).</summary>
    public bool OrganizeFolders { get; set; }

    /// <summary>Category (see <see cref="FileCategories"/>) → the box its files go to.</summary>
    public Dictionary<string, string> CategoryBoxes { get; set; } = new();

    /// <summary>Rules checked before the categories when organizing: the first that matches decides the box.</summary>
    public List<BoxRule> Rules { get; set; } = new();

    /// <summary>A double click on an empty spot of the desktop hides (or shows again) its icons and the boxes.</summary>
    public bool DoubleClickHides { get; set; } = true;

    /// <summary>Icons and boxes hidden by that double click.</summary>
    public bool Hidden { get; set; }

    /// <summary>Snap boxes to each other and to the screen edges while moving them.</summary>
    public bool Snap { get; set; } = true;

    public List<NoteSettings> Notes { get; set; } = new();

    /// <summary>Repairs hand-edited or corrupt values in place.</summary>
    public void Normalize()
    {
        Boxes ??= new List<BoxSettings>();
        CategoryBoxes ??= new Dictionary<string, string>();
        Rules ??= new List<BoxRule>();
        Notes ??= new List<NoteSettings>();
        Notes.RemoveAll(n => n is null || string.IsNullOrWhiteSpace(n.Id));
        foreach (var n in Notes) n.Normalize();
        Boxes.RemoveAll(b => b is null || string.IsNullOrWhiteSpace(b.Id) || string.IsNullOrWhiteSpace(b.Folder));
        var seen = new HashSet<string>();
        Boxes.RemoveAll(b => !seen.Add(b.Id));
        foreach (var b in Boxes) b.Normalize();
        BoxGroups.Repair(Boxes);
        if (!Enum.IsDefined(CapsuleOpen)) CapsuleOpen = CapsuleOpen.Hover;
        OrganizeDelaySeconds = Math.Clamp(OrganizeDelaySeconds, MinOrganizeDelaySeconds, MaxOrganizeDelaySeconds);
        foreach (var key in CategoryBoxes.Where(p => !seen.Contains(p.Value)).Select(p => p.Key).ToList())
            CategoryBoxes.Remove(key);
        Rules.RemoveAll(r => r is null || !seen.Contains(r.BoxId ?? "") || string.IsNullOrWhiteSpace(r.Value) || !Enum.IsDefined(r.Kind));
    }

    public BoxSettings? Find(string? id) => id is null ? null : Boxes.FirstOrDefault(b => b.Id == id);
}

public sealed class BoxSettings
{
    public const double MinWidth = 120;
    public const double MinHeight = 80;
    public const double MaxSide = 2000;
    public const double MinIconSize = 24;
    public const double MaxIconSize = 96;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Title { get; set; } = "Caja";

    /// <summary>The folder shown.</summary>
    public string Folder { get; set; } = "";

    /// <summary>A folder PCustom made for the box (otherwise one of yours, only shown).</summary>
    public bool Managed { get; set; }

    /// <summary>Windows device name of the monitor; null means the primary.</summary>
    public string? Monitor { get; set; }

    /// <summary>Top-left corner as fractions of the monitor's work area.</summary>
    public double X { get; set; } = 0.05;

    public double Y { get; set; } = 0.08;

    /// <summary>Size in device-independent pixels (the monitor's scale applies).</summary>
    public double Width { get; set; } = 320;

    public double Height { get; set; } = 240;

    /// <summary>Folded to its title bar (a capsule).</summary>
    public bool Collapsed { get; set; }

    /// <summary>The box whose window holds this one as a tab; null when it has its own window.</summary>
    public string? GroupOf { get; set; }

    /// <summary>For a group's first box: the tab shown.</summary>
    public string? ActiveTab { get; set; }

    public double IconSize { get; set; } = 48;

    /// <summary>This box's own background picture (instead of the one for every card).</summary>
    public string? Image { get; set; }

    public BoxSort Sort { get; set; } = BoxSort.Name;

    public bool SortDescending { get; set; }

    /// <summary>Rows with name, date and size instead of icons.</summary>
    public bool ListView { get; set; }

    /// <summary>Only recent files of the folder (for "Descargas de hoy" and the like).</summary>
    public BoxFilter Filter { get; set; }

    /// <summary>Where the box was for each set of monitors (see <see cref="BoxLayouts.Key"/>).</summary>
    public Dictionary<string, BoxSpot> Spots { get; set; } = new();

    public void Normalize()
    {
        Title = string.IsNullOrWhiteSpace(Title) ? "Caja" : Title.Trim();
        X = double.IsFinite(X) ? Math.Clamp(X, 0, 0.98) : 0.05;
        Y = double.IsFinite(Y) ? Math.Clamp(Y, 0, 0.98) : 0.08;
        Width = double.IsFinite(Width) ? Math.Clamp(Width, MinWidth, MaxSide) : 320;
        Height = double.IsFinite(Height) ? Math.Clamp(Height, MinHeight, MaxSide) : 240;
        IconSize = double.IsFinite(IconSize) ? Math.Clamp(IconSize, MinIconSize, MaxIconSize) : 48;
        if (GroupOf == Id) GroupOf = null;
        if (!Enum.IsDefined(Sort)) Sort = BoxSort.Name;
        if (!Enum.IsDefined(Filter)) Filter = BoxFilter.All;
        Spots ??= new Dictionary<string, BoxSpot>();
        foreach (var key in Spots.Where(p => p.Value is null).Select(p => p.Key).ToList()) Spots.Remove(key);
        foreach (var spot in Spots.Values) spot.Normalize();
    }
}
