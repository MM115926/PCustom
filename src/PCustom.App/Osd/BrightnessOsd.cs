using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PCustom.App.Osd;

/// <summary>The built-in screen's brightness, bottom centre, when it changes; its slider and the wheel set it.</summary>
internal sealed class BrightnessOsd : OsdWindow
{
    private readonly BrightnessWatcher _brightness;
    private readonly Slider _slider = new()
    {
        Style = (Style)Application.Current.FindResource("OsdSlider"), SmallChange = 2, LargeChange = 10,
        Margin = new Thickness(8, 0, 8, 0),
    };
    private readonly TextBlock _percent = new()
    {
        Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 13,
    };
    private bool _updating;

    public BrightnessOsd(BrightnessWatcher brightness) : base(TimeSpan.FromSeconds(2.5))
    {
        _brightness = brightness;
        var sun = new TextBlock
        {
            Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16,
            Width = 30, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        _slider.ValueChanged += (_, e) =>
        {
            if (_updating) return;
            _brightness.SetLevel((int)Math.Round(e.NewValue));
            _percent.Text = ((int)Math.Round(e.NewValue)).ToString();
            RestartLife();
        };
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(sun, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(_percent, System.Windows.Controls.Dock.Right);
        row.Children.Add(sun);
        row.Children.Add(_percent);
        row.Children.Add(_slider);
        Content = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            // Same size as the volume card, with room on the right where that one has its arrow.
            Padding = new Thickness(10, 8, 36, 8), Margin = new Thickness(12), Width = 240, MinHeight = 48,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45 },
            Child = row,
        };
        System.Windows.Documents.TextElement.SetForeground(this, (Brush)Application.Current.FindResource("TextPrimary"));
        PreviewMouseWheel += (_, e) =>
        {
            _brightness.SetLevel(_brightness.Level + Math.Sign(e.Delta) * 2);
            Show(_brightness.Level);
            RestartLife();
            e.Handled = true;
        };
    }

    protected override bool KeepOpen => IsMouseOver || Mouse.Captured is Thumb;

    public void Changed(int level, bool external)
    {
        if (external || Showing) Show(level);
        if (external) Pop();
    }

    private void Show(int level)
    {
        if (Mouse.Captured is not Thumb t || !_slider.IsAncestorOf(t))
        {
            _updating = true;
            _slider.Value = level;
            _updating = false;
        }
        _percent.Text = level.ToString();
    }
}
