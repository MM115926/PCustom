using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCustom.App.Osd;

/// <summary>Something switched on or off (a lock key, the microphone): its name and, under it, a bar lit while on.</summary>
internal sealed class ToggleOsd : OsdWindow
{
    private static readonly Brush Off = Frozen(0x33, 0xFF, 0xFF, 0xFF);

    private readonly TextBlock _name = new()
    {
        FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
    };
    private readonly Border _bar = new()
    {
        Height = 4, Width = 72, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    public ToggleOsd() : base(TimeSpan.FromSeconds(1.5))
    {
        _name.Foreground = (Brush)Application.Current.FindResource("TextPrimary");
        var body = new StackPanel();
        body.Children.Add(_name);
        body.Children.Add(_bar);
        Content = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(12), MinWidth = 140,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45 },
            Child = body,
        };
    }

    public void Present(string name, bool on)
    {
        _name.Text = name;
        _bar.Background = on ? (Brush)Application.Current.FindResource("Accent") : Off;
        Pop();
    }
}
