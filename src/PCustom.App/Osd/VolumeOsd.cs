using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PCustom.Core.Shell;

namespace PCustom.App.Osd;

/// <summary>
/// The volume, bottom centre, whenever it changes (keys, the system flyout, any app). Its slider and
/// the wheel set it; the arrow opens the volume of each app that plays sound.
/// </summary>
internal sealed class VolumeOsd : OsdWindow
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private const string ChevronUp = "";
    private const string ChevronDown = "";

    // Short on its own; wider with the app list, which needs room for the names.
    private const double NarrowWidth = 240;
    private const double WideWidth = 320;

    private readonly AudioWatcher _audio;
    private readonly Border _card;
    private readonly Slider _slider;
    private readonly TextBlock _percent = new() { Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
    private readonly TextBlock _speaker = Glyph(16);
    private readonly TextBlock _chevron = Glyph(12);
    private readonly StackPanel _apps = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly List<(AppAudio App, Slider Slider, TextBlock Percent, TextBlock Speaker)> _rows = new();
    private readonly DispatcherTimer _appsClock = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _updating;
    private string _outputsKey = "";
    private const string Tick = "";

    public VolumeOsd(AudioWatcher audio) : base(TimeSpan.FromSeconds(2.5))
    {
        _audio = audio;
        _slider = NewSlider();
        _slider.ValueChanged += (_, e) =>
        {
            if (_updating) return;
            _audio.SetLevel((float)(e.NewValue / 100));
            ShowMaster();
            RestartLife();
        };

        var mute = IconButton(_speaker, "Silenciar", () =>
        {
            _audio.SetMuted(!_audio.Muted);
            ShowMaster();
        });
        var more = IconButton(_chevron, "Salida y volumen de cada aplicación", ToggleApps);
        _chevron.Text = ChevronUp;

        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(mute, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(more, System.Windows.Controls.Dock.Right);
        DockPanel.SetDock(_percent, System.Windows.Controls.Dock.Right);
        row.Children.Add(mute);
        row.Children.Add(more);
        row.Children.Add(_percent);
        _slider.Margin = new Thickness(8, 0, 8, 0);
        row.Children.Add(_slider);

        var body = new StackPanel();
        body.Children.Add(_apps);
        body.Children.Add(row);
        Content = _card = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 6, 8), Margin = new Thickness(12), Width = NarrowWidth,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45 },
            Child = body,
        };
        System.Windows.Documents.TextElement.SetForeground(this, (Brush)Application.Current.FindResource("TextPrimary"));

        // The wheel anywhere on it moves the main volume, two points a notch.
        PreviewMouseWheel += (_, e) =>
        {
            if (_apps.IsMouseOver) return;
            _audio.SetLevel(AppVolumes.Step(_audio.Level, e.Delta));
            ShowMaster();
            RestartLife();
            e.Handled = true;
        };
        _appsClock.Tick += (_, _) => RefreshApps();
    }

    // Keeps up while dragging a slider even when the pointer slips off the window.
    protected override bool KeepOpen => IsMouseOver || Mouse.Captured is Thumb;

    /// <summary>The volume changed outside PCustom: show it.</summary>
    public void Changed(bool external)
    {
        if (!_audio.Available) return;
        if (external || Showing) ShowMaster();
        if (external) Pop();
    }

    protected override void OnHidden()
    {
        _appsClock.Stop();
        _apps.Visibility = Visibility.Collapsed;
        _card.Width = NarrowWidth;
        _chevron.Text = ChevronUp;
    }

    private void ShowMaster()
    {
        var level = _audio.Level;
        var muted = _audio.Muted;
        // The slider being dragged already shows the value; setting it back would fight the pointer.
        if (Mouse.Captured is not Thumb t || !_slider.IsAncestorOf(t))
        {
            _updating = true;
            _slider.Value = AppVolumes.Percent(level);
            _updating = false;
        }
        _percent.Text = AppVolumes.Percent(level).ToString();
        _speaker.Text = SpeakerGlyph(level, muted);
        _slider.Opacity = muted ? 0.45 : 1;
    }

    private void ToggleApps()
    {
        if (_apps.Visibility == Visibility.Visible)
        {
            _appsClock.Stop();
            _apps.Visibility = Visibility.Collapsed;
            _card.Width = NarrowWidth;
            _chevron.Text = ChevronUp;
            return;
        }
        BuildApps();
        _apps.Visibility = Visibility.Visible;
        _card.Width = WideWidth;
        _chevron.Text = ChevronDown;
        _appsClock.Start();
        RestartLife();
    }

    private void BuildApps()
    {
        _apps.Children.Clear();
        _rows.Clear();
        BuildOutputs();
        _apps.Children.Add(Header("Aplicaciones"));
        var apps = _audio.Apps();
        if (apps.Count == 0)
        {
            _apps.Children.Add(new TextBlock
            {
                Text = "Ninguna aplicación está usando el sonido", FontSize = 12, Margin = new Thickness(4, 2, 0, 2),
                Foreground = (Brush)Application.Current.FindResource("TextSubtle"),
            });
            return;
        }
        foreach (var app in apps) _apps.Children.Add(AppRow(app));
    }

    // Where the sound goes: each speaker or headphones that can play, the one in use ticked.
    private void BuildOutputs()
    {
        var outputs = _audio.Outputs();
        _outputsKey = OutputsKey(outputs);
        if (outputs.Count == 0) return;
        _apps.Children.Add(Header("Salida"));
        foreach (var (id, name, current) in outputs)
        {
            var tick = Glyph(12);
            tick.Text = current ? Tick : "";
            tick.Width = 16;
            tick.Foreground = (Brush)Application.Current.FindResource("Accent");
            var label = new TextBlock
            {
                Text = name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0), FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            };
            var line = new DockPanel();
            DockPanel.SetDock(tick, System.Windows.Controls.Dock.Left);
            line.Children.Add(tick);
            line.Children.Add(label);
            var b = new Button
            {
                Style = (Style)Application.Current.FindResource("RowButton"), Content = line, Height = 28, ToolTip = name,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(7, 0, 6, 0),
            };
            b.Click += (_, _) =>
            {
                if (!current) AudioWatcher.SetOutput(id);
                RestartLife();
            };
            _apps.Children.Add(b);
        }
    }

    private static string OutputsKey(List<(string Id, string Name, bool Default)> outputs) =>
        string.Join("|", outputs.Select(o => o.Default ? "*" + o.Id : o.Id));

    private static TextBlock Header(string text) => new()
    {
        Text = text, FontSize = 11, Margin = new Thickness(4, 4, 0, 2),
        Foreground = (Brush)Application.Current.FindResource("TextSubtle"),
    };

    // New apps that start playing appear, the others keep their sliders (one may be under the pointer).
    private void RefreshApps()
    {
        var apps = _audio.Apps();
        if (OutputsKey(_audio.Outputs()) != _outputsKey)
        {
            if (Mouse.Captured is Thumb) return;
            BuildApps();
            return;
        }
        if (!apps.Select(a => a.Id.Key).SequenceEqual(_rows.Select(r => r.App.Id.Key), StringComparer.OrdinalIgnoreCase))
        {
            if (Mouse.Captured is Thumb) return;
            BuildApps();
            return;
        }
        for (var i = 0; i < apps.Count; i++)
        {
            var (_, slider, percent, speaker) = _rows[i];
            _rows[i] = (apps[i], slider, percent, speaker);
            ShowApp(_rows[i]);
        }
    }

    private FrameworkElement AppRow(AppAudio app)
    {
        var speaker = Glyph(13);
        var slider = NewSlider();
        var percent = new TextBlock { Width = 30, TextAlignment = TextAlignment.Right, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var index = _rows.Count;
        var name = new TextBlock
        {
            Text = app.Id.Name, Width = 112, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), ToolTip = app.Id.Name,
        };
        var mute = IconButton(speaker, "Silenciar", () =>
        {
            var row = _rows[index];
            row.App.SetMuted(!row.App.Muted);
            ShowApp(row);
        });
        slider.ValueChanged += (_, e) =>
        {
            if (_updating) return;
            var row = _rows[index];
            row.App.SetLevel((float)(e.NewValue / 100));
            if (e.NewValue > 0 && row.App.Muted) row.App.SetMuted(false);
            ShowApp(row);
        };
        var line = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 2, 0, 2) };
        DockPanel.SetDock(mute, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(name, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(percent, System.Windows.Controls.Dock.Right);
        line.Children.Add(mute);
        line.Children.Add(name);
        line.Children.Add(percent);
        slider.Margin = new Thickness(8, 0, 8, 0);
        line.Children.Add(slider);
        _rows.Add((app, slider, percent, speaker));
        ShowApp(_rows[index]);
        return line;
    }

    private void ShowApp((AppAudio App, Slider Slider, TextBlock Percent, TextBlock Speaker) row)
    {
        var level = row.App.Level;
        var muted = row.App.Muted;
        if (Mouse.Captured is not Thumb t || !row.Slider.IsAncestorOf(t))
        {
            _updating = true;
            row.Slider.Value = AppVolumes.Percent(level);
            _updating = false;
        }
        row.Percent.Text = AppVolumes.Percent(level).ToString();
        row.Speaker.Text = SpeakerGlyph(level, muted);
        row.Slider.Opacity = muted ? 0.45 : 1;
    }

    private static string SpeakerGlyph(float level, bool muted) =>
        muted || level <= 0 ? "" : level < 0.34 ? "" : level < 0.67 ? "" : "";

    private static Slider NewSlider() => new()
    {
        Style = (Style)Application.Current.FindResource("OsdSlider"),
        SmallChange = 2, LargeChange = 10,
    };

    private static TextBlock Glyph(double size) => new()
    {
        FontFamily = Icons, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private Button IconButton(TextBlock glyph, string tip, Action click)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.FindResource("RowButton"), Content = glyph, Width = 30, Height = 30,
            ToolTip = tip, Padding = new Thickness(0),
        };
        b.Click += (_, _) =>
        {
            click();
            RestartLife();
        };
        return b;
    }
}
