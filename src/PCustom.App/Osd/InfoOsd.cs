using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCustom.App.Osd;

/// <summary>
/// Something that happened (charger, network, a device): an icon, a line and an optional second
/// line, with a level bar when there is a percentage.
/// </summary>
internal sealed class InfoOsd : OsdWindow
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private const double BarWidth = 200;
    private static readonly Brush Track = Frozen(0x33, 0xFF, 0xFF, 0xFF);

    private readonly TextBlock _glyph = new()
    {
        FontFamily = Icons, FontSize = 20, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
    };
    private readonly TextBlock _title = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _detail = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _level = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _track;
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 6, 0, 0) };

    private static readonly TimeSpan DefaultLife = TimeSpan.FromSeconds(3);

    public InfoOsd() : base(DefaultLife)
    {
        _title.Foreground = (Brush)Application.Current.FindResource("TextPrimary");
        _detail.Foreground = (Brush)Application.Current.FindResource("TextSubtle");
        _track = new Border
        {
            Height = 4, Width = BarWidth, CornerRadius = new CornerRadius(2), Background = Track, Margin = new Thickness(0, 7, 0, 1),
            Child = _level,
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260 };
        text.Children.Add(_title);
        text.Children.Add(_detail);
        text.Children.Add(_track);
        text.Children.Add(_actions);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_glyph);
        row.Children.Add(text);
        Content = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 10, 18, 10), Margin = new Thickness(12), MinWidth = 200,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45 },
            Child = row,
        };
        System.Windows.Documents.TextElement.SetForeground(this, (Brush)Application.Current.FindResource("TextPrimary"));
    }

    /// <summary>Shows it; <paramref name="percent"/> draws the level bar, <paramref name="warn"/> paints it amber.</summary>
    public void Present(string glyph, string title, string? detail = null, int? percent = null, bool warn = false,
        TimeSpan? life = null, params (string Label, Action Run)[] actions)
    {
        Life = life ?? DefaultLife;
        _actions.Children.Clear();
        foreach (var (label, run) in actions)
        {
            var b = new Button { Style = (Style)Application.Current.FindResource("LinkButton"), Content = label, Margin = new Thickness(0, 0, 10, 0) };
            b.Click += (_, _) => run();
            _actions.Children.Add(b);
        }
        _actions.Visibility = actions.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _glyph.Text = glyph;
        _title.Text = title;
        _detail.Text = detail ?? "";
        _detail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        if (percent is { } p)
        {
            _track.Visibility = Visibility.Visible;
            _level.Background = warn ? Amber : (Brush)Application.Current.FindResource("Accent");
            _level.Width = Math.Max(4, Math.Clamp(p, 0, 100) / 100.0 * BarWidth);
        }
        else
        {
            _track.Visibility = Visibility.Collapsed;
        }
        Pop();
    }

    private static readonly Brush Amber = Frozen(0xFF, 0xFF, 0xB9, 0x00);
}
