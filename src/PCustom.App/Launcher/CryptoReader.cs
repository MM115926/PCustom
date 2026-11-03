using System.IO;
using System.Net.Http;
using PCustom.App.Diagnostics;
using PCustom.Core.Launcher;

namespace PCustom.App.Launcher;

/// <summary>
/// Fetches the prices only when the card is shown, at most once a minute (CoinGecko's free tier
/// limits how often it may be asked); a failed fetch keeps the last prices.
/// </summary>
internal sealed class CryptoReader
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(60);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static CryptoReader() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("PCustom/1.0");

    private Task<bool>? _pending;

    public List<CryptoQuote> Quotes { get; private set; } = new();
    public DateTimeOffset? FetchedAt { get; private set; }
    public bool LastFailed { get; private set; }

    /// <summary>True when the quotes changed.</summary>
    public Task<bool> RefreshAsync()
    {
        if (FetchedAt is { } at && DateTimeOffset.Now - at < MaxAge) return Task.FromResult(false);
        return _pending ??= FetchAsync();
    }

    private async Task<bool> FetchAsync()
    {
        try
        {
            var json = await Http.GetStringAsync(CryptoPrices.Url);
            var quotes = CryptoPrices.Parse(json);
            if (quotes.Count == 0) throw new InvalidDataException("no quotes in the answer");
            Quotes = quotes;
            FetchedAt = DateTimeOffset.Now;
            LastFailed = false;
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException
                                       or System.Text.Json.JsonException)
        {
            Log.Error("launcher: crypto prices", ex);
            LastFailed = true;
            return true;
        }
        finally
        {
            _pending = null;
        }
    }
}
