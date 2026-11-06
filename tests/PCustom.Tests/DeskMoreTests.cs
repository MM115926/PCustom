using PCustom.Core.Desk;
using PCustom.Core.Search;
using Xunit;

namespace PCustom.Tests;

public class DeskMoreTests
{
    private static readonly DateTime Now = new(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(RuleKind.Extension, "pdf, .DOCX", "Factura.PDF", false, true)]
    [InlineData(RuleKind.Extension, "pdf", "Fotos", true, false)]
    [InlineData(RuleKind.NameContains, "factura", "Factura-Enero.pdf", false, true)]
    [InlineData(RuleKind.NameContains, "camion", "Camión rojo.png", false, true)]
    [InlineData(RuleKind.NameContains, "pdf", "notas.pdf", false, false)]
    public void Rules_match(RuleKind kind, string value, string name, bool folder, bool expected) =>
        Assert.Equal(expected, BoxRules.Matches(new BoxRule { Kind = kind, Value = value, BoxId = "b" }, name, folder, Now, Now));

    [Fact]
    public void Old_files_rule_counts_days()
    {
        var rule = new BoxRule { Kind = RuleKind.OlderThanDays, Value = "30", BoxId = "b" };
        Assert.True(BoxRules.Matches(rule, "a.txt", false, Now.AddDays(-31), Now));
        Assert.False(BoxRules.Matches(rule, "a.txt", false, Now.AddDays(-2), Now));
    }

