namespace PCustom.Core.Settings;

/// <summary>The floating clock: placement and text size.</summary>
public sealed class ClockSettings : IFloatingSpot
{
    public const double MinSize = 14;
    public const double MaxSize = 120;
    public const double DefaultSize = 28;
    public const double MinOpacity = 0.15;

    public bool Enabled { get; set; } = true;

    public string? Monitor { get; set; }

    public double X { get; set; } = 0.5;

    public double Y { get; set; } = 0.05;

    /// <summary>Height of the digits, in DIP.</summary>
    public double Size { get; set; } = DefaultSize;

    /// <summary>Opacity of the whole clock (card and digits) while shown, 0..1.</summary>
    public double Opacity { get; set; } = 1;

    /// <summary>Repairs hand-edited or corrupt values in place.</summary>
    public void Normalize()
    {
        X = double.IsFinite(X) ? Math.Clamp(X, 0, 1) : 0.5;
        Y = double.IsFinite(Y) ? Math.Clamp(Y, 0, 1) : 0.05;
        Size = double.IsFinite(Size) ? Math.Clamp(Size, MinSize, MaxSize) : DefaultSize;
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, MinOpacity, 1) : 1;
    }
}
