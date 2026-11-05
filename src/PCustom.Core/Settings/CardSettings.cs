using System.Globalization;

namespace PCustom.Core.Settings;

/// <summary>How the desktop cards look (boxes, clock, info panel): material, tint, corners and background picture.</summary>
public sealed class CardSettings
{
    public const double MinOpacity = 0.1;
    public const double MaxCorner = 24;
    public const string DefaultTint = "#1E1E22";

    /// <summary>Frosted glass: what is behind the card shows through blurred.</summary>
    public bool Glass { get; set; }

    /// <summary>Opacity of the boxes' fill (the clock and the info panel keep their own, set with the wheel).</summary>
    public double Opacity { get; set; } = 0.72;

    /// <summary>Corner radius in pixels; 0 is square.</summary>
    public double Corner { get; set; } = 9;

    /// <summary>Fill colour as #RRGGBB.</summary>
    public string Tint { get; set; } = DefaultTint;

    /// <summary>Picture behind every card; a box can have its own instead.</summary>
    public string? Image { get; set; }

    /// <summary>The picture spans the whole screen and each card shows the part under it.</summary>
    public bool Panoramic { get; set; }

    /// <summary>How much the tint covers the picture (0 = picture only, 1 = no picture).</summary>
    public double ImageShade { get; set; } = 0.45;

    public static readonly string[] Tints = { "#1E1E22", "#0F172A", "#1E293B", "#14261C", "#2A1B2E", "#3A1F1F", "#000000" };

    public static readonly double[] Corners = { 0, 4, 9, 14, 20 };

    public void Normalize()
    {
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, MinOpacity, 1) : 0.72;
        Corner = double.IsFinite(Corner) ? Math.Clamp(Corner, 0, MaxCorner) : 9;
        ImageShade = double.IsFinite(ImageShade) ? Math.Clamp(ImageShade, 0, 1) : 0.45;
        if (ParseTint(Tint) is null) Tint = DefaultTint;
        if (string.IsNullOrWhiteSpace(Image)) Image = null;
    }

    /// <summary>(r, g, b) of a #RRGGBB colour, or null when it is not one.</summary>
    public static (byte R, byte G, byte B)? ParseTint(string? hex)
    {
        if (hex is null || hex.Length != 7 || hex[0] != '#') return null;
        if (!int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        return ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    /// <summary>
    /// The part of a picture (as fractions of it) that lies under a card, when the picture covers the
    /// whole screen keeping its proportions (cropping the sides or top and bottom, centred).
    /// </summary>
    public static (double X, double Y, double W, double H) PanoramicCrop(
        double imageW, double imageH, double screenX, double screenY, double screenW, double screenH,
        double cardX, double cardY, double cardW, double cardH)
    {
        if (imageW <= 0 || imageH <= 0 || screenW <= 0 || screenH <= 0) return (0, 0, 1, 1);
        // Size of the picture once scaled to cover the screen.
        var scale = Math.Max(screenW / imageW, screenH / imageH);
        var shownW = imageW * scale;
        var shownH = imageH * scale;
        var offX = (shownW - screenW) / 2;
        var offY = (shownH - screenH) / 2;
        return ((cardX - screenX + offX) / shownW, (cardY - screenY + offY) / shownH, cardW / shownW, cardH / shownH);
    }
}
