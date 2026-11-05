namespace PCustom.Core.Updates;

public sealed class UpdateSettings
{
    /// <summary>Look for a new version now and then and download it in the background.</summary>
    public bool Auto { get; set; } = true;

    /// <summary>When it last looked (UTC).</summary>
    public DateTime? LastCheck { get; set; }
}

/// <summary>Release tags ("v1.2.3") against the installed version.</summary>
public static class ReleaseVersion
{
    public static Version? Parse(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim().TrimStart('v', 'V');
        var dash = t.IndexOfAny(new[] { '-', '+', ' ' });
        if (dash >= 0) t = t[..dash];
        if (!Version.TryParse(t.Contains('.') ? t : t + ".0", out var v)) return null;
        return Normalize(v);
    }

    /// <summary>True when the release is newer than what is installed (missing parts count as 0).</summary>
    public static bool IsNewer(string? tag, Version installed) =>
        Parse(tag) is { } release && release > Normalize(installed);

    private static Version Normalize(Version v) =>
        new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
