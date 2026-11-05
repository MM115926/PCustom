using System.IO;
using PCustom.App.Diagnostics;
using PCustom.Core.Settings;

namespace PCustom.App.Clock;

/// <summary>Creates or removes the floating clock to match the settings.</summary>
internal sealed class ClockHost
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private ClockWindow? _window;

    public ClockHost(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
    }

    public void Apply()
    {
        var on = _settings.Clock.Enabled;
        if (on && _window is null)
        {
            _window = new ClockWindow(_settings.Clock, _settings.Cards, Save);
            _window.Show();
            Log.Info("clock: on");
        }
        else if (!on && _window is not null)
        {
            Stop();
            Log.Info("clock: off");
        }
        _window?.ApplyLook();
    }

    public void Stop()
    {
        _window?.Close();
        _window = null;
    }

    private void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("clock: settings save", ex);
        }
    }
}
