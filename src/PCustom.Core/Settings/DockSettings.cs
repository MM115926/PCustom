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

    /// <summary>Pinned apps in display order; null until seeded from the Windows taskbar pins.</summary>
    public List<PinnedApp>? Pins { get; set; }
}
