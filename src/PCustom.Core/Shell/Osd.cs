namespace PCustom.Core.Shell;

/// <summary>The lock keys whose state is easy to change by accident.</summary>
public static class LockKeys
{
    public const int CapsLock = 0x14;
    public const int NumLock = 0x90;
    public const int ScrollLock = 0x91;

    public static readonly IReadOnlyList<int> All = new[] { CapsLock, NumLock, ScrollLock };

    public static string? Name(int vk) => vk switch
    {
        CapsLock => "Bloq Mayús",
        NumLock => "Bloq Num",
        ScrollLock => "Bloq Despl",
        _ => null,
    };
}

/// <summary>One app in the volume mixer: every audio session of the same program moves together.</summary>
public sealed record AppVolumeKey(string Key, string Name);

public static class AppVolumes
{
    public const string SystemKey = "system";
    public const string SystemName = "Sonidos del sistema";

    /// <summary>
    /// Names a session's app: the name the session gives itself, unless it is a resource reference
    /// ("@%SystemRoot%\..."), else the program's description, else its file name.
    /// </summary>
    public static AppVolumeKey Identify(bool systemSounds, string? displayName, string? exePath, string? description)
    {
        if (systemSounds) return new(SystemKey, SystemName);
        var key = string.IsNullOrWhiteSpace(exePath) ? displayName ?? "" : exePath;
        if (!string.IsNullOrWhiteSpace(displayName) && !displayName.StartsWith('@')) return new(key, displayName.Trim());
        if (!string.IsNullOrWhiteSpace(description)) return new(key, description.Trim());
        var file = Path.GetFileNameWithoutExtension(exePath ?? "");
        return new(key, string.IsNullOrWhiteSpace(file) ? "Aplicación" : file);
    }

    /// <summary>Percent shown next to a slider (the endpoint speaks in 0..1).</summary>
    public static int Percent(float scalar) => (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100);

    /// <summary>A wheel notch moves the volume two points, as the Windows flyout does.</summary>
    public static float Step(float scalar, int wheelDelta) =>
        Math.Clamp((float)Math.Round(scalar * 100 + Math.Sign(wheelDelta) * 2) / 100f, 0f, 1f);
}
