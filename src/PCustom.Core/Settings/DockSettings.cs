namespace PCustom.Core.Settings;

public enum PinKind { Shortcut, AppId }

/// <summary>
/// One pinned app. <see cref="Target"/> is a .lnk path for <see cref="PinKind.Shortcut"/> and an
/// AppUserModelID (e.g. <c>Microsoft.WindowsTerminal_8wekyb3d8bbwe!App</c>) for <see cref="PinKind.AppId"/>.
/// </summary>
public sealed record PinnedApp(PinKind Kind, string Target);

public sealed class DockSettings
{
    /// <summary>
    /// Off by default so that missing, corrupt or reset settings always leave the native taskbar
    /// visible; the user turns it on in settings.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>While the dock runs, a Windows-key tap shows the dock instead of opening Start.</summary>
    public bool WinKeyShowsDock { get; set; } = true;



    /// <summary>A preview of the app's windows over its button while the pointer rests on it.</summary>
    public bool Previews { get; set; } = true;

    /// <summary>The mouse wheel over a running app's button changes that app's volume.</summary>
    public bool AppVolumeWheel { get; set; } = true;

    /// <summary>Pinned apps in display order; null until seeded from the Windows taskbar pins.</summary>
    public List<PinnedApp>? Pins { get; set; }
}
