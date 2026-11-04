using System.Windows;
using System.Windows.Controls;
using PCustom.App.Modules;
using PCustom.Core.Settings;

namespace PCustom.App.Settings;

public partial class SettingsView : UserControl
{
    private readonly AppSettings _settings;
    private readonly Action _onChanged;
    private readonly Action _onMove;
    private readonly Dictionary<string, CheckBox> _toggles = new();

    public SettingsView(AppSettings settings, IReadOnlyList<IWidgetModule> modules, Action onChanged,
        Action onMove)
    {
        InitializeComponent();
        _settings = settings;
        _onChanged = onChanged;
        _onMove = onMove;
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
        Startup.IsChecked = settings.LaunchAtStartup;
        AlwaysOpen.IsChecked = settings.AlwaysOpen;
        DockToggle.IsChecked = settings.Dock.Enabled;
        WinKeyToggle.IsChecked = settings.Dock.WinKeyShowsDock;
        LauncherToggle.IsChecked = settings.Launcher.Enabled;
        ClockToggle.IsChecked = settings.Clock.Enabled;
        OsdVolumeToggle.IsChecked = settings.Osd.Volume;
        OsdBrightnessToggle.IsChecked = settings.Osd.Brightness;
        OsdLocksToggle.IsChecked = settings.Osd.LockKeys;
        OsdMicToggle.IsChecked = settings.Osd.Microphone;
        OsdSongToggle.IsChecked = settings.Osd.SongPopup;
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        foreach (var (id, box) in _toggles) _settings.Modules[id] = box.IsChecked == true;
        _settings.LaunchAtStartup = Startup.IsChecked == true;
        _settings.AlwaysOpen = AlwaysOpen.IsChecked == true;
        _settings.Dock.Enabled = DockToggle.IsChecked == true;
        _settings.Dock.WinKeyShowsDock = WinKeyToggle.IsChecked == true;
        _settings.Launcher.Enabled = LauncherToggle.IsChecked == true;
        _settings.Clock.Enabled = ClockToggle.IsChecked == true;
        _settings.Osd.Volume = OsdVolumeToggle.IsChecked == true;
        _settings.Osd.Brightness = OsdBrightnessToggle.IsChecked == true;
        _settings.Osd.LockKeys = OsdLocksToggle.IsChecked == true;
        _settings.Osd.Microphone = OsdMicToggle.IsChecked == true;
        _settings.Osd.SongPopup = OsdSongToggle.IsChecked == true;
        _onChanged();
    }

    // Move mode closes the panel (and this view with it), so the switch only ever turns it on; a
    // click on the handle turns it off.
    private void OnMoveClick(object sender, RoutedEventArgs e)
    {
        if (MoveSwitch.IsChecked == true) _onMove();
    }

    private void OnExit(object sender, RoutedEventArgs e) => ((App)Application.Current).RequestExit("settings menu");
}
