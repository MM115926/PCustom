using System.Globalization;
using System.Text.Json;

namespace PCustom.Core.Launcher;

public sealed record CryptoCoin(string Id, string Symbol, string Name);

public sealed record CryptoQuote(CryptoCoin Coin, decimal Price, double? Change24h);

/// <summary>Prices from CoinGecko's public simple-price endpoint, in euros.</summary>
public static class CryptoPrices
{
    public static readonly IReadOnlyList<CryptoCoin> Coins = new[]
    {
        new CryptoCoin("bitcoin", "BTC", "Bitcoin"),
        new CryptoCoin("ethereum", "ETH", "Ethereum"),
        new CryptoCoin("solana", "SOL", "Solana"),
    };

    public static string Url =>
        "https://api.coingecko.com/api/v3/simple/price?ids=" + string.Join(",", Coins.Select(c => c.Id)) +
        "&vs_currencies=eur&include_24hr_change=true";

    /// <summary>The quotes in <see cref="Coins"/> order; a coin missing from the answer is left out.</summary>
    public static List<CryptoQuote> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var quotes = new List<CryptoQuote>();
        foreach (var coin in Coins)
        {
            if (!doc.RootElement.TryGetProperty(coin.Id, out var e) || e.ValueKind != JsonValueKind.Object) continue;
            if (!e.TryGetProperty("eur", out var price) || price.ValueKind != JsonValueKind.Number
                || !price.TryGetDecimal(out var eur)) continue;
            double? change = e.TryGetProperty("eur_24h_change", out var c) && c.ValueKind == JsonValueKind.Number
                ? c.GetDouble()
                : null;
            quotes.Add(new CryptoQuote(coin, eur, change));
        }
        return quotes;
    }

    /// <summary>"69.397 €" above 1.000 €, "83,49 €" below, "0,1234 €" under one euro.</summary>
    public static string FormatPrice(decimal eur, CultureInfo culture) =>
        (eur >= 1000 ? eur.ToString("N0", culture) : eur >= 1 ? eur.ToString("N2", culture) : eur.ToString("0.0000", culture)) + " €";

    /// <summary>"+1,34 %" or "−0,40 %" (a true minus sign).</summary>
    public static string FormatChange(double change, CultureInfo culture) =>
        (change >= 0 ? "+" : "−") + Math.Abs(change).ToString("0.00", culture) + " %";
}
