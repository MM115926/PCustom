using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PCustom.App.Desk;

/// <summary>A small dark dialog asking for one line of text (a new name).</summary>
internal static class TextPrompt
{
    /// <param name="select">How many leading characters to select (the name without its extension).</param>
    public static string? Ask(Window? owner, string title, string value, int select)
    {
        var box = new TextBox
        {
            Text = value, FontSize = 13, Padding = new Thickness(6, 4, 6, 4), MinWidth = 300,
            Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x30)), Foreground = Brushes.White,
            CaretBrush = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
        };
        var ok = new Button { Content = "Aceptar", IsDefault = true, MinWidth = 84, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 3, 8, 3) };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 84, Padding = new Thickness(8, 3, 8, 3) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(box);
        root.Children.Add(buttons);
        var window = new Window
        {
            Title = title, Content = root, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x24)), ShowInTaskbar = false, Topmost = true,
        };
        if (owner is not null && owner.IsVisible) window.Owner = owner;
        string? result = null;
        ok.Click += (_, _) =>
        {
            result = box.Text;
            window.DialogResult = true;
        };
        window.Loaded += (_, _) =>
        {
            box.Focus();
            box.Select(0, Math.Clamp(select, 0, box.Text.Length));
            Keyboard.Focus(box);
        };
        window.Activate();
        return window.ShowDialog() == true ? result : null;
    }
}
