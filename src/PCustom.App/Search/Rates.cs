using System.Net.Http;
using System.Text.Json;
using PCustom.App.Diagnostics;

namespace PCustom.App.Search;

/// <summary>Exchange rates per euro (the European Central Bank's, via frankfurter.dev), fetched on first use and kept for hours.</summary>
internal static class Rates
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    private static readonly TimeSpan Life = TimeSpan.FromHours(6);
    private static Dictionary<string, double>? _rates;
    private static DateTime _at;
    private static Task<Dictionary<string, double>?>? _loading;

    public static string Date { get; private set; } = "";

    public static IReadOnlyDictionary<string, double>? Cached => _rates is not null && DateTime.Now - _at < Life ? _rates : null;

    public static Task<Dictionary<string, double>?> Load() => _loading ??= Fetch();

    private static async Task<Dictionary<string, double>?> Fetch()
    {
        try
        {
            using var response = await Http.GetAsync("https://api.frankfurter.dev/v1/latest?from=EUR");
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in doc.RootElement.GetProperty("rates").EnumerateObject())
                if (p.Value.TryGetDouble(out var r) && r > 0) rates[p.Name] = r;
            Date = doc.RootElement.TryGetProperty("date", out var d) ? d.GetString() ?? "" : "";
            _rates = rates;
            _at = DateTime.Now;
            return rates;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Log.Error("search: rates", ex);
            return null;
        }
        finally
        {
            _loading = null;
        }
    }
}
