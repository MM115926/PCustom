using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCustom.App.Dock;
using PCustom.Core.Shell;

namespace PCustom.App.Info;

/// <summary>The cards shown over the info panel: the next hours, and the last minute of pings.</summary>
internal static class InfoDetails
{
    private static readonly Brush PingGood = MakeBrush(0x3F, 0xD0, 0x7A);
    private static readonly Brush PingFair = MakeBrush(0xFF, 0xB9, 0x00);
    private static readonly Brush PingBad = MakeBrush(0xE5, 0x48, 0x4D);

    private static Brush Primary => (Brush)Application.Current.FindResource("TextPrimary");
    private static Brush Subtle => (Brush)Application.Current.FindResource("TextSubtle");
    private static Brush Accent => (Brush)Application.Current.FindResource("Accent");

    /// <summary>Green under 60 ms (fine for games), amber under 120 ms, red above or without answer.</summary>
    public static Brush PingBrush(long? ms) => ms is not { } p ? PingBad : p < 60 ? PingGood : p < 120 ? PingFair : PingBad;

    public static UIElement Forecast()
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = WeatherNow.Detail, FontSize = 11.5, Foreground = Subtle, Margin = new Thickness(0, 0, 0, 6) });
        var hours = new StackPanel { Orientation = Orientation.Horizontal };
        var rainBrush = MakeBrush(0x4F, 0xC3, 0xF7);
        foreach (var (at, symbol, temperature, rain) in WeatherNow.Hours)
        {
            var column = new StackPanel { Width = 36 };
            column.Children.Add(Text($"{at:HH}h", 10.5, Subtle));
            var icon = Text(symbol, 14, Primary);
            icon.FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI");
            icon.Margin = new Thickness(0, 2, 0, 2);
            column.Children.Add(icon);
            column.Children.Add(Text($"{Math.Round(temperature):0}°", 12, Primary));
            column.Children.Add(Text(rain is > 0 ? $"{rain} %" : " ", 10, rain >= 30 ? rainBrush : Subtle));
            hours.Children.Add(column);
        }
        body.Children.Add(hours);
        return body;
    }

    public static UIElement Ping()
    {
        const double width = 240, height = 56;
        var samples = NetStats.History.ToList();
        var summary = PingSummary.Of(samples);
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "Ping · último minuto", FontSize = 11.5, Foreground = Subtle, Margin = new Thickness(0, 0, 0, 6) });
        var chart = new Canvas { Width = width, Height = height, Background = MakeBrush(0x2A, 0x2A, 0x30), ClipToBounds = true };
        var top = Math.Max(50, (summary.Worst ?? 0) * 1.2);
        var slots = Math.Max(29, samples.Count - 1);
        var line = new System.Windows.Shapes.Polyline { StrokeThickness = 1.5, Stroke = Accent, StrokeLineJoin = PenLineJoin.Round };
        for (var i = 0; i < samples.Count; i++)
        {
            var x = width * (i + slots - (samples.Count - 1)) / slots;
            if (samples[i] is { } ms)
            {
                line.Points.Add(new Point(x, height - 3 - (height - 6) * Math.Min(1, ms / top)));
                continue;
            }
            // No answer: a red tick at the bottom, and the line breaks there.
            var tick = new System.Windows.Shapes.Rectangle { Width = 3, Height = 8, Fill = PingBad };
            Canvas.SetLeft(tick, x - 1.5);
            Canvas.SetTop(tick, height - 8);
            chart.Children.Add(tick);
            if (line.Points.Count > 0) chart.Children.Add(line);
            line = new System.Windows.Shapes.Polyline { StrokeThickness = 1.5, Stroke = line.Stroke, StrokeLineJoin = PenLineJoin.Round };
        }
        if (line.Points.Count > 0) chart.Children.Add(line);
        body.Children.Add(new Border { CornerRadius = new CornerRadius(4), Child = chart });
        var text = summary.Average is { } avg
            ? $"Media {avg} ms · mejor {summary.Best} · peor {summary.Worst} · pérdida {summary.LossPercent} %"
            : summary.Count == 0 ? "Midiendo…" : "Sin respuesta de internet";
        var line2 = new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };
        line2.Foreground = summary.Average is not { } a || summary.LossPercent >= 10 ? PingBad : a < 60 ? PingGood : a < 120 ? PingFair : PingBad;
        body.Children.Add(line2);
        return body;
    }

    private static TextBlock Text(string text, double size, Brush brush) => new()
    {
        Text = text, FontSize = size, Foreground = brush, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
    };

    private static Brush MakeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
