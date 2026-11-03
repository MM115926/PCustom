using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Alarms;

namespace PCustom.App.Alarms;

/// <summary>
/// What an alarm shows: a small card in the corner, a card in the middle of the screen that keeps
/// ringing until stopped, or a countdown before a power action that can still be cancelled.
/// </summary>
internal sealed class AlarmNotice : Window
{
    private static readonly TimeSpan ToastLife = TimeSpan.FromSeconds(20);
    // A forgotten alarm should not ring forever.
    private static readonly TimeSpan RingLimit = TimeSpan.FromMinutes(2);
    private static readonly Brush Fill = Frozen(Color.FromArgb(0xF5, 0x20, 0x20, 0x24));
    private static readonly Brush Edge = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly Brush ButtonFill = Frozen(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Danger = Frozen(Color.FromRgb(0xE5, 0x53, 0x4B));

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private SoundPlayer? _sound;

    private AlarmNotice(bool center)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = center;
        Closed += (_, _) =>
        {
            _timer.Stop();
            StopSound();
        };
    }

    public static void ShowToast(string title, string text, Action? snooze)
    {
        var w = new AlarmNotice(center: false);
        var body = Card(w, title, text, 13.5, 320);
        var buttons = Buttons(body);
        if (snooze is not null) buttons.Children.Add(w.Button("Posponer 5 min", () => { snooze(); w.Close(); }));
        buttons.Children.Add(w.Button("Cerrar", w.Close));
        w.Play(loop: false);
        var started = DateTime.UtcNow;
        w._timer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow - started > ToastLife) w.Close();
        };
        w.Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            w.Left = area.Right - w.ActualWidth - 16;
            w.Top = area.Bottom - w.ActualHeight - 16;
        };
        w.Present();
    }

    public static void ShowCenter(string title, Action snooze)
    {
        var w = new AlarmNotice(center: true);
        var body = Card(w, title, DateTime.Now.ToString("HH:mm"), 34, 380);
        var buttons = Buttons(body);
        buttons.Children.Add(w.Button("Posponer 5 min", () => { snooze(); w.Close(); }));
        buttons.Children.Add(w.Button("Parar", w.Close));
        w.Play(loop: true);
        var started = DateTime.UtcNow;
        w._timer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow - started > RingLimit) w.StopSound();
        };
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Present();
    }

    public static void ShowCountdown(string title, AlarmAction action, TimeSpan wait, Action run)
    {
        var w = new AlarmNotice(center: true);
        var verb = AlarmSchedule.ActionName(action).ToLowerInvariant();
        var body = Card(w, title, "", 15, 380);
        var line = (TextBlock)body.Children[1];
        var bar = new ProgressBar
        {
            Style = (Style)Application.Current.FindResource("ThinBar"), Height = 4, Maximum = wait.TotalSeconds,
            Value = wait.TotalSeconds, Foreground = Danger, Margin = new Thickness(0, 10, 0, 0),
        };
        body.Children.Insert(2, bar);
        var buttons = Buttons(body);
        var done = false;
        void Go()
        {
            if (done) return;
            done = true;
            w.Close();
            run();
        }
        buttons.Children.Add(w.Button("Cancelar", () =>
        {
            done = true;
            Log.Info($"alarm: {action} cancelled");
            w.Close();
        }));
        buttons.Children.Add(w.Button(AlarmSchedule.ActionName(action) + " ya", Go));
        var end = DateTime.UtcNow + wait;
        void Update()
        {
            var left = end - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                Go();
                return;
            }
            line.Text = $"Se va a {verb} el PC en {(int)Math.Ceiling(left.TotalSeconds)} s";
            bar.Value = left.TotalSeconds;
        }
        Update();
        w._timer.Interval = TimeSpan.FromMilliseconds(250);
        w._timer.Tick += (_, _) => Update();
        w.Play(loop: false);
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Present();
    }

    private void Present()
    {
        Opacity = 0;
        Show();
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        _timer.Start();
    }

    private static StackPanel Card(AlarmNotice w, string title, string text, double textSize, double width)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = title, FontSize = 12, Foreground = (Brush)Application.Current.FindResource("TextSubtle"),
        });
        body.Children.Add(new TextBlock
        {
            Text = text, FontSize = textSize, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.FindResource("TextPrimary"), Margin = new Thickness(0, 4, 0, 0),
        });
        w.Content = new Border
        {
            Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 12), Width = width, Margin = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45 },
            Child = body,
        };
        return body;
    }

    private static StackPanel Buttons(StackPanel body)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        body.Children.Add(row);
        return row;
    }

    private Button Button(string text, Action click)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.FindResource("RowButton"), Background = ButtonFill,
            Content = new TextBlock { Text = text, Margin = new Thickness(8, 0, 8, 0) }, Margin = new Thickness(8, 0, 0, 0),
        };
        b.Click += (_, _) => click();
        return b;
    }

    private void Play(bool loop)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Media\Alarm01.wav");
        if (!File.Exists(path))
        {
            SystemSounds.Exclamation.Play();
            return;
        }
        try
        {
            _sound = new SoundPlayer(path);
            if (loop) _sound.PlayLooping();
            else _sound.Play();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
        {
            Log.Error("alarm: sound", ex);
        }
    }

    private void StopSound()
    {
        _sound?.Stop();
        _sound?.Dispose();
        _sound = null;
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
