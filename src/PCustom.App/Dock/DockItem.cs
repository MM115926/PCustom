using System.ComponentModel;
using System.Windows.Media;
using ManagedShell.WindowsTasks;
using PCustom.Core.Dock;
using PCustom.Core.Settings;

namespace PCustom.App.Dock;

/// <summary>One dock button, bound by DockWindow.xaml. Updated in place so buttons do not flicker.</summary>
internal sealed class DockItem : INotifyPropertyChanged
{
    public DockItem(string key) => Key = key;

    public string Key { get; }
    public PinnedApp? Pin { get; private set; }
    public IReadOnlyList<WindowInfo> Windows { get; private set; } = Array.Empty<WindowInfo>();
    public IReadOnlyList<ApplicationWindow> AppWindows { get; private set; } = Array.Empty<ApplicationWindow>();
    public ImageSource? Icon { get; private set; }
    public string Title { get; private set; } = "";
    public bool IsPinned => Pin is not null;
    public bool IsRunning => Windows.Count > 0;
    public bool IsActive { get; private set; }
    public bool IsFlashing { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(TaskbarItem item, IReadOnlyList<ApplicationWindow> appWindows, ImageSource? icon, string title)
    {
        Pin = item.Pin;
        Windows = item.Windows;
        AppWindows = appWindows;
        Icon = icon;
        Title = title;
        IsActive = appWindows.Any(w => w.State == ApplicationWindow.WindowState.Active);
        IsFlashing = !IsActive && appWindows.Any(w => w.State == ApplicationWindow.WindowState.Flashing);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}
