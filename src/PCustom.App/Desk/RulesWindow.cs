using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCustom.Core.Desk;

namespace PCustom.App.Desk;

/// <summary>A box's rules: what goes into it when the desktop is organized, before the categories.</summary>
internal static class RulesWindow
{
    private static readonly (RuleKind Kind, string Label, string Hint)[] Kinds =
    {
        (RuleKind.Extension, "Tipo de archivo", "Extensiones, p. ej.: pdf, docx"),
        (RuleKind.NameContains, "El nombre contiene", "Texto, p. ej.: factura"),
        (RuleKind.OlderThanDays, "Sin cambios hace", "Días, p. ej.: 30"),
    };

    public static void Edit(Window? owner, DeskHost host, BoxSettings box)
    {
        var (window, body, buttons) = DarkDialog.Frame(owner, $"Reglas de «{box.Title}»");
        body.Children.Add(DarkDialog.Text("Al ordenar el escritorio, lo que cumpla una de estas reglas viene a esta caja antes que a la de su categoría."));
        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        body.Children.Add(list);

        var subtle = (Brush)Application.Current.FindResource("TextSubtle");
        var primary = (Brush)Application.Current.FindResource("TextPrimary");
        var chips = new WrapPanel { Margin = new Thickness(0, 14, 0, 6) };
        var hint = new TextBlock { FontSize = 11.5, Foreground = subtle, Margin = new Thickness(0, 0, 0, 4) };
        var value = new TextBox
        {
            FontSize = 13, Padding = new Thickness(8, 6, 8, 6), MinWidth = 320,
            Background = DarkDialog.Frozen(Color.FromRgb(0x2B, 0x2B, 0x30)), Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = DarkDialog.Frozen(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            SelectionBrush = DarkDialog.Blue,
        };
        var error = new TextBlock { FontSize = 11.5, Foreground = DarkDialog.Frozen(Color.FromRgb(0xE0, 0x70, 0x70)), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        body.Children.Add(chips);
        body.Children.Add(hint);
        body.Children.Add(value);
        body.Children.Add(error);

        var kind = RuleKind.Extension;
        void RenderChips()
        {
            chips.Children.Clear();
            foreach (var (k, label, h) in Kinds)
            {
                var on = k == kind;
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6),
                    Background = on ? DarkDialog.Blue : DarkDialog.Frozen(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), Cursor = Cursors.Hand,
                    Child = new TextBlock { Text = label, FontSize = 12, Foreground = on ? Brushes.White : primary },
                };
                chip.MouseLeftButtonUp += (_, _) =>
                {
                    kind = k;
                    RenderChips();
                    value.Focus();
                };
                chips.Children.Add(chip);
                if (on) hint.Text = h;
            }
        }

        void RenderList()
        {
            list.Children.Clear();
            var mine = host.Desk.Rules.Where(r => r.BoxId == box.Id).ToList();
            if (mine.Count == 0)
                list.Children.Add(new TextBlock { Text = "Esta caja no tiene reglas.", FontSize = 12, Foreground = subtle, FontStyle = FontStyles.Italic });
            foreach (var rule in mine)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var remove = new TextBlock
                {
                    Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = subtle,
                    Cursor = Cursors.Hand, ToolTip = "Quitar la regla", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
                };
                remove.MouseLeftButtonUp += (_, _) =>
                {
                    host.Desk.Rules.Remove(rule);
                    host.Save();
                    RenderList();
                };
                DockPanel.SetDock(remove, System.Windows.Controls.Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(new TextBlock { Text = "•  " + rule.Describe(), FontSize = 12.5, Foreground = primary, TextWrapping = TextWrapping.Wrap });
                list.Children.Add(row);
            }
        }

        void Add()
        {
            var text = value.Text.Trim();
            var problem = kind switch
            {
                RuleKind.Extension when BoxRules.Extensions(text).Count == 0 => "Escribe al menos una extensión.",
                RuleKind.NameContains when text.Length == 0 => "Escribe un texto.",
                RuleKind.OlderThanDays when !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) || d < 0 => "Escribe un número de días.",
                _ => null,
            };
            error.Text = problem ?? "";
            error.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
            if (problem is not null) return;
            host.Desk.Rules.Add(new BoxRule { Kind = kind, Value = text, BoxId = box.Id });
            host.Save();
            value.Clear();
            RenderList();
        }

        value.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Add();
        };
        buttons.Children.Add(DarkDialog.Button("Cerrar", false, null, window.Close));
        var add = DarkDialog.Button("Añadir regla", false, DarkDialog.Blue, Add);
        add.Foreground = Brushes.White;
        buttons.Children.Add(add);
        RenderChips();
        RenderList();
        window.Loaded += (_, _) => value.Focus();
        window.ShowDialog();
    }
}
