using System.Globalization;
using System.Text.RegularExpressions;

namespace PCustom.Core.Search;

/// <summary>"10 km a mi", "72 f en c", "5 gb to mb", "20 usd a eur" typed in the search box.</summary>
public sealed record ConversionQuery(double Value, string From, string To);

public static partial class Converter
{
    private enum Dimension { Length, Mass, Volume, Speed, Data, Time, Area, Temperature }

    private sealed record Unit(Dimension Dimension, double Factor, string Symbol);

    private static readonly Dictionary<string, Unit> Units = Build();

    /// <summary>Currencies the rates service knows (ECB reference rates).</summary>
    public static readonly HashSet<string> Currencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "EUR", "USD", "GBP", "JPY", "CHF", "CAD", "AUD", "CNY", "SEK", "NOK", "DKK", "PLN", "CZK", "HUF", "RON", "BGN",
        "TRY", "MXN", "BRL", "INR", "KRW", "HKD", "SGD", "NZD", "ZAR", "ILS", "THB", "IDR", "MYR", "PHP", "ISK",
    };

    private static readonly Dictionary<string, string> CurrencyWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["euro"] = "EUR", ["euros"] = "EUR", ["€"] = "EUR", ["dolar"] = "USD", ["dolares"] = "USD", ["dólar"] = "USD", ["dólares"] = "USD",
        ["$"] = "USD", ["libra esterlina"] = "GBP", ["£"] = "GBP", ["yen"] = "JPY", ["yenes"] = "JPY",
    };

    [GeneratedRegex(@"^\s*(-?[\d.,]+)\s*(.+?)\s+(?:a|en|to|in|->|=)\s+(.+?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    public static ConversionQuery? Parse(string text)
    {
        var m = Pattern().Match(text);
        if (!m.Success || ParseNumber(m.Groups[1].Value) is not { } value) return null;
        var from = m.Groups[2].Value.Trim();
        var to = m.Groups[3].Value.Trim();
        return from.Length == 0 || to.Length == 0 ? null : new ConversionQuery(value, from, to);
    }

    /// <summary>The currency code a word means ("usd", "euros", "€"), or null.</summary>
    public static string? Currency(string word)
    {
        var w = word.Trim();
        if (CurrencyWords.TryGetValue(w, out var code)) return code;
        return w.Length == 3 && Currencies.Contains(w) ? w.ToUpperInvariant() : null;
    }

    /// <summary>A unit conversion ("10 km = 6,214 mi"), or null when these are not two units of the same kind.</summary>
    public static string? ConvertUnits(ConversionQuery q)
    {
        if (Find(q.From) is not { } from || Find(q.To) is not { } to || from.Dimension != to.Dimension) return null;
        var result = from.Dimension == Dimension.Temperature ? Temperature(q.Value, from.Symbol, to.Symbol) : q.Value * from.Factor / to.Factor;
        return double.IsFinite(result) ? $"{Format(q.Value)} {from.Symbol} = {Format(result)} {to.Symbol}" : null;
    }

    /// <summary>A currency conversion with rates per euro ("EUR" = 1), or null when a rate is missing.</summary>
    public static string? Money(ConversionQuery q, IReadOnlyDictionary<string, double> perEuro)
    {
        if (Currency(q.From) is not { } from || Currency(q.To) is not { } to) return null;
        double Rate(string c) => c == "EUR" ? 1 : perEuro.TryGetValue(c, out var r) ? r : double.NaN;
        var result = q.Value / Rate(from) * Rate(to);
        return double.IsFinite(result) ? $"{Format(q.Value)} {from} = {Format(Math.Round(result, 2))} {to}" : null;
    }

    /// <summary>When <see cref="PerEuro"/> was written down (the ECB reference rates of that day).</summary>
    public const string RatesDate = "6/11/2026";

    /// <summary>Units of each currency per euro, kept in the program: no connection needed, but they age.</summary>
    public static readonly IReadOnlyDictionary<string, double> PerEuro = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = 1.1165, ["GBP"] = 0.83415, ["JPY"] = 176.77, ["CHF"] = 0.9143, ["CAD"] = 1.5705, ["AUD"] = 1.625,
        ["CNY"] = 7.4485, ["SEK"] = 11.026, ["NOK"] = 10.526, ["DKK"] = 7.4752, ["PLN"] = 4.3925, ["CZK"] = 24.35,
        ["HUF"] = 363.9, ["RON"] = 5.3403, ["BGN"] = 1.95583, ["TRY"] = 55.9957, ["MXN"] = 20.8828, ["BRL"] = 6.1449,
        ["INR"] = 104.8645, ["KRW"] = 1517.02, ["HKD"] = 8.7505, ["SGD"] = 1.4309, ["NZD"] = 2.0141, ["ZAR"] = 18.4649,
        ["ILS"] = 3.5717, ["THB"] = 37.459, ["IDR"] = 20208.93, ["MYR"] = 4.5319, ["PHP"] = 70.358, ["ISK"] = 136.8,
    };

    /// <summary>
    /// The rates in a reply of the rates service ({"date": "...", "rates": {"USD": 1.1, ...}}), or null when it
    /// does not look right (missing, not positive, or too few currencies to be a real answer).
    /// </summary>
    public static (Dictionary<string, double> Rates, string Date)? ParseRates(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("rates", out var list) || list.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in list.EnumerateObject())
                if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Number && p.Value.TryGetDouble(out var r) && r > 0 && double.IsFinite(r))
                    rates[p.Name.ToUpperInvariant()] = r;
            if (rates.Count < 10 || !rates.ContainsKey("USD")) return null;
            var date = doc.RootElement.TryGetProperty("date", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.String ? d.GetString() ?? "" : "";
            return (rates, date);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public static bool IsMoney(ConversionQuery q) => Currency(q.From) is not null && Currency(q.To) is not null;

    private static string Format(double v) =>
        Math.Abs(v) >= 1e12 || (Math.Abs(v) < 1e-4 && v != 0) ? v.ToString("G6", CultureInfo.GetCultureInfo("es-ES"))
            : Math.Round(v, 4).ToString("#,0.####", CultureInfo.GetCultureInfo("es-ES"));

    private static double? ParseNumber(string s)
    {
        // "1.234,5" and "1234,5" (Spanish) or "1234.5".
        var t = s.Contains(',') ? s.Replace(".", "").Replace(',', '.') : s;
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
    }

    private static Unit? Find(string word)
    {
        var w = SearchRanking.Fold(word.Trim()).Replace("º", "°");
        if (Units.TryGetValue(w, out var u)) return u;
        if (w.EndsWith("es") && Units.TryGetValue(w[..^2], out u)) return u;
        if (w.EndsWith('s') && Units.TryGetValue(w[..^1], out u)) return u;
        return null;
    }

    private static double Temperature(double v, string from, string to)
    {
        var c = from switch { "°F" => (v - 32) * 5 / 9, "K" => v - 273.15, _ => v };
        return to switch { "°F" => c * 9 / 5 + 32, "K" => c + 273.15, _ => c };
    }

    private static Dictionary<string, Unit> Build()
    {
        var d = new Dictionary<string, Unit>(StringComparer.Ordinal);
        void Add(Dimension dim, double factor, string symbol, params string[] names)
        {
            var unit = new Unit(dim, factor, symbol);
            foreach (var n in names) d[n] = unit;
        }
        Add(Dimension.Length, 1, "m", "m", "metro", "meter", "metre");
        Add(Dimension.Length, 1000, "km", "km", "kilometro", "kilometer");
        Add(Dimension.Length, 0.01, "cm", "cm", "centimetro", "centimeter");
        Add(Dimension.Length, 0.001, "mm", "mm", "milimetro", "millimeter");
        Add(Dimension.Length, 1609.344, "mi", "mi", "milla", "mile");
        Add(Dimension.Length, 0.3048, "ft", "ft", "pie", "feet", "foot");
        Add(Dimension.Length, 0.0254, "in", "in", "pulgada", "inch", "\"");
        Add(Dimension.Length, 0.9144, "yd", "yd", "yarda", "yard");
        Add(Dimension.Length, 1852, "nmi", "nmi", "milla nautica");
        Add(Dimension.Mass, 1, "kg", "kg", "kilo", "kilogramo", "kilogram");
        Add(Dimension.Mass, 0.001, "g", "g", "gr", "gramo", "gram");
        Add(Dimension.Mass, 1e-6, "mg", "mg", "miligramo");
        Add(Dimension.Mass, 1000, "t", "t", "tonelada", "ton");
        Add(Dimension.Mass, 0.45359237, "lb", "lb", "lbs", "libra", "pound");
        Add(Dimension.Mass, 0.028349523125, "oz", "oz", "onza", "ounce");
        Add(Dimension.Volume, 1, "l", "l", "litro", "liter", "litre");
        Add(Dimension.Volume, 0.001, "ml", "ml", "mililitro");
        Add(Dimension.Volume, 0.01, "cl", "cl", "centilitro");
        Add(Dimension.Volume, 1000, "m³", "m3", "m³", "metro cubico");
        Add(Dimension.Volume, 3.785411784, "gal", "gal", "galon", "gallon");
        Add(Dimension.Volume, 0.0295735, "fl oz", "fl oz", "floz");
        Add(Dimension.Speed, 1, "km/h", "km/h", "kmh", "kph");
        Add(Dimension.Speed, 1.609344, "mph", "mph");
        Add(Dimension.Speed, 3.6, "m/s", "m/s", "ms");
        Add(Dimension.Speed, 1.852, "kn", "kn", "nudo", "knot");
        Add(Dimension.Data, 1, "B", "b", "byte");
        Add(Dimension.Data, 1024, "KB", "kb", "kilobyte");
        Add(Dimension.Data, 1024d * 1024, "MB", "mb", "megabyte", "mega");
        Add(Dimension.Data, 1024d * 1024 * 1024, "GB", "gb", "gigabyte", "giga");
        Add(Dimension.Data, 1024d * 1024 * 1024 * 1024, "TB", "tb", "terabyte");
        Add(Dimension.Time, 1, "s", "s", "seg", "segundo", "second", "sec");
        Add(Dimension.Time, 60, "min", "min", "minuto", "minute");
        Add(Dimension.Time, 3600, "h", "h", "hora", "hour", "hr");
        Add(Dimension.Time, 86400, "días", "dia", "day", "d");
        Add(Dimension.Time, 604800, "semanas", "semana", "week");
        Add(Dimension.Time, 31557600, "años", "ano", "year");
        Add(Dimension.Area, 1, "m²", "m2", "m²", "metro cuadrado");
        Add(Dimension.Area, 1e6, "km²", "km2", "km²");
        Add(Dimension.Area, 10000, "ha", "ha", "hectarea", "hectare");
        Add(Dimension.Area, 4046.8564224, "acres", "acre");
        Add(Dimension.Area, 0.09290304, "ft²", "ft2", "ft²");
        Add(Dimension.Temperature, 1, "°C", "c", "°c", "celsius", "centigrado", "grado");
        Add(Dimension.Temperature, 1, "°F", "f", "°f", "fahrenheit");
        Add(Dimension.Temperature, 1, "K", "k", "kelvin");
        return d;
    }
}
