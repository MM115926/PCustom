using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Search;
using PCustom.Core.Settings;

namespace PCustom.App.Search;

/// <summary>
/// Keeps the currency rates current: once a day (checked shortly after start and every few hours, since
/// PCustom stays open for days) it fetches the ECB reference rates and stores them in the settings.
/// Without a connection nothing changes: the last rates, or the ones kept in the program, go on working.
/// </summary>
internal sealed class RateUpdater
{
    private const string Source = "https://api.frankfurter.dev/v1/latest?from=EUR";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(6) };
    private bool _busy;

    public RateUpdater(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        _timer.Tick += (_, _) => Check();
    }

    public void Start()
    {
        if (_timer.IsEnabled) return;
        _timer.Start();
        // Not in the way of the start-up.
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        first.Tick += (_, _) =>
        {
            first.Stop();
            Check();
        };
        first.Start();
    }

    public void Stop() => _timer.Stop();

    private async void Check()
    {
        if (_busy || !_settings.Search.RatesDue(DateTime.Now) || DebugFlags.Consume("rates-offline")) return;
        _busy = true;
        try
        {
            var reply = await Http.GetStringAsync(Source);
            if (Converter.ParseRates(reply) is not { } fetched)
            {
                Log.Info("rates: unexpected reply, kept the current ones");
                return;
            }
            var search = _settings.Search;
            // A currency the service stops listing keeps its last known rate.
            var rates = new Dictionary<string, double>(search.CurrentRates.ToDictionary(p => p.Key, p => p.Value), StringComparer.OrdinalIgnoreCase);
            foreach (var p in fetched.Rates) rates[p.Key] = p.Value;
            var changed = search.RatesDate != fetched.Date || !Same(search.CurrentRates, rates);
            search.Rates = rates;
            search.RatesDate = fetched.Date;
            search.RatesChecked = DateTime.Now;
            _store.Save(_settings);
            Log.Info(changed ? $"rates: updated ({fetched.Date}, {rates.Count} currencies)" : "rates: already current");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            Log.Info($"rates: not updated ({ex.GetType().Name}), kept the current ones");
        }
        finally
        {
            _busy = false;
        }
    }

    private static bool Same(IReadOnlyDictionary<string, double> a, IReadOnlyDictionary<string, double> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && Math.Abs(v - p.Value) < 1e-9);
}
