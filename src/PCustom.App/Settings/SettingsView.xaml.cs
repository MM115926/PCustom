using System.Windows;
using System.Windows.Controls;
using PCustom.App.Modules;
using PCustom.Core.Settings;

namespace PCustom.App.Settings;

public partial class SettingsView : UserControl
{
    private readonly AppSettings _settings;
    private readonly Action _onChanged;
    private readonly Dictionary<string, CheckBox> _toggles = new();

    public SettingsView(AppSettings settings, IReadOnlyList<IWidgetModule> modules, Action onChanged)
    {
        InitializeComponent();
        _settings = settings;
        _onChanged = onChanged;
        foreach (var m in modules)
        {
            var box = new CheckBox
            {
                Content = m.DisplayName,
                Style = (Style)FindResource("Switch"),
                IsChecked = settings.IsModuleEnabled(m.Id),
            };
            box.Click += OnChanged;
            _toggles[m.Id] = box;
            ModuleToggles.Children.Add(box);
        }
        LeftEdge.IsChecked = settings.Edge == EdgeSide.Left;
        Startup.IsChecked = settings.LaunchAtStartup;
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        foreach (var (id, box) in _toggles) _settings.Modules[id] = box.IsChecked == true;
        _settings.Edge = LeftEdge.IsChecked == true ? EdgeSide.Left : EdgeSide.Right;
        _settings.LaunchAtStartup = Startup.IsChecked == true;
        _onChanged();
    }

    private void OnExit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
