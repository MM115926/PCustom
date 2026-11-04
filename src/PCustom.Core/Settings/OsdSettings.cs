namespace PCustom.Core.Settings;

/// <summary>Which bottom-centre indicators and pop-ups show.</summary>
public sealed class OsdSettings
{
    public bool Volume { get; set; } = true;
    public bool Brightness { get; set; } = true;
    public bool LockKeys { get; set; } = true;
    public bool Microphone { get; set; } = true;
    /// <summary>A camera mark while an app uses the webcam.</summary>
    public bool Camera { get; set; } = true;
    /// <summary>A hotkey (the first free of a few) mutes or unmutes the microphone.</summary>
    public bool MicHotkey { get; set; } = true;
    /// <summary>The microphone hotkey picked in the settings ("modifiers:key"); null for the first free default.</summary>
    public string? MicHotkeyKeys { get; set; }
    /// <summary>Charger plugged in or out, low battery, fully charged.</summary>
    public bool Battery { get; set; } = true;
    /// <summary>Bluetooth devices and USB drives connected or disconnected.</summary>
    public bool Devices { get; set; } = true;
    /// <summary>Another network joined, or the connection to the internet lost.</summary>
    public bool Network { get; set; } = true;
    /// <summary>The GPU staying too hot.</summary>
    public bool Heat { get; set; } = true;
    /// <summary>A finished download, with buttons to open it or its folder.</summary>
    public bool Downloads { get; set; } = true;
    /// <summary>The system drive running out of space.</summary>
    public bool DiskSpace { get; set; } = true;
    /// <summary>After 20 minutes at the screen, a reminder to look away for 20 seconds.</summary>
    public bool EyeBreak { get; set; } = true;
    /// <summary>A hotkey keeps the window in front above the others.</summary>
    public bool TopmostHotkey { get; set; } = true;
    /// <summary>The "always in front" hotkey picked in the settings; null for the first free default.</summary>
    public string? TopmostHotkeyKeys { get; set; }
    /// <summary>The new song in the bottom-left corner.</summary>
    public bool SongPopup { get; set; } = true;
    /// <summary>The pop-ups nobody asked for stay away while something runs full screen or is presented.</summary>
    public bool QuietInFullscreen { get; set; } = true;

    /// <summary>Windows' own volume flyout is only hidden while PCustom shows one in its place.</summary>
    public bool ReplacesSystemFlyout => Volume || Brightness;
}
