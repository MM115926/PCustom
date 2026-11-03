using System.Globalization;
using System.Text.Json;

namespace PCustom.Core.Launcher;

public sealed record CryptoCoin(string Pair, string Symbol, string Name);

public sealed record CryptoQuote(CryptoCoin Coin, decimal Price, double? Change24h);

/// <summary>
/// Prices in US dollars from Binance's public market data (USDT pairs, a dollar-pegged token):
/// a REST snapshot to start with, then the 24-hour ticker stream, which pushes about once a second.
/// </summary>
public static class CryptoPrices
{
    public static readonly IReadOnlyList<CryptoCoin> Coins = new[]
    {
        new CryptoCoin("BTCUSDT", "BTC", "Bitcoin"),
        new CryptoCoin("ETHUSDT", "ETH", "Ethereum"),
        new CryptoCoin("SOLUSDT", "SOL", "Solana"),
    };

    public static string SnapshotUrl =>
        "https://api.binance.com/api/v3/ticker/24hr?symbols=" +
        Uri.EscapeDataString("[" + string.Join(",", Coins.Select(c => $"\"{c.Pair}\"")) + "]");

    public static string StreamUrl =>
        "wss://stream.binance.com:9443/stream?streams=" +
        string.Join("/", Coins.Select(c => c.Pair.ToLowerInvariant() + "@ticker"));

    /// <summary>The REST answer: an array of tickers ("symbol", "lastPrice", "priceChangePercent").</summary>
    public static List<CryptoQuote> ParseSnapshot(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var quotes = new List<CryptoQuote>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return quotes;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (Quote(e, "symbol", "lastPrice", "priceChangePercent") is { } q) quotes.Add(q);
        }
        return quotes.OrderBy(q => IndexOf(q.Coin)).ToList();
    }

    /// <summary>One stream message: {"stream":…,"data":{"s":pair,"c":last price,"P":24 h change %}}.</summary>
    public static CryptoQuote? ParseStream(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        var data = root.TryGetProperty("data", out var d) ? d : root;
        return data.ValueKind == JsonValueKind.Object ? Quote(data, "s", "c", "P") : null;
    }

    /// <summary>Folds a quote into the list, keeping <see cref="Coins"/> order.</summary>
    public static List<CryptoQuote> Merge(IReadOnlyList<CryptoQuote> quotes, CryptoQuote update) =>
        quotes.Where(q => q.Coin != update.Coin).Append(update).OrderBy(q => IndexOf(q.Coin)).ToList();

    // Binance sends prices and percentages as strings; anything unreadable drops the quote.
    private static CryptoQuote? Quote(JsonElement e, string pairKey, string priceKey, string changeKey)
    {
        if (!e.TryGetProperty(pairKey, out var pair) || pair.ValueKind != JsonValueKind.String) return null;
        var coin = Coins.FirstOrDefault(c => c.Pair == pair.GetString());
        if (coin is null || Number(e, priceKey) is not { } price || price <= 0) return null;
        return new CryptoQuote(coin, price, Number(e, changeKey) is { } change ? (double)change : null);
    }

    private static decimal? Number(JsonElement e, string key)
    {
        if (!e.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var n)) return n;
        return v.ValueKind == JsonValueKind.String
               && decimal.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s)
            ? s
            : null;
    }

    private static int IndexOf(CryptoCoin coin)
    {
        for (var i = 0; i < Coins.Count; i++)
            if (Coins[i] == coin) return i;
        return int.MaxValue;
    }

    /// <summary>"77.699,51 $"; under one dollar four decimals, "0,1234 $".</summary>
    public static string FormatPrice(decimal usd, CultureInfo culture) =>
        (usd >= 1 ? usd.ToString("N2", culture) : usd.ToString("0.0000", culture)) + " $";

    /// <summary>"+1,34 %" or "−0,40 %" (a true minus sign).</summary>
    public static string FormatChange(double change, CultureInfo culture) =>
        (change >= 0 ? "+" : "−") + Math.Abs(change).ToString("0.00", culture) + " %";
}