    [Fact]
    public void First_matching_rule_wins_before_categories()
    {
        var rules = new List<BoxRule>
        {
            new() { Kind = RuleKind.NameContains, Value = "factura", BoxId = "facturas" },
            new() { Kind = RuleKind.Extension, Value = "pdf", BoxId = "pdfs" },
        };
        var moves = DesktopOrganizer.Plan(new[] { (@"C:\D\factura.pdf", false), (@"C:\D\manual.pdf", false), (@"C:\D\foto.png", false) },
            c => c == "Imágenes" ? @"C:\Img" : null, _ => false, false,
            ruleFor: (path, isFolder) => BoxRules.BoxFor(rules, Path.GetFileName(path), isFolder, Now, Now) is { } id ? (@"C:\" + id, "Regla") : null);
        Assert.Equal(@"C:\facturas\factura.pdf", moves.Single(m => m.Source.EndsWith("factura.pdf")).Target);
        Assert.Equal(@"C:\pdfs\manual.pdf", moves.Single(m => m.Source.EndsWith("manual.pdf")).Target);
        Assert.Equal(@"C:\Img\foto.png", moves.Single(m => m.Source.EndsWith("foto.png")).Target);
    }

    [Fact]
    public void Arrange_puts_folders_first_and_sorts()
    {
        var items = new[]
        {
            new BoxEntry("b.txt", false, Now.AddDays(-1), 50), new BoxEntry("Zeta", true, Now, 0),
            new BoxEntry("a.png", false, Now, 10), new BoxEntry("c.doc", false, Now.AddDays(-9), 99),
        };
        Assert.Equal(new[] { "Zeta", "a.png", "b.txt", "c.doc" }, BoxOrder.Arrange(items, e => e, BoxSort.Name, false, BoxFilter.All, Now).Select(e => e.Name));
        Assert.Equal(new[] { "Zeta", "c.doc", "b.txt", "a.png" }, BoxOrder.Arrange(items, e => e, BoxSort.Size, true, BoxFilter.All, Now).Select(e => e.Name));
        Assert.Equal(new[] { "Zeta", "a.png" }, BoxOrder.Arrange(items, e => e, BoxSort.Name, false, BoxFilter.Today, Now).Select(e => e.Name));
        Assert.Equal(3, BoxOrder.Arrange(items, e => e, BoxSort.Date, false, BoxFilter.Week, Now).Count);
    }

    [Fact]
    public void Layouts_come_back_with_their_monitors()
    {
        var two = BoxLayouts.Key(new[] { (@"\\.\DISPLAY2", 2560, 1440), (@"\\.\DISPLAY1", 1920, 1080) });
        var one = BoxLayouts.Key(new[] { (@"\\.\DISPLAY1", 1920, 1080) });
        Assert.Equal(two, BoxLayouts.Key(new[] { (@"\\.\DISPLAY1", 1920, 1080), (@"\\.\DISPLAY2", 2560, 1440) }));
        var box = new BoxSettings { Monitor = @"\\.\DISPLAY2", X = 0.5, Y = 0.5 };
        BoxLayouts.Remember(box, two);
        Assert.True(BoxLayouts.Restore(box, one, new[] { @"\\.\DISPLAY1" }));
        Assert.Null(box.Monitor);
        box.X = 0.1;
        BoxLayouts.Remember(box, one);
        Assert.True(BoxLayouts.Restore(box, two, new[] { @"\\.\DISPLAY1", @"\\.\DISPLAY2" }));
        Assert.Equal(@"\\.\DISPLAY2", box.Monitor);
        Assert.Equal(0.5, box.X);
    }

    [Fact]
    public void Snap_sticks_to_neighbours_and_edges()
    {
        var screen = new BoxSnap.Rect(0, 0, 1920, 1080);
        var other = new BoxSnap.Rect(100, 100, 300, 200);
        var (left, top) = BoxSnap.Snap(new BoxSnap.Rect(407, 104, 200, 150), new[] { other }, screen, 12, 8);
        Assert.Equal(408, left);
        Assert.Equal(100, top);
        var (l2, t2) = BoxSnap.Snap(new BoxSnap.Rect(900, 500, 200, 150), new[] { other }, screen, 12, 8);
        Assert.Equal((900.0, 500.0), (l2, t2));
        var (l3, _) = BoxSnap.Snap(new BoxSnap.Rect(3, 500, 200, 150), Array.Empty<BoxSnap.Rect>(), screen, 12, 8);
        Assert.Equal(8, l3);
    }

    [Theory]
    [InlineData("10 km a mi", "10 km = 6,2137 mi")]
    [InlineData("100 f en c", "100 °F = 37,7778 °C")]
    [InlineData("1 gb to mb", "1 GB = 1.024 MB")]
    [InlineData("2,5 kilos a libras", "2,5 kg = 5,5116 lb")]
    [InlineData("90 minutos en horas", "90 min = 1,5 h")]
    [InlineData("5 in to cm", "5 in = 12,7 cm")]
    public void Converts_units(string text, string expected) => Assert.Equal(expected, Converter.ConvertUnits(Converter.Parse(text)!));

    [Theory]
    [InlineData("10 km a kg")]
    [InlineData("hola a todos")]
    [InlineData("10 usd a eur")]
    public void Not_unit_conversions(string text) => Assert.Null(Converter.Parse(text) is { } q ? Converter.ConvertUnits(q) : null);

    [Fact]
    public void Converts_money_with_rates_per_euro()
    {
        var q = Converter.Parse("20 usd a eur")!;
        Assert.True(Converter.IsMoney(q));
        Assert.Equal("20 USD = 18,52 EUR", Converter.Money(q, new Dictionary<string, double> { ["USD"] = 1.08 }));
        Assert.Equal("10 EUR = 8,5 GBP", Converter.Money(Converter.Parse("10 euros en gbp")!, new Dictionary<string, double> { ["GBP"] = 0.85 }));
        Assert.Null(Converter.Money(Converter.Parse("10 eur a jpy")!, new Dictionary<string, double>()));
        Assert.All(Converter.Currencies.Where(c => c != "EUR"), c => Assert.True(Converter.PerEuro.ContainsKey(c), c));
        Assert.Equal("20 USD = 17,91 EUR", Converter.Money(Converter.Parse("20 usd a eur")!, Converter.PerEuro));
    }

    [Fact]
    public void Fetched_rates_replace_the_built_in_ones_once_valid()
    {
        var s = new SearchSettings();
        Assert.Same(Converter.PerEuro, s.CurrentRates);
        Assert.Equal(Converter.RatesDate, s.CurrentRatesDate);
        Assert.True(s.RatesDue(DateTime.Now));

        var json = "{\"date\":\"2026-12-01\",\"rates\":{" + string.Join(",", Converter.PerEuro.Select(p => $"\"{p.Key}\":{(p.Value * 2).ToString(System.Globalization.CultureInfo.InvariantCulture)}")) + "}}";
        var parsed = Converter.ParseRates(json);
        Assert.NotNull(parsed);
        Assert.Equal("2026-12-01", parsed!.Value.Date);
        Assert.Equal(1.1165 * 2, parsed.Value.Rates["USD"], 6);
        s.Rates = parsed.Value.Rates;
        s.RatesDate = parsed.Value.Date;
        s.RatesChecked = DateTime.Now.AddHours(-2);
        Assert.Equal("2026-12-01", s.CurrentRatesDate);
        s.Rates = new Dictionary<string, double> { ["USD"] = 2 };
        Assert.Equal(2, s.CurrentRates["USD"]);
        Assert.Equal(Converter.PerEuro["BGN"], s.CurrentRates["BGN"]);
        Assert.False(s.RatesDue(DateTime.Now));
        Assert.True(s.RatesDue(DateTime.Now.AddDays(1)));

        Assert.Null(Converter.ParseRates("not json"));
        Assert.Null(Converter.ParseRates("{\"rates\":{\"USD\":1.1}}"));
        Assert.Null(Converter.ParseRates("[1,2]"));
        Assert.Null(Converter.ParseRates("{\"message\":\"not found\"}"));
    }

    [Fact]
    public void History_keeps_the_latest_once()
    {
        var s = new SearchSettings();
        for (var i = 0; i < 20; i++) s.Remember($"busqueda {i}");
        s.Remember("BUSQUEDA 19");
        Assert.Equal(SearchSettings.HistorySize, s.History.Count);
        Assert.Equal("BUSQUEDA 19", s.History[0]);
        Assert.Single(s.History, h => h.Equals("busqueda 19", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Notes_and_rules_are_repaired()
    {
        var desk = new DeskSettings();
        desk.Boxes.Add(new BoxSettings { Id = "a", Folder = @"C:\x" });
        desk.Rules.Add(new BoxRule { Kind = RuleKind.Extension, Value = "pdf", BoxId = "gone" });
        desk.Rules.Add(new BoxRule { Kind = RuleKind.Extension, Value = "pdf", BoxId = "a" });
        desk.Notes.Add(new NoteSettings { Width = 5, Color = 99 });
        desk.Normalize();
        Assert.Single(desk.Rules);
        Assert.Equal(NoteSettings.MinSide, desk.Notes[0].Width);
        Assert.Equal(NoteSettings.Colors.Length - 1, desk.Notes[0].Color);
    }
}
