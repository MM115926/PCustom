using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;
using PCustom.App.Diagnostics;

namespace PCustom.App.Osd;

/// <summary>
/// The apps using the microphone or the camera right now, shown small under the clock (or in the
/// dock while the clock is off).
/// </summary>
internal static class DeviceUse
{
    public static IReadOnlyList<string> Microphone { get; private set; } = Array.Empty<string>();
    public static IReadOnlyList<string> Camera { get; private set; } = Array.Empty<string>();

    /// <summary>Switched in the settings.</summary>
    public static bool ShowMicrophone { get; private set; } = true;
    public static bool ShowCamera { get; private set; } = true;

    /// <summary>The clock shows the marks; the dock only while there is no clock.</summary>
    public static bool OnClock { get; private set; }

    /// <summary>Raised on the UI thread when what shows changes.</summary>
    public static event Action? Changed;

    /// <summary>Mutes or unmutes the default microphone (set by the indicators; a Ctrl + click on the clock's pill).</summary>
    public static Action? ToggleMicrophone { get; set; }

    public static IReadOnlyList<string> MicrophoneShown => ShowMicrophone ? Microphone : Array.Empty<string>();
    public static IReadOnlyList<string> CameraShown => ShowCamera ? Camera : Array.Empty<string>();

    public static void Configure(bool microphone, bool camera, bool onClock)
    {
        if (ShowMicrophone == microphone && ShowCamera == camera && OnClock == onClock) return;
        (ShowMicrophone, ShowCamera, OnClock) = (microphone, camera, onClock);
        Changed?.Invoke();
    }

    public static void SetMicrophone(IReadOnlyList<string> apps)
    {
        if (apps.SequenceEqual(Microphone)) return;
        Log.Info($"mic: in use by {apps.Count} app(s)");
        Microphone = apps;
        Changed?.Invoke();
    }

    public static void SetCamera(IReadOnlyList<string> apps)
    {
        if (apps.SequenceEqual(Camera)) return;
        Log.Info($"camera: in use by {apps.Count} app(s)");
        Camera = apps;
        Changed?.Invoke();
    }

    /// <summary>"Discord", "Discord +1".</summary>
    public static string Short(IReadOnlyList<string> apps) =>
        apps.Count == 0 ? "" : apps.Count == 1 ? apps[0] : $"{apps[0]} +{apps.Count - 1}";
}

/// <summary>
/// The apps using the webcam, from Windows' privacy records (what the camera icon in the tray
/// reads): an app is using it while its last use has a start and no stop yet.
/// </summary>
internal sealed class CameraWatcher : IDisposable
{
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    public CameraWatcher() => _poll.Tick += (_, _) => Read();

    public void Start()
    {
        _poll.Start();
        Read();
    }

    public void Dispose()
    {
        _poll.Stop();
        DeviceUse.SetCamera(Array.Empty<string>());
    }

    private void Read()
    {
        try
        {
            var apps = new List<string>();
            using var store = Registry.CurrentUser.OpenSubKey(Store);
            if (store is null) return;
            foreach (var name in store.GetSubKeyNames())
            {
                using var key = store.OpenSubKey(name);
                if (key is null) continue;
                if (name == "NonPackaged")
                {
                    foreach (var exe in key.GetSubKeyNames())
                    {
                        using var k = key.OpenSubKey(exe);
                        if (k is not null && InUse(k)) apps.Add(NameOfExe(exe.Replace('#', '\\')));
                    }
                }
                else if (InUse(key))
                {
                    apps.Add(NameOfPackage(name));
                }
            }
            DeviceUse.SetCamera(apps.Distinct(StringComparer.CurrentCultureIgnoreCase).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Error("camera: privacy records", ex);
        }
    }

    private static bool InUse(RegistryKey key) =>
        key.GetValue("LastUsedTimeStart") is long start && start > 0
        && key.GetValue("LastUsedTimeStop") is long stop && stop == 0;

    private string NameOfExe(string path)
    {
        if (_names.TryGetValue(path, out var known)) return known;
        string name;
        try
        {
            var description = File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileDescription : null;
            name = string.IsNullOrWhiteSpace(description) ? Path.GetFileNameWithoutExtension(path) : description.Trim();
        }
        catch (IOException)
        {
            name = Path.GetFileNameWithoutExtension(path);
        }
        _names[path] = name;
        return name;
    }

    // "Microsoft.WindowsCamera_8wekyb3d8bbwe" reads "WindowsCamera"; Teams' is "MSTeams".
    private static string NameOfPackage(string family)
    {
        var name = family.Split('_')[0];
        var dot = name.LastIndexOf('.');
        return dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..] : name;
    }
}
