namespace PCustom.Core.Settings;

/// <summary>
/// The floating info panel (internet speed, ping, weather): placed like the clock, fading when the
/// pointer comes near unless Ctrl is held.
/// </summary>
public sealed class InfoSettings : IFloatingSpot
{
    public const double MinScale = 0.6;
    public const double MaxScale = 2.5;
    public const double MinOpacity = 0.15;

    public bool Enabled { get; set; } = true;

    public string? Monitor { get; set; }

    public double X { get; set; } = 0.92;

    public double Y { get; set; } = 0.05;

    /// <summary>Size, 1 = normal; the wheel (with Ctrl) changes it.</summary>
    public double Scale { get; set; } = 1;

    /// <summary>The card's opacity; Shift + wheel (with Ctrl) changes it.</summary>
    public double Opacity { get; set; } = 0.5;

    /// <summary>Download and upload speed and the ping.</summary>
    public bool NetStats { get; set; } = true;

    /// <summary>The weather where the PC is.</summary>
    public bool Weather { get; set; } = true;

    /// <summary>Repairs hand-edited or corrupt values in place.</summary>
    public void Normalize()
    {
        X = double.IsFinite(X) ? Math.Clamp(X, 0, 1) : 0.92;
        Y = double.IsFinite(Y) ? Math.Clamp(Y, 0, 1) : 0.05;
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, MinScale, MaxScale) : 1;
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, MinOpacity, 1) : 0.5;
    }
}
