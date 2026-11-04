namespace PCustom.Core.Settings;

/// <summary>Which bottom-centre indicators and pop-ups show.</summary>
public sealed class OsdSettings
{
    public bool Volume { get; set; } = true;
    public bool Brightness { get; set; } = true;
    public bool LockKeys { get; set; } = true;
    public bool Microphone { get; set; } = true;
    /// <summary>The new song in the bottom-left corner.</summary>
    public bool SongPopup { get; set; } = true;

    /// <summary>Windows' own volume flyout is only hidden while PCustom shows one in its place.</summary>
    public bool ReplacesSystemFlyout => Volume || Brightness;
}
