namespace PCustom.Core.Desk;

/// <summary>A sticky note on the desktop.</summary>
public sealed class NoteSettings
{
    public const double MinSide = 120;
    public const double MaxSide = 1200;

    /// <summary>Note colours (#RRGGBB): yellow, green, blue, pink, purple, grey.</summary>
    public static readonly string[] Colors = { "#5C4A12", "#1F4A2C", "#1C3A5C", "#5C1F3A", "#3A2A5C", "#2A2A30" };

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Text { get; set; } = "";

    public string? Monitor { get; set; }

    /// <summary>Top-left corner as fractions of the monitor's work area.</summary>
    public double X { get; set; } = 0.4;

    public double Y { get; set; } = 0.3;

    public double Width { get; set; } = 240;

    public double Height { get; set; } = 200;

    public int Color { get; set; }

    public double FontSize { get; set; } = 13;

    public void Normalize()
    {
        Text ??= "";
        X = double.IsFinite(X) ? Math.Clamp(X, 0, 0.98) : 0.4;
        Y = double.IsFinite(Y) ? Math.Clamp(Y, 0, 0.98) : 0.3;
        Width = double.IsFinite(Width) ? Math.Clamp(Width, MinSide, MaxSide) : 240;
        Height = double.IsFinite(Height) ? Math.Clamp(Height, MinSide, MaxSide) : 200;
        Color = Math.Clamp(Color, 0, Colors.Length - 1);
        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, 9, 40) : 13;
    }
}
