using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Launcher;

namespace PCustom.App.Launcher;

/// <summary>
/// Live prices while the crypto card is on screen: a snapshot first, then Binance's ticker stream.
/// Nothing runs while the card is hidden; a dropped stream reconnects after a short pause.
/// </summary>
internal sealed class CryptoReader
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(3);

    private readonly Dispatcher _dispatcher;
    private CancellationTokenSource? _run;

    public CryptoReader(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public List<CryptoQuote> Quotes { get; private set; } = new();
    public DateTimeOffset? UpdatedAt { get; private set; }
    public bool Live { get; private set; }
    public bool Failed { get; private set; }

    /// <summary>Raised on the UI thread whenever a price or the connection state changes.</summary>
    public event Action? Changed;

    public void Start()
    {
        if (_run is not null) return;
        _run = new CancellationTokenSource();
        _ = RunAsync(_run.Token);
    }

    public void Stop()
    {
        _run?.Cancel();
        _run = null;
        Live = false;
    }

    private async Task RunAsync(CancellationToken stop)
    {
        try
        {
            await SnapshotAsync(stop);
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await StreamAsync(stop);
                }
                catch (Exception ex) when (ex is WebSocketException or IOException or InvalidDataException
                                               or System.Text.Json.JsonException && !stop.IsCancellationRequested)
                {
                    Log.Error("launcher: crypto stream", ex);
                }
                Post(() => Live = false);
                await Task.Delay(Retry, stop);
            }
        }
        catch (OperationCanceledException)
        {
            // The card was hidden.
        }
    }

    private async Task SnapshotAsync(CancellationToken stop)
    {
        try
        {
            var quotes = CryptoPrices.ParseSnapshot(await Http.GetStringAsync(CryptoPrices.SnapshotUrl, stop));
            if (quotes.Count == 0) throw new InvalidDataException("no quotes in the answer");
            Post(() =>
            {
                Quotes = quotes;
                UpdatedAt = DateTimeOffset.Now;
                Failed = false;
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException
                                       || ex is TaskCanceledException && !stop.IsCancellationRequested)
        {
            Log.Error("launcher: crypto snapshot", ex);
            Post(() => Failed = true);
        }
    }

    private async Task StreamAsync(CancellationToken stop)
    {
        using var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        await ws.ConnectAsync(new Uri(CryptoPrices.StreamUrl), stop);
        Post(() =>
        {
            Live = true;
            Failed = false;
        });
        var buffer = new byte[16 * 1024];
        var message = new MemoryStream();
        while (ws.State == WebSocketState.Open && !stop.IsCancellationRequested)
        {
            var result = await ws.ReceiveAsync(buffer, stop);
            if (result.MessageType == WebSocketMessageType.Close) break;
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;
            var json = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            message.SetLength(0);
            if (CryptoPrices.ParseStream(json) is not { } quote) continue;
            Post(() =>
            {
                Quotes = CryptoPrices.Merge(Quotes, quote);
                UpdatedAt = DateTimeOffset.Now;
            });
        }
    }

    private void Post(Action change) => _dispatcher.BeginInvoke(() =>
    {
        change();
        Changed?.Invoke();
    });
}
