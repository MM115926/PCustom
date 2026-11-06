using System.Globalization;
using System.Text;

namespace PCustom.Core.Desk;

public enum BoxSort { Name, Date, Type, Size }

public enum BoxFilter { All, Today, Week }

public enum RuleKind { Extension, NameContains, OlderThanDays }

/// <summary>"Files like this go to that box" when organizing the desktop.</summary>
public sealed class BoxRule
{
    public RuleKind Kind { get; set; }

    /// <summary>Extensions ("pdf, docx"), a piece of the name, or a number of days.</summary>
    public string Value { get; set; } = "";

    public string BoxId { get; set; } = "";

    /// <summary>How the rule reads in the list ("Archivos .pdf, .docx").</summary>
    public string Describe() => Kind switch
    {
        RuleKind.Extension => "Archivos " + string.Join(", ", BoxRules.Extensions(Value).Select(e => "." + e)),
        RuleKind.NameContains => $"El nombre contiene «{Value.Trim()}»",
        _ => $"Sin cambios hace más de {Value.Trim()} días",
    };
}

public static class BoxRules
{
    /// <summary>The box of the first rule the item matches, or null.</summary>
    public static string? BoxFor(IEnumerable<BoxRule> rules, string name, bool isFolder, DateTime modifiedUtc, DateTime nowUtc) =>
        rules.FirstOrDefault(r => Matches(r, name, isFolder, modifiedUtc, nowUtc))?.BoxId;

    public static bool Matches(BoxRule rule, string name, bool isFolder, DateTime modifiedUtc, DateTime nowUtc)
    {
        switch (rule.Kind)
        {
            case RuleKind.Extension:
                if (isFolder) return false;
                var ext = Path.GetExtension(name).TrimStart('.');
                return ext.Length > 0 && Extensions(rule.Value).Contains(ext, StringComparer.OrdinalIgnoreCase);
            case RuleKind.NameContains:
                var piece = Fold(rule.Value.Trim());
                return piece.Length > 0 && Fold(isFolder ? name : Path.GetFileNameWithoutExtension(name)).Contains(piece, StringComparison.Ordinal);
            case RuleKind.OlderThanDays:
                return int.TryParse(rule.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) && days >= 0
                       && nowUtc - modifiedUtc > TimeSpan.FromDays(days);
            default:
                return false;
        }
    }

    /// <summary>"pdf, .DOCX ;txt" → pdf, docx, txt.</summary>
    public static List<string> Extensions(string value) =>
        value.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant()).Where(e => e.Length > 0).Distinct().ToList();

    private static string Fold(string s)
    {
        var d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c);
        return b.ToString();
    }
}

/// <summary>One item shown in a box, as far as ordering and filtering care.</summary>
public readonly record struct BoxEntry(string Name, bool IsFolder, DateTime Modified, long Size);

public static class BoxOrder
{
    /// <summary>Folders first, then by the chosen key (ties by name).</summary>
    public static List<T> Arrange<T>(IEnumerable<T> items, Func<T, BoxEntry> entry, BoxSort sort, bool descending, BoxFilter filter, DateTime now)
    {
        var shown = items.Where(i => Passes(entry(i), filter, now));
        var byName = StringComparer.Create(CultureInfo.GetCultureInfo("es-ES"), CompareOptions.IgnoreCase);
        IOrderedEnumerable<T> ordered = shown.OrderBy(i => entry(i).IsFolder ? 0 : 1);
        ordered = sort switch
        {
            BoxSort.Date => descending ? ordered.ThenByDescending(i => entry(i).Modified) : ordered.ThenBy(i => entry(i).Modified),
            BoxSort.Size => descending ? ordered.ThenByDescending(i => entry(i).Size) : ordered.ThenBy(i => entry(i).Size),
            BoxSort.Type => descending
                ? ordered.ThenByDescending(i => Path.GetExtension(entry(i).Name), StringComparer.OrdinalIgnoreCase)
                : ordered.ThenBy(i => Path.GetExtension(entry(i).Name), StringComparer.OrdinalIgnoreCase),
            _ => descending ? ordered.ThenByDescending(i => entry(i).Name, byName) : ordered.ThenBy(i => entry(i).Name, byName),
        };
        return ordered.ThenBy(i => entry(i).Name, byName).ToList();
    }

    public static bool Passes(BoxEntry e, BoxFilter filter, DateTime now) => filter switch
    {
        BoxFilter.Today => e.Modified.Date == now.Date,
        BoxFilter.Week => now - e.Modified <= TimeSpan.FromDays(7),
        _ => true,
    };

