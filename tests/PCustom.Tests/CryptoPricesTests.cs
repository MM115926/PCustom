using System.Globalization;
using PCustom.Core.Launcher;

namespace PCustom.Tests;

public class CryptoPricesTests
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    [Fact]
    public void Parse_reads_price_and_change_in_coin_order()
    {
        const string json = "{\"solana\":{\"eur\":83.49,\"eur_24h_change\":-2.5},"
                            + "\"bitcoin\":{\"eur\":69397,\"eur_24h_change\":0.396978090066408},"
                            + "\"ethereum\":{\"eur\":2051.54}}";
        var quotes = CryptoPrices.Parse(json);
        Assert.Equal(new[] { "BTC", "ETH", "SOL" }, quotes.Select(q => q.Coin.Symbol));
        Assert.Equal(69397m, quotes[0].Price);
        Assert.Null(quotes[1].Change24h);
        Assert.Equal(-2.5, quotes[2].Change24h);
    }

    [Fact]
    public void Parse_skips_coins_missing_or_malformed()
    {
        var quotes = CryptoPrices.Parse("{\"bitcoin\":{\"usd\":1},\"solana\":{\"eur\":\"x\"},\"ethereum\":{\"eur\":2000}}");
        Assert.Equal(new[] { "ETH" }, quotes.Select(q => q.Coin.Symbol));
    }

    [Fact]
    public void Formats_read_the_spanish_way()
    {
        Assert.Equal("69.397 €", CryptoPrices.FormatPrice(69397m, Es));
        Assert.Equal("83,49 €", CryptoPrices.FormatPrice(83.49m, Es));
        Assert.Equal("0,1234 €", CryptoPrices.FormatPrice(0.12341m, Es));
        Assert.Equal("+1,34 %", CryptoPrices.FormatChange(1.3449, Es));
        Assert.Equal("−0,40 %", CryptoPrices.FormatChange(-0.396, Es));
    }
}
