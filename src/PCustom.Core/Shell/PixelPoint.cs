namespace PCustom.Core.Shell;

/// <summary>Physical-pixel point in virtual-screen coordinates (same space as <see cref="PixelRect"/>).</summary>
public readonly record struct PixelPoint(int X, int Y);
