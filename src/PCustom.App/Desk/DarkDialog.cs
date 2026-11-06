using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PCustom.App.Desk;

/// <summary>Small dark dialogs in the cards' style: a question, a notice, or a name to type.</summary>
internal static class DarkDialog
{
    internal static readonly Brush Blue = Frozen(Color.FromRgb(0x3D, 0x7E, 0xF0));
    private static readonly Brush Red = Frozen(Color.FromRgb(0xC4, 0x3B, 0x3B));

    /// <summary>True when the main button was chosen.</summary>
    public static bool Confirm(Window? owner, string title, string text, string ok, bool danger = false)
    {
        var (window, body, buttons) = Frame(owner, title);
        body.Children.Add(Text(text));
        var result = false;
        buttons.Children.Add(Button("Cancelar", false, null, window.Close));
        buttons.Children.Add(Button(ok, true, danger ? Red : Blue, () =>
        {
            result = true;
            window.Close();
        }));
        window.ShowDialog();
        return result;
    }

    public static void Inform(Window? owner, string title, string text)
    {
        var (window, body, buttons) = Frame(owner, title);
        body.Children.Add(Text(text));
        buttons.Children.Add(Button("Aceptar", true, Blue, window.Close));
        window.ShowDialog();
    }

    /// <param name="select">How many leading characters to select (the name without its extension).</param>
    public static string? Ask(Window? owner, string title, string value, int select, string ok = "Aceptar")
    {
        var (window, body, buttons) = Frame(owner, title);
        var box = new TextBox
        {
            Text = value, FontSize = 13, Padding = new Thickness(8, 6, 8, 6), MinWidth = 320,
            Background = Frozen(Color.FromRgb(0x2B, 0x2B, 0x30)), Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = Frozen(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            SelectionBrush = Blue,
        };
        body.Children.Add(box);
        string? result = null;
        buttons.Children.Add(Button("Cancelar", false, null, window.Close));
        buttons.Children.Add(Button(ok, true, Blue, () =>
        {
            result = box.Text;
            window.Close();
        }));
        window.Loaded += (_, _) =>
        {
            box.Focus();
            box.Select(0, Math.Clamp(select, 0, box.Text.Length));
            Keyboard.Focus(box);
        };
        window.ShowDialog();
        return result;
    }

    internal static (Window Window, StackPanel Body, StackPanel Buttons) Frame(Window? owner, string title)
    {
        var heading = new TextBlock
        {
            Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10),
            Foreground = (Brush)Application.Current.FindResource("TextPrimary"),
        };
        var body = new StackPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var layout = new StackPanel();
        layout.Children.Add(heading);
        layout.Children.Add(body);
        layout.Children.Add(buttons);
        var card = new Border
        {
            Background = Frozen(Color.FromArgb(0xF8, 0x20, 0x20, 0x24)), BorderBrush = Frozen(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 16, 20, 16),
            Child = layout, Margin = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black },
        };
        var window = new Window
        {
            Title = title, Content = card, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false, Topmost = true, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), MaxWidth = 520,
            Opacity = 0,
        };
        if (owner is { IsVisible: true }) window.Owner = owner;
        card.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not TextBox) window.DragMove();
        };
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) window.Close();
        };
        window.Loaded += (_, _) =>
        {
            window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            window.Activate();
        };
        return (window, body, buttons);
    }

    internal static TextBlock Text(string text) => new()
    {
        Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, LineHeight = 18,
        Foreground = (Brush)Application.Current.FindResource("TextSubtle"),
    };

    internal static Button Button(string label, bool main, Brush? fill, Action click)
    {
        var button = new Button
        {
            Content = label, IsDefault = main, Margin = new Thickness(8, 0, 0, 0),
            Style = (Style)Application.Current.FindResource("DialogButton"),
        };
        if (fill is not null) button.Background = fill;
        if (main) button.Foreground = Brushes.White;
        button.Click += (_, _) => click();
        return button;
    }

    internal static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
