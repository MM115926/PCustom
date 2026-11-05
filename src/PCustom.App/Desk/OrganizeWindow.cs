using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCustom.Core.Desk;

namespace PCustom.App.Desk;

/// <summary>
/// What organizing the desktop would do, before anything moves: the items of each kind, each kind
/// with a switch. A kind with no box yet gets one.
/// </summary>
internal sealed class OrganizeWindow : Window
{
    private readonly DeskHost _host;
    private readonly StackPanel _list = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _go = new() { Content = "Ordenar", MinWidth = 96, Padding = new Thickness(10, 4, 10, 4), IsDefault = true };
    private readonly Dictionary<string, CheckBox> _kinds = new();
    private List<PlannedMove> _plan = new();

    public OrganizeWindow(DeskHost host)
    {
        _host = host;
        Title = "Ordenar el escritorio";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 640;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x24));
        Foreground = (Brush)Application.Current.FindResource("TextPrimary");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Topmost = true;
        _status.Foreground = (Brush)Application.Current.FindResource("TextSubtle");

        var intro = new TextBlock
        {
            Text = "Cada tipo de archivo del escritorio va a su caja. Nada se mueve hasta que pulses Ordenar; los tipos sin caja tendrán una nueva.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Foreground = _status.Foreground,
        };
        var folders = new CheckBox { Content = "Mover también las carpetas", IsChecked = host.Desk.OrganizeFolders, Foreground = Foreground, Margin = new Thickness(0, 0, 0, 8) };
        folders.Click += (_, _) =>
        {
            host.Desk.OrganizeFolders = folders.IsChecked == true;
            host.Save();
            Build();
        };
        var cancel = new Button { Content = "Cerrar", MinWidth = 96, Padding = new Thickness(10, 4, 10, 4), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Close();
        _go.Click += (_, _) => Go();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(_go);
        buttons.Children.Add(cancel);
        var root = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
        root.Children.Add(intro);
        root.Children.Add(folders);
        root.Children.Add(new ScrollViewer { Content = _list, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        root.Children.Add(_status);
        root.Children.Add(buttons);
        Content = root;
        Build();
    }

    // The plan uses a placeholder folder for kinds without a box; the real box is made on Ordenar.
    private void Build()
    {
        _list.Children.Clear();
        _kinds.Clear();
        _plan = _host.PlanDesktop(c => _host.FolderFor(c, create: false) ?? Path.Combine(DeskHost.ManagedRoot, "\u0001" + c));
        foreach (var group in _plan.GroupBy(m => m.Category).OrderBy(g => FileCategories.All.ToList().IndexOf(g.Key)))
        {
            var exists = _host.FolderFor(group.Key, create: false) is not null;
            var check = new CheckBox
            {
                IsChecked = true, Foreground = Foreground, Margin = new Thickness(0, 6, 0, 0),
                Content = new TextBlock
                {
                    Text = $"{group.Key} · {group.Count()} {(group.Count() == 1 ? "elemento" : "elementos")}{(exists ? "" : " (caja nueva)")}",
                    FontWeight = FontWeights.SemiBold,
                },
            };
            _kinds[group.Key] = check;
            _list.Children.Add(check);
            var names = group.Select(m => Path.GetFileName(m.Source)).ToList();
            _list.Children.Add(new TextBlock
            {
                Text = string.Join(", ", names.Take(8)) + (names.Count > 8 ? $" y {names.Count - 8} más" : ""),
                TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(22, 0, 0, 0), Foreground = _status.Foreground,
            });
        }
        _status.Text = _plan.Count == 0 ? "No hay nada que ordenar en el escritorio." : "";
        _go.IsEnabled = _plan.Count > 0;
    }

    private void Go()
    {
        var chosen = _kinds.Where(k => k.Value.IsChecked == true).Select(k => k.Key).ToHashSet();
        if (chosen.Count == 0) return;
        // Re-plan with the real folders, making the missing boxes now.
        var moves = _host.PlanDesktop(c => chosen.Contains(c) ? _host.FolderFor(c, create: true) : null);
        var failed = _host.Perform(moves);
        _host.Changed();
        if (failed.Count == 0)
        {
            Close();
            return;
        }
        Build();
        _status.Text = $"Ordenados {moves.Count - failed.Count}. No se pudieron mover {failed.Count}:\n" + string.Join("\n", failed.Take(6));
    }
}
