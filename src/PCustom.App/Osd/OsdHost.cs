using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Shell;

namespace PCustom.App.Osd;

/// <summary>The bottom-centre indicators: volume and lock keys.</summary>
internal sealed class OsdHost
{
    private readonly AudioWatcher _audio;
    private readonly VolumeOsd _volume;
    private readonly LockKeyOsd _locks = new();
    private readonly LockKeyHook _hook;

    public OsdHost(Dispatcher ui)
    {
        _audio = new AudioWatcher(ui);
        _volume = new VolumeOsd(_audio);
        _audio.Changed += _volume.Changed;
        _hook = new LockKeyHook(ui, (vk, on) =>
        {
            Log.Info($"lock key: {LockKeys.Name(vk)} {(on ? "on" : "off")}");
            _locks.Present(LockKeys.Name(vk)!, on);
        });
    }

    public void Start()
    {
        _audio.Start();
        _hook.Start();
    }

    public void Stop()
    {
        _hook.Dispose();
        _audio.Dispose();
        _volume.Close();
        _locks.Close();
    }
}
