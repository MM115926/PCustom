namespace PCustom.Core.Search;

/// <summary>The search box opened with a shortcut.</summary>
public sealed class SearchSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>The shortcut as <see cref="PCustom.Core.Shell.HotkeyCombo.Store"/> writes it; null: Ctrl+Alt+Space.</summary>
    public string? HotkeyKeys { get; set; }

    /// <summary>What was searched and opened lately, newest first.</summary>
    public List<string> History { get; set; } = new();

    public const int HistorySize = 12;

    /// <summary>Puts a search on top of the history (once, trimmed, at most <see cref="HistorySize"/>).</summary>
    public void Remember(string query)
    {
        var q = query.Trim();
        if (q.Length < 2) return;
        History ??= new List<string>();
        History.RemoveAll(h => string.Equals(h, q, StringComparison.OrdinalIgnoreCase));
        History.Insert(0, q);
        if (History.Count > HistorySize) History.RemoveRange(HistorySize, History.Count - HistorySize);
    }

    public static readonly PCustom.Core.Shell.HotkeyCombo Default = new(PCustom.Core.Shell.HotkeyCombo.Control | PCustom.Core.Shell.HotkeyCombo.Alt, 0x20);
}
