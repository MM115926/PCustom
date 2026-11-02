namespace PCustom.Core.Shell;

/// <summary>
/// One monitor as the placement math sees it: its Windows device name (e.g. \\.\DISPLAY1), whether it
/// is the primary, its work area in physical pixels, and its DPI scale (DPI / 96).
/// </summary>
public sealed record MonitorArea(string DeviceName, bool IsPrimary, PixelRect WorkArea, double Scale);
