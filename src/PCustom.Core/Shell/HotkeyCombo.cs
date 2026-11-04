using System.Globalization;

namespace PCustom.Core.Shell;

/// <summary>
/// A global hotkey: RegisterHotKey's modifier flags and a virtual key. Kept in the settings as text
/// ("Win+Alt+A" style is for display only; the stored form is "modifiers:key").
/// </summary>
public readonly record struct HotkeyCombo(uint Modifiers, uint Key)
{
    public const uint Alt = 0x0001;
    public const uint Control = 0x0002;
    public const uint Shift = 0x0004;
    public const uint Win = 0x0008;

    /// <summary>"8:65" for Win + A.</summary>
    public string Store() => string.Create(CultureInfo.InvariantCulture, $"{Modifiers}:{Key}");

    public static HotkeyCombo? Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        var parts = stored.Split(':');
        if (parts.Length != 2
            || !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var mods)
            || !uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var key))
            return null;
        var combo = new HotkeyCombo(mods & (Alt | Control | Shift | Win), key);
        return combo.IsUsable ? combo : null;
    }

    /// <summary>
    /// Something worth registering: a real key (not a modifier alone) with at least one modifier, or
    /// a function key on its own. A lone letter would fire while typing.
    /// </summary>
    public bool IsUsable => Key is > 0 and < 0xFF && !IsModifierKey(Key)
                            && (Modifiers != 0 || Key is >= 0x70 and <= 0x87);

    /// <summary>Shift, Ctrl, Alt (either side) and the Windows keys.</summary>
    public static bool IsModifierKey(uint vk) => vk is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C;

    /// <summary>The modifier flag a modifier key sets, 0 for any other key.</summary>
    public static uint FlagOf(uint vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => Shift,
        0x11 or 0xA2 or 0xA3 => Control,
        0x12 or 0xA4 or 0xA5 => Alt,
        0x5B or 0x5C => Win,
        _ => 0,
    };

    /// <summary>"Win + Ctrl + T", in Windows' own order; keys without a name here use <paramref name="keyName"/>.</summary>
    public string Describe(Func<uint, string?>? keyName = null)
    {
        var parts = new List<string>();
        if ((Modifiers & Win) != 0) parts.Add("Win");
        if ((Modifiers & Control) != 0) parts.Add("Ctrl");
        if ((Modifiers & Alt) != 0) parts.Add("Alt");
        if ((Modifiers & Shift) != 0) parts.Add("Mayús");
        parts.Add(KeyName(Key) ?? keyName?.Invoke(Key) ?? $"Tecla {Key}");
        return string.Join(" + ", parts);
    }

    private static string? KeyName(uint vk) => vk switch
    {
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
        0x20 => "Espacio",
        0x0D => "Intro",
        0x09 => "Tab",
        0x08 => "Retroceso",
        0x2E => "Supr",
        0x2D => "Insert",
        0x24 => "Inicio",
        0x23 => "Fin",
        0x21 => "Re Pág",
        0x22 => "Av Pág",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x13 => "Pausa",
        0x2C => "Impr Pant",
        _ => null,
    };
}