    /// <summary>"1,2 MB", "340 KB", "12 B".</summary>
    public static string Size(long bytes)
    {
        var es = CultureInfo.GetCultureInfo("es-ES");
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0", es) + " KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024).ToString("0.#", es) + " MB";
        return (bytes / 1024.0 / 1024 / 1024).ToString("0.##", es) + " GB";
    }
}

/// <summary>A box's place for one set of monitors.</summary>
public sealed class BoxSpot
{
    public string? Monitor { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 320;
    public double Height { get; set; } = 240;

    public void Normalize()
    {
        X = double.IsFinite(X) ? Math.Clamp(X, 0, 0.98) : 0.05;
        Y = double.IsFinite(Y) ? Math.Clamp(Y, 0, 0.98) : 0.08;
        Width = double.IsFinite(Width) ? Math.Clamp(Width, BoxSettings.MinWidth, BoxSettings.MaxSide) : 320;
        Height = double.IsFinite(Height) ? Math.Clamp(Height, BoxSettings.MinHeight, BoxSettings.MaxSide) : 240;
    }
}

/// <summary>Boxes remember where they were for each monitor setup and go back there when it returns.</summary>
public static class BoxLayouts
{
    /// <summary>The same for the same monitors (name and size), whatever their order.</summary>
    public static string Key(IEnumerable<(string Device, int Width, int Height)> monitors) =>
        string.Join("|", monitors.Select(m => $"{m.Device}:{m.Width}x{m.Height}").OrderBy(s => s, StringComparer.OrdinalIgnoreCase));

    public static void Remember(BoxSettings box, string key) =>
        box.Spots[key] = new BoxSpot { Monitor = box.Monitor, X = box.X, Y = box.Y, Width = box.Width, Height = box.Height };

    /// <summary>
    /// Puts the box where it was for this setup. Without a remembered place, a box whose monitor is gone
    /// moves to the primary one (keeping its relative spot). True when something changed.
    /// </summary>
    public static bool Restore(BoxSettings box, string key, ICollection<string> devices)
    {
        if (box.Spots.TryGetValue(key, out var spot) && (spot.Monitor is null || devices.Contains(spot.Monitor)))
        {
            var changed = box.Monitor != spot.Monitor || box.X != spot.X || box.Y != spot.Y || box.Width != spot.Width || box.Height != spot.Height;
            (box.Monitor, box.X, box.Y, box.Width, box.Height) = (spot.Monitor, spot.X, spot.Y, spot.Width, spot.Height);
            return changed;
        }
        if (box.Monitor is not null && !devices.Contains(box.Monitor))
        {
            box.Monitor = null;
            return true;
        }
        return false;
    }
}

/// <summary>Where a dragged box lands: within <paramref name="reach"/> of another box's edge or the screen's, it sticks to it.</summary>
public static class BoxSnap
{
    public readonly record struct Rect(double Left, double Top, double Width, double Height)
    {
        public double Right => Left + Width;
        public double Bottom => Top + Height;
    }

    public static (double Left, double Top) Snap(Rect moving, IEnumerable<Rect> others, Rect screen, double reach, double gap)
    {
        var bestX = (Dist: reach + 1, Left: moving.Left);
        var bestY = (Dist: reach + 1, Top: moving.Top);
        void TryX(double left)
        {
            var d = Math.Abs(left - moving.Left);
            if (d <= reach && d < bestX.Dist) bestX = (d, left);
        }
        void TryY(double top)
        {
            var d = Math.Abs(top - moving.Top);
            if (d <= reach && d < bestY.Dist) bestY = (d, top);
        }
        TryX(screen.Left + gap);
        TryX(screen.Right - gap - moving.Width);
        TryY(screen.Top + gap);
        TryY(screen.Bottom - gap - moving.Height);
        foreach (var o in others)
        {
            var nearV = moving.Bottom >= o.Top - reach && moving.Top <= o.Bottom + reach;
            var nearH = moving.Right >= o.Left - reach && moving.Left <= o.Right + reach;
            if (nearV)
            {
                TryX(o.Right + gap);
                TryX(o.Left - gap - moving.Width);
                TryX(o.Left);
                TryX(o.Right - moving.Width);
            }
            if (nearH)
            {
                TryY(o.Bottom + gap);
                TryY(o.Top - gap - moving.Height);
                TryY(o.Top);
                TryY(o.Bottom - moving.Height);
            }
        }
        return (bestX.Left, bestY.Top);
    }
}
