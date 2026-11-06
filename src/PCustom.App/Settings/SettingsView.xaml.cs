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
        if (Edition.Lite)
            LauncherNote.Text = "Las apps que más usas, Spotify, alarmas y una nota. Arrástralo para moverlo; la rueda cambia su tamaño.";
        _settings = settings;
        _ = new PCustom.App.Shell.Collapsible("settings.general", GeneralHeader, GeneralBody, GeneralChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.dock", DockHeader, DockBody, DockChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.desktop", DesktopHeader, DesktopBody, DesktopChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.boxes", BoxesHeader, BoxesBody, BoxesChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.info", InfoHeader, InfoBody, InfoChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.cards", CardsHeader, CardsBody, CardsChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.updates", UpdatesHeader, UpdatesBody, UpdatesChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.backup", BackupHeader, BackupBody, BackupChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.osd", OsdHeader, OsdBody, OsdChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.notices", NoticesHeader, NoticesBody, NoticesChevron, startsFolded: true);
        _ = new PCustom.App.Shell.Collapsible("settings.keys", KeysHeader, KeysBody, KeysChevron, startsFolded: true);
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
        DockPreviewsToggle.IsChecked = settings.Dock.Previews;
        InfoToggle.IsChecked = settings.Info.Enabled;
        DeskToggle.IsChecked = settings.Desk.Enabled;
        DeskHoverToggle.IsChecked = settings.Desk.CapsuleOpen == PCustom.Core.Desk.CapsuleOpen.Hover;
        DeskAutoToggle.IsChecked = settings.Desk.AutoOrganize;
        DeskDoubleClickToggle.IsChecked = settings.Desk.DoubleClickHides;
        DeskSnapToggle.IsChecked = settings.Desk.Snap;
        CardGlassToggle.IsChecked = settings.Cards.Glass;
        UpdateAutoToggle.IsChecked = settings.Updates.Auto;
        ShowUpdate();
        Loaded += (_, _) =>
        {
            if (PCustom.App.Updates.Updater.Current is { } u) u.Changed += ShowUpdate;
        };
        Unloaded += (_, _) =>
        {
            if (PCustom.App.Updates.Updater.Current is { } u) u.Changed -= ShowUpdate;
        };
        CardPanoramicToggle.IsChecked = settings.Cards.Panoramic;
        ShowDelay();
        ShowCards();
        InfoNetToggle.IsChecked = settings.Info.NetStats;
        DockVolumeToggle.IsChecked = settings.Dock.AppVolumeWheel;
        InfoWeatherToggle.IsChecked = settings.Info.Weather;
        ClockAlarmToggle.IsChecked = settings.Clock.NextAlarm;
        ClockChronoToggle.IsChecked = settings.Clock.Chrono;
        OsdHeatToggle.IsChecked = settings.Osd.Heat;
        OsdEyesToggle.IsChecked = settings.Osd.EyeBreak;
        OsdDownloadsToggle.IsChecked = settings.Osd.Downloads;
        OsdDiskToggle.IsChecked = settings.Osd.DiskSpace;
        OsdTopmostToggle.IsChecked = settings.Osd.TopmostHotkey;
        SearchToggle.IsChecked = settings.Search.Enabled;
        ShowKeys();
        Unloaded += (_, _) => _recorder.Cancel();
        LauncherToggle.IsChecked = settings.Launcher.Enabled;
        ClockToggle.IsChecked = settings.Clock.Enabled;
        OsdVolumeToggle.IsChecked = settings.Osd.Volume;
        OsdBrightnessToggle.IsChecked = settings.Osd.Brightness;
        OsdLocksToggle.IsChecked = settings.Osd.LockKeys;
        OsdMicToggle.IsChecked = settings.Osd.Microphone;
        OsdSongToggle.IsChecked = settings.Osd.SongPopup;
        OsdMicHotkeyToggle.IsChecked = settings.Osd.MicHotkey;
        OsdCameraToggle.IsChecked = settings.Osd.Camera;
        OsdBatteryToggle.IsChecked = settings.Osd.Battery;
        OsdDevicesToggle.IsChecked = settings.Osd.Devices;
        OsdNetworkToggle.IsChecked = settings.Osd.Network;
        OsdQuietToggle.IsChecked = settings.Osd.QuietInFullscreen;
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        foreach (var (id, box) in _toggles) _settings.Modules[id] = box.IsChecked == true;
        _settings.LaunchAtStartup = Startup.IsChecked == true;
        _settings.AlwaysOpen = AlwaysOpen.IsChecked == true;
        _settings.Dock.Enabled = DockToggle.IsChecked == true;
        _settings.Dock.WinKeyShowsDock = WinKeyToggle.IsChecked == true;
        _settings.Dock.Previews = DockPreviewsToggle.IsChecked == true;
        _settings.Info.Enabled = InfoToggle.IsChecked == true;
        _settings.Desk.Enabled = DeskToggle.IsChecked == true;
        _settings.Desk.CapsuleOpen = DeskHoverToggle.IsChecked == true ? PCustom.Core.Desk.CapsuleOpen.Hover : PCustom.Core.Desk.CapsuleOpen.Click;
        _settings.Desk.AutoOrganize = DeskAutoToggle.IsChecked == true;
        _settings.Desk.DoubleClickHides = DeskDoubleClickToggle.IsChecked == true;
        _settings.Desk.Snap = DeskSnapToggle.IsChecked == true;
        _settings.Cards.Glass = CardGlassToggle.IsChecked == true;
        _settings.Updates.Auto = UpdateAutoToggle.IsChecked == true;
        _settings.Cards.Panoramic = CardPanoramicToggle.IsChecked == true;
        _settings.Info.NetStats = InfoNetToggle.IsChecked == true;
        _settings.Dock.AppVolumeWheel = DockVolumeToggle.IsChecked == true;
        _settings.Info.Weather = InfoWeatherToggle.IsChecked == true;
        _settings.Clock.NextAlarm = ClockAlarmToggle.IsChecked == true;
        _settings.Clock.Chrono = ClockChronoToggle.IsChecked == true;
        _settings.Osd.Heat = OsdHeatToggle.IsChecked == true;
        _settings.Osd.EyeBreak = OsdEyesToggle.IsChecked == true;
        _settings.Osd.Downloads = OsdDownloadsToggle.IsChecked == true;
        _settings.Osd.DiskSpace = OsdDiskToggle.IsChecked == true;
        _settings.Osd.TopmostHotkey = OsdTopmostToggle.IsChecked == true;
        _settings.Search.Enabled = SearchToggle.IsChecked == true;
        _settings.Launcher.Enabled = LauncherToggle.IsChecked == true;
        _settings.Clock.Enabled = ClockToggle.IsChecked == true;
        _settings.Osd.Volume = OsdVolumeToggle.IsChecked == true;
        _settings.Osd.Brightness = OsdBrightnessToggle.IsChecked == true;
        _settings.Osd.LockKeys = OsdLocksToggle.IsChecked == true;
        _settings.Osd.Microphone = OsdMicToggle.IsChecked == true;
        _settings.Osd.SongPopup = OsdSongToggle.IsChecked == true;
        _settings.Osd.MicHotkey = OsdMicHotkeyToggle.IsChecked == true;
        _settings.Osd.Camera = OsdCameraToggle.IsChecked == true;
        _settings.Osd.Battery = OsdBatteryToggle.IsChecked == true;
        _settings.Osd.Devices = OsdDevicesToggle.IsChecked == true;
        _settings.Osd.Network = OsdNetworkToggle.IsChecked == true;
        _settings.Osd.QuietInFullscreen = OsdQuietToggle.IsChecked == true;
        _onChanged();
        ShowKeys();
    }

    // ---- Hotkeys: shown as chips, recorded by pressing them ----

    private readonly PCustom.App.Shell.HotkeyRecorder _recorder = new();
    private string? _recording;

    private void ShowKeys()
    {
        Chip(MicKeysButton, MicKeysReset, "mic", _settings.Osd.MicHotkey, _settings.Osd.MicHotkeyKeys,
            PCustom.App.Osd.ShellMessages.MicHotkeyName, PCustom.App.Osd.ShellMessages.MicHotkeyTaken);
        Chip(TopmostKeysButton, TopmostKeysReset, "topmost", _settings.Osd.TopmostHotkey, _settings.Osd.TopmostHotkeyKeys,
            PCustom.App.Osd.ShellMessages.TopmostHotkeyName, PCustom.App.Osd.ShellMessages.TopmostHotkeyTaken);
        Chip(SearchKeysButton, SearchKeysReset, "search", _settings.Search.Enabled, _settings.Search.HotkeyKeys,
            PCustom.App.Search.SearchHost.HotkeyName, PCustom.App.Search.SearchHost.HotkeyTaken);
    }

    private void Chip(Button chip, Button reset, string id, bool on, string? stored, string? active, bool taken)
    {
        var chosen = PCustom.Core.Shell.HotkeyCombo.Parse(stored);
        chip.IsEnabled = on;
        chip.Opacity = on ? 1 : 0.45;
        reset.Visibility = chosen is null ? Visibility.Collapsed : Visibility.Visible;
        chip.Content = _recording == id ? "Pulsa la combinación…"
            : !on ? chosen?.Describe(PCustom.App.Shell.HotkeyRecorder.KeyName) ?? "Desactivado"
            : taken ? $"{chosen?.Describe(PCustom.App.Shell.HotkeyRecorder.KeyName) ?? "Todas"}: ocupada por otro programa"
            : active ?? "…";
    }

    private void OnRecordClick(object sender, RoutedEventArgs e)
    {
        var id = (string)((Button)sender).Tag;
        _recording = id;
        ShowKeys();
        _recorder.Start(combo =>
        {
            _recording = null;
            if (combo is { } c && !c.IsUsable)
            {
                KeysNote.Text = "Esa no vale: añade Ctrl, Alt, Mayús o Win (o usa una tecla F).";
            }
            else if (combo is { } ok)
            {
                if (id == "mic") _settings.Osd.MicHotkeyKeys = ok.Store();
                else if (id == "search") _settings.Search.HotkeyKeys = ok.Store();
                else _settings.Osd.TopmostHotkeyKeys = ok.Store();
                _onChanged();
            }
            ShowKeys();
        });
    }

    private void OnKeysResetClick(object sender, RoutedEventArgs e)
    {
        var tag = (string)((Button)sender).Tag;
        if (tag == "mic") _settings.Osd.MicHotkeyKeys = null;
        else if (tag == "search") _settings.Search.HotkeyKeys = null;
        else _settings.Osd.TopmostHotkeyKeys = null;
        _onChanged();
        ShowKeys();
    }

    // Move mode closes the panel (and this view with it), so the switch only ever turns it on; a
    // click on the handle turns it off.
    private void OnMoveClick(object sender, RoutedEventArgs e)
    {
        if (MoveSwitch.IsChecked == true) _onMove();
    }

    // Windows' own toasts (WhatsApp's among them) can only be held back by Windows: its automatic
    // "do not disturb" while gaming, in full screen or duplicating the screen lives on this page.
    private void OnWindowsQuietClick(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            PCustom.App.Diagnostics.Log.Error("settings: notifications page", ex);
        }
    }

    // ---- Desktop boxes ----

    private static readonly int[] Delays = { 10, 30, 60, 300, 1800, 3600 };

    private void ShowDelay()
    {
        var s = _settings.Desk.OrganizeDelaySeconds;
        DeskDelayButton.Content = s < 60 ? $"{s} s" : s < 3600 ? $"{s / 60} min" : $"{s / 3600} h";
    }

    private void OnDelayClick(object sender, RoutedEventArgs e)
    {
        var now = _settings.Desk.OrganizeDelaySeconds;
        _settings.Desk.OrganizeDelaySeconds = Delays.FirstOrDefault(d => d > now, Delays[0]);
        ShowDelay();
        _onChanged();
    }

    private void OnNewBoxClick(object sender, RoutedEventArgs e)
    {
        if (PCustom.App.Desk.DeskHost.Current is not { } desk) return;
        var title = PCustom.App.Desk.TextPrompt.Ask(Window.GetWindow(this), "Nueva caja", "Caja", 4);
        if (string.IsNullOrWhiteSpace(title)) return;
        try
        {
            desk.NewBox(title.Trim());
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"No se pudo crear la carpeta de la caja: {ex.Message}", "PCustom");
            return;
        }
        _settings.Desk.Enabled = true;
        DeskToggle.IsChecked = true;
        desk.Changed();
    }

    private void OnMapFolderClick(object sender, RoutedEventArgs e)
    {
        if (PCustom.App.Desk.DeskHost.Current is not { } desk) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Carpeta que mostrará la caja" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        desk.MapFolder(dialog.FolderName);
        _settings.Desk.Enabled = true;
        DeskToggle.IsChecked = true;
        desk.Changed();
    }

    private void OnOrganizeClick(object sender, RoutedEventArgs e) => PCustom.App.Desk.DeskHost.Current?.OrganizeNow();

    // ---- Settings backup ----

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        var folder = SettingsBackup.DefaultFolder;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar los ajustes de PCustom", Filter = "Ajustes de PCustom|*.json", DefaultExt = ".json",
            FileName = $"PCustom ajustes {DateTime.Now:yyyy-MM-dd}.json",
        };
        try
        {
            System.IO.Directory.CreateDirectory(folder);
            dialog.InitialDirectory = folder;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
        }
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            System.IO.File.WriteAllText(dialog.FileName, SettingsStore.Serialize(_settings));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"No se pudo guardar: {ex.Message}", "PCustom");
        }
    }

    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Importar ajustes de PCustom", Filter = "Ajustes de PCustom|*.json|Todos los archivos|*.*" };
        if (System.IO.Directory.Exists(SettingsBackup.DefaultFolder)) dialog.InitialDirectory = SettingsBackup.DefaultFolder;
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        AppSettings? imported;
        try
        {
            imported = SettingsBackup.Read(dialog.FileName);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"No se pudo leer: {ex.Message}", "PCustom");
            return;
        }
        if (imported is null)
        {
            MessageBox.Show("Ese archivo no es una copia de los ajustes de PCustom.", "PCustom");
            return;
        }
        var answer = MessageBox.Show("PCustom se cerrará y volverá a abrirse con los ajustes de ese archivo. Los de ahora quedan guardados en la carpeta de copias.\n\n¿Importar?",
            "PCustom", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) ((App)Application.Current).ImportSettings(imported);
    }

    private void OnBackupFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(SettingsBackup.DefaultFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SettingsBackup.DefaultFolder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show($"No se pudo abrir la carpeta: {ex.Message}", "PCustom");
        }
    }

    // ---- Updates ----

    private void ShowUpdate()
    {
        var u = PCustom.App.Updates.Updater.Current;
        var last = _settings.Updates.LastCheck is { } at ? $" Última comprobación: {at.ToLocalTime():d MMM HH:mm}." : "";
        UpdateStatus.Text = u is null || u.Message.Length == 0
            ? $"Versión instalada: {PCustom.App.Updates.Updater.InstalledText}.{last}"
            : $"{u.Message}{(u.State == PCustom.App.Updates.UpdateState.Checking ? "" : last)}";
        UpdateInstallButton.Visibility = u?.State == PCustom.App.Updates.UpdateState.Ready ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnUpdateCheckClick(object sender, RoutedEventArgs e)
    {
        if (PCustom.App.Updates.Updater.Current is { } u) await u.CheckAsync(manual: true);
    }

    private void OnUpdateInstallClick(object sender, RoutedEventArgs e) => ((App)Application.Current).RequestExit("install update");

    // ---- Card look ----

    private static readonly double[] CardOpacities = { 0.3, 0.5, 0.72, 0.9, 1 };
    private static readonly string[] CornerNames = { "Rectas", "Suaves", "Normales", "Redondas", "Muy redondas" };

    private void ShowCards()
    {
        var cards = _settings.Cards;
        CardOpacityButton.Content = $"{Math.Round(cards.Opacity * 100)} %";
        var corner = Array.IndexOf(CardSettings.Corners, cards.Corner);
        CardCornerButton.Content = corner >= 0 ? CornerNames[corner] : $"{cards.Corner} px";
        CardImageButton.Content = cards.Image is null ? "Elegir imagen…" : System.IO.Path.GetFileName(cards.Image);
        CardImageClear.Visibility = cards.Image is null ? Visibility.Collapsed : Visibility.Visible;
        CardTints.Children.Clear();
        foreach (var tint in CardSettings.Tints)
        {
            var (r, g, b) = CardSettings.ParseTint(tint)!.Value;
            var chosen = string.Equals(tint, cards.Tint, StringComparison.OrdinalIgnoreCase);
            var swatch = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 8, 0), Cursor = System.Windows.Input.Cursors.Hand,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b)),
                BorderThickness = new Thickness(chosen ? 2 : 1),
                BorderBrush = chosen ? (System.Windows.Media.Brush)FindResource("TextPrimary") : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
                ToolTip = tint,
            };
            swatch.MouseLeftButtonUp += (_, _) =>
            {
                _settings.Cards.Tint = tint;
                ShowCards();
                _onChanged();
            };
            CardTints.Children.Add(swatch);
        }
    }

    private void OnCardOpacityClick(object sender, RoutedEventArgs e)
    {
        var now = _settings.Cards.Opacity;
        _settings.Cards.Opacity = CardOpacities.FirstOrDefault(o => o > now + 0.001, CardOpacities[0]);
        ShowCards();
        _onChanged();
    }

    private void OnCardCornerClick(object sender, RoutedEventArgs e)
    {
        var now = _settings.Cards.Corner;
        _settings.Cards.Corner = CardSettings.Corners.FirstOrDefault(c => c > now, CardSettings.Corners[0]);
        ShowCards();
        _onChanged();
    }

    private void OnCardImageClick(object sender, RoutedEventArgs e)
    {
        if (PCustom.App.Shell.CardLook.ChoosePicture(Window.GetWindow(this)) is not { } picture) return;
        _settings.Cards.Image = picture;
        ShowCards();
        _onChanged();
    }

    private void OnCardImageClearClick(object sender, RoutedEventArgs e)
    {
        _settings.Cards.Image = null;
        ShowCards();
        _onChanged();
    }

    private void OnExit(object sender, RoutedEventArgs e) => ((App)Application.Current).RequestExit("settings menu");
}
