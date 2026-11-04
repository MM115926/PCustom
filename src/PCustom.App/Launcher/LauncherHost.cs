using System.IO;
using PCustom.App.Diagnostics;
using PCustom.Core.Settings;

namespace PCustom.App.Launcher;

/// <summary>Creates or removes the launcher square (and its app history) to match the settings.</summary>
internal sealed class LauncherHost
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private LauncherWindow? _window;
    private AppHistory? _history;

    public LauncherHost(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
    }

    public void Apply()
    {
        var on = _settings.Launcher.Enabled;
        if (on && _window is null)
        {
            _history = new AppHistory(_settings.Launcher, Save);
            _window = new LauncherWindow(_settings.Launcher, Save, _history);
            _window.Show();
            Log.Info("launcher: on");
        }
        else if (!on && _window is not null)
        {
            Stop();
            Log.Info("launcher: off");
        }
    }

    public void Flush() => _history?.Flush();

    public void Stop()
    {
        _window?.Close();
        _window = null;
        _history?.Dispose();
        _history = null;
    }

    private void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("launcher: settings save", ex);
        }
    }
}
