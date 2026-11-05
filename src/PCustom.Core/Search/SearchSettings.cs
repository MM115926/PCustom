namespace PCustom.Core.Search;

/// <summary>The search box opened with a shortcut.</summary>
public sealed class SearchSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>The shortcut as <see cref="PCustom.Core.Shell.HotkeyCombo.Store"/> writes it; null: Ctrl+Alt+Space.</summary>
    public string? HotkeyKeys { get; set; }

    public static readonly PCustom.Core.Shell.HotkeyCombo Default = new(PCustom.Core.Shell.HotkeyCombo.Control | PCustom.Core.Shell.HotkeyCombo.Alt, 0x20);
}
