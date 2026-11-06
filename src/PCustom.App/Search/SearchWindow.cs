using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.ShellFolders;
using PCustom.Core.Search;
using PCustom.Core.Settings;

namespace PCustom.App.Search;

/// <summary>
/// The search box opened by its shortcut: type, the arrows pick, Enter opens (Ctrl+Enter shows a
/// file in its folder), Esc or clicking elsewhere closes it.
/// </summary>
internal sealed class SearchWindow : Window
{
    private const int MaxShown = 12;
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly TextBox _box = new()
    {
        FontSize = 18, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(4, 6, 4, 6),
        FocusVisualStyle = null,
    };
    private readonly TextBlock _hint = new() { Text = "Buscar apps, archivos, ajustes, tareas… o hacer una cuenta", FontSize = 18, Margin = new Thickness(6, 6, 0, 0), IsHitTestVisible = false };
    private readonly StackPanel _list = new();
    private readonly TextBlock _status = new() { FontSize = 11, Margin = new Thickness(8, 6, 0, 2) };
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private List<SearchResult> _results = new();
    private int _index;
    private CancellationTokenSource? _filesCancel;
    private int _generation;

    public SearchWindow(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 640;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "PCustom Buscar";
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        var primary = (Brush)Application.Current.FindResource("TextPrimary");
        var subtle = (Brush)Application.Current.FindResource("TextSubtle");
        _box.Foreground = primary;
        _box.CaretBrush = primary;
        _hint.Foreground = subtle;
        _status.Foreground = subtle;

        var icon = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 18, Foreground = subtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        var field = new Grid();
        field.Children.Add(_box);
        field.Children.Add(_hint);
        var top = new DockPanel();
        DockPanel.SetDock(icon, System.Windows.Controls.Dock.Left);
        top.Children.Add(icon);
        top.Children.Add(field);
        var layout = new StackPanel();
        layout.Children.Add(top);
        layout.Children.Add(_list);
        layout.Children.Add(_status);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x1F, 0x1F, 0x23)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8, 10, 8), Child = layout,
        };

        _box.TextChanged += (_, _) =>
        {
            _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Search();
        };
        _box.PreviewKeyDown += OnKey;
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            SearchFiles();
        };
        Deactivated += (_, _) => Hide();
    }

    /// <summary>Opens empty, centred in the upper part of the screen with the pointer.</summary>
    public void Present()
    {
        _box.Text = "";
        Search();
        PCustom.App.Interop.Native.GetCursorPos(out var p);
        var monitors = PCustom.App.Interop.Monitors.Enumerate();
        if (monitors.Count > 0)
        {
            var m = monitors.FirstOrDefault(a => p.X >= a.WorkArea.Left && p.X < a.WorkArea.Right && p.Y >= a.WorkArea.Top && p.Y < a.WorkArea.Bottom) ?? monitors[0];
            var wa = m.WorkArea;
            Left = wa.Left / m.Scale + ((wa.Right - wa.Left) / m.Scale - Width) / 2;
            Top = wa.Top / m.Scale + (wa.Bottom - wa.Top) / m.Scale * 0.18;
        }
        Show();
        Activate();
        _box.Focus();
        Keyboard.Focus(_box);
    }

    public void Type(string text) => _box.Text = text;

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Hide();
                break;
            case Key.Down:
                Move(1);
                break;
            case Key.Up:
                Move(-1);
                break;
            case Key.Enter when _results.Count > 0:
                var chosen = _results[Math.Clamp(_index, 0, _results.Count - 1)];
                if (chosen.Kind == ResultKind.History)
                {
                    Recall(chosen.Title);
                    break;
                }
                Remember();
                Hide();
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && chosen.Path is { } path) SearchSources.Reveal(path);
                else chosen.Open();
                break;
            case Key.Delete when _box.Text.Length == 0 && _results.Count > 0 && _results[Math.Clamp(_index, 0, _results.Count - 1)].Kind == ResultKind.History:
                _settings.Search.History.Remove(_results[Math.Clamp(_index, 0, _results.Count - 1)].Title);
                Save();
                Search();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Recall(string query)
    {
        _box.Text = query;
        _box.CaretIndex = query.Length;
    }

    private void Remember()
    {
        _settings.Search.Remember(_box.Text);
        Save();
    }

    private void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            PCustom.App.Diagnostics.Log.Error("search: settings save", ex);
        }
    }

    private void Move(int step)
    {
        if (_results.Count == 0) return;
        _index = Math.Clamp(_index + step, 0, Math.Min(_results.Count, MaxShown) - 1);
        Render();
    }

    private void Search()
    {
        _filesCancel?.Cancel();
        _debounce.Stop();
        var query = _box.Text;
        _index = 0;
        if (query.Trim().Length == 0)
        {
            // Recent searches: Enter puts one back in the box, Delete forgets it.
            _results = (_settings.Search.History ?? new List<string>())
                .Select(h => new SearchResult(ResultKind.History, h, "Búsqueda reciente", 0, () => { }, Glyph: "")).ToList();
            Render();
            return;
        }
        _results = SearchSources.Quick(query, _settings.Todos, _settings.Launcher.Note ?? "");
        var converted = Conversion(query);
        if (converted is not null) _results.Insert(0, converted);
        _results.Add(SearchSources.Web(query));
        Render();
        if (_status.Text != "Buscando el cambio…") _status.Text = "";
        if (query.Trim().Length >= 2 && PCustom.Core.Search.Calculator.TryEvaluate(query) is null && converted is null && Converter.Parse(query) is null)
        {
            _status.Text = "Buscando archivos…";
            _debounce.Start();
        }
    }

    // "10 km a mi", "20 usd en eur": the result on top (currencies once the rates are in).
    private SearchResult? Conversion(string query)
    {
        _status.Text = "";
        if (Converter.Parse(query) is not { } q) return null;
        string? text;
        var detail = "Enter copia el resultado";
        if (Converter.IsMoney(q))
        {
            if (Rates.Cached is not { } rates)
            {
                _status.Text = "Buscando el cambio…";
                _ = WaitForRates(query);
                return null;
            }
            text = Converter.Money(q, rates);
            if (Rates.Date.Length > 0) detail = $"Cambio del BCE del {Rates.Date} · {detail}";
        }
        else text = Converter.ConvertUnits(q);
        if (text is null) return null;
        var value = text[(text.IndexOf("= ", StringComparison.Ordinal) + 2)..];
        return new SearchResult(ResultKind.Calc, text, detail, 2000, () => Clipboard.SetText(value), Glyph: "");
    }

    private async Task WaitForRates(string query)
    {
        var rates = await Rates.Load();
        if (query != _box.Text) return;
        if (rates is null) _status.Text = "No se pudo consultar el cambio (¿sin conexión?).";
        else Search();
    }

    // Files come from Windows' index on a worker thread; a newer keystroke drops older answers.
    private async void SearchFiles()
    {
        var query = _box.Text;
        var generation = ++_generation;
        _filesCancel = new CancellationTokenSource();
        var token = _filesCancel.Token;
        var files = await Task.Run(() => SearchSources.Files(query, token));
        if (generation != _generation || token.IsCancellationRequested || query != _box.Text) return;
        var web = _results.LastOrDefault(r => r.Kind == ResultKind.Web);
        var merged = _results.Where(r => r.Kind != ResultKind.Web).Concat(files).OrderByDescending(r => r.Score).ToList();
        if (web is not null) merged.Add(web);
        _results = merged;
        _status.Text = files.Count == 0 ? "Sin archivos con ese nombre." : "";
        Render();
    }

    private void Render()
    {
        _list.Children.Clear();
        if (_box.Text.Trim().Length == 0)
            _status.Text = _results.Count > 0 ? "Enter repite la búsqueda · Supr la olvida · Esc cierra" : "Enter abre · Ctrl+Enter muestra el archivo en su carpeta · Esc cierra";
        for (var i = 0; i < Math.Min(_results.Count, MaxShown); i++) _list.Children.Add(Row(_results[i], i == _index, i));
    }

    private FrameworkElement Row(SearchResult r, bool selected, int index)
    {
        FrameworkElement icon;
        if (r.Icon is { } item)
        {
            var image = new Image { Width = 24, Height = 24 };
            image.SetBinding(Image.SourceProperty, new Binding(nameof(ShellItem.SmallIcon)) { Source = item, Mode = BindingMode.OneWay });
            icon = image;
        }
        else if (r.Path is { } path && r.Kind is ResultKind.File or ResultKind.Folder)
        {
            icon = new Image { Width = 20, Height = 20, Margin = new Thickness(2), Source = FileIcons.For(path, r.Kind == ResultKind.Folder) };
        }
        else
        {
            icon = new TextBlock { Text = r.Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, Width = 24, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.FindResource("TextSubtle") };
        }
        var title = new TextBlock { Text = r.Title, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)Application.Current.FindResource("TextPrimary") };
        var detail = new TextBlock { Text = r.Detail, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)Application.Current.FindResource("TextSubtle") };
        var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(title);
        text.Children.Add(detail);
        var row = new DockPanel();
        DockPanel.SetDock(icon, System.Windows.Controls.Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);
        var border = new Border
        {
            Child = row, Padding = new Thickness(8, 5, 8, 5), CornerRadius = new CornerRadius(7), Cursor = Cursors.Hand,
            Background = selected ? new SolidColorBrush(Color.FromArgb(0x30, 0x3D, 0x7E, 0xF0)) : Brushes.Transparent,
        };
        border.MouseLeftButtonUp += (_, _) =>
        {
            if (r.Kind == ResultKind.History)
            {
                Recall(r.Title);
                return;
            }
            Remember();
            Hide();
            r.Open();
        };
        border.MouseEnter += (_, _) =>
        {
            if (_index == index) return;
            _index = index;
            Render();
        };
        return border;
    }
}
