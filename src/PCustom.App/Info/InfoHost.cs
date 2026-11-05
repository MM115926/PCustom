using System.IO;
using PCustom.App.Diagnostics;
using PCustom.App.Dock;
using PCustom.Core.Settings;

namespace PCustom.App.Info;

/// <summary>Creates or removes the floating info panel to match the settings; measures only while it is on.</summary>
internal sealed class InfoHost
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private InfoWindow? _window;
    private bool _holdingNet;

    public InfoHost(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
    }

    private InfoSettings Info => _settings.Info;

    public void Apply()
    {
        var on = Info.Enabled && (Info.NetStats || Info.Weather);
        var net = on && Info.NetStats;
        if (net && !_holdingNet) NetStats.Hold();
        else if (!net && _holdingNet) NetStats.Release();
        _holdingNet = net;
        WeatherNow.SetEnabled(on && Info.Weather);
        if (on && _window is null)
        {
            _window = new InfoWindow(Info, _settings.Cards, Save);
            _window.Show();
            Log.Info("info: on");
        }
        else if (!on && _window is not null)
        {
            _window.Close();
            _window = null;
            Log.Info("info: off");
        }
        _window?.Apply();
    }

    public void Stop()
    {
        _window?.Close();
        _window = null;
        if (_holdingNet) NetStats.Release();
        _holdingNet = false;
        WeatherNow.SetEnabled(false);
    }

    private void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("info: settings save", ex);
        }
    }
}
