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

    /// <summary>The latest exchange rates fetched (units per euro); null until the first update works.</summary>
    public Dictionary<string, double>? Rates { get; set; }

    /// <summary>The day those rates are from ("2026-11-06"), as the source gives it.</summary>
    public string? RatesDate { get; set; }

    /// <summary>The last time the rates were fetched successfully.</summary>
    public DateTime RatesChecked { get; set; }

    public static readonly TimeSpan RatesLife = TimeSpan.FromDays(1);

    /// <summary>The ones kept in the program, with the fetched ones over them (a currency the service stops listing keeps working).</summary>
    public IReadOnlyDictionary<string, double> CurrentRates
    {
        get
        {
            if (Rates is not { Count: > 0 }) return Converter.PerEuro;
            var merged = new Dictionary<string, double>(Converter.PerEuro, StringComparer.OrdinalIgnoreCase);
            foreach (var p in Rates)
                if (p.Value > 0 && double.IsFinite(p.Value)) merged[p.Key] = p.Value;
            return merged;
        }
    }

    public string CurrentRatesDate => Rates is { Count: > 0 } && RatesDate is { Length: > 0 } ? RatesDate : Converter.RatesDate;

    /// <summary>A day has gone by since the last update (or the clock went back).</summary>
    public bool RatesDue(DateTime now) => now - RatesChecked >= RatesLife || RatesChecked > now;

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
