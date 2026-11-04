using System.Globalization;
using PCustom.Core.Launcher;

namespace PCustom.Tests;

public class CryptoPricesTests
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    [Fact]
    public void Snapshot_reads_string_numbers_in_coin_order()
    {
        const string json = "[{\"symbol\":\"SOLUSDT\",\"lastPrice\":\"83.49000000\",\"priceChangePercent\":\"-2.500\"},"
                            + "{\"symbol\":\"BTCUSDT\",\"lastPrice\":\"77699.51000000\",\"priceChangePercent\":\"0.244\"},"
                            + "{\"symbol\":\"ETHUSDT\",\"lastPrice\":\"2051.54\"}]";
        var quotes = CryptoPrices.ParseSnapshot(json);
        Assert.Equal(new[] { "BTC", "ETH", "SOL" }, quotes.Select(q => q.Coin.Symbol));
        Assert.Equal(77699.51m, quotes[0].Price);
        Assert.Equal(0.244, quotes[0].Change24h!.Value, 6);
        Assert.Null(quotes[1].Change24h);
        Assert.Equal(-2.5, quotes[2].Change24h);
    }

    [Fact]
    public void Snapshot_skips_unknown_or_malformed_entries()
    {
        var quotes = CryptoPrices.ParseSnapshot(
            "[{\"symbol\":\"DOGEUSDT\",\"lastPrice\":\"1\"},{\"symbol\":\"BTCUSDT\",\"lastPrice\":\"x\"},{\"symbol\":\"ETHUSDT\",\"lastPrice\":\"2000\"}]");
        Assert.Equal(new[] { "ETH" }, quotes.Select(q => q.Coin.Symbol));
        Assert.Empty(CryptoPrices.ParseSnapshot("{\"code\":-1121,\"msg\":\"Invalid symbol.\"}"));
    }

    [Fact]
    public void Stream_message_updates_one_coin_in_place()
    {
        var start = CryptoPrices.ParseSnapshot(
            "[{\"symbol\":\"BTCUSDT\",\"lastPrice\":\"70000\",\"priceChangePercent\":\"1\"},{\"symbol\":\"SOLUSDT\",\"lastPrice\":\"80\",\"priceChangePercent\":\"1\"}]");
        var update = CryptoPrices.ParseStream(
            "{\"stream\":\"btcusdt@ticker\",\"data\":{\"e\":\"24hrTicker\",\"s\":\"BTCUSDT\",\"c\":\"70100.5\",\"P\":\"-0.3\"}}");
        Assert.NotNull(update);
        var merged = CryptoPrices.Merge(start, update!);
        Assert.Equal(new[] { "BTC", "SOL" }, merged.Select(q => q.Coin.Symbol));
        Assert.Equal(70100.5m, merged[0].Price);
        Assert.Equal(-0.3, merged[0].Change24h!.Value, 6);
        Assert.Null(CryptoPrices.ParseStream("{\"result\":null,\"id\":1}"));
    }

    [Fact]
    public void Formats_read_the_spanish_way_in_dollars()
    {
        Assert.Equal("77.699,51 $", CryptoPrices.FormatPrice(77699.51m, Es));
        Assert.Equal("83,49 $", CryptoPrices.FormatPrice(83.49m, Es));
        Assert.Equal("0,1234 $", CryptoPrices.FormatPrice(0.12341m, Es));
        Assert.Equal("+1,34 %", CryptoPrices.FormatChange(1.3449, Es));
        Assert.Equal("−0,40 %", CryptoPrices.FormatChange(-0.396, Es));
        Assert.Contains("stream.binance.com", CryptoPrices.StreamUrl);
        Assert.Contains("btcusdt@ticker", CryptoPrices.StreamUrl);
    }
}
