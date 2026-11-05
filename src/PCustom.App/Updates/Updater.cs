using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Settings;
using PCustom.Core.Updates;

namespace PCustom.App.Updates;

internal enum UpdateState { Idle, Checking, UpToDate, Downloading, Ready, Failed }

/// <summary>
/// Looks for a newer release on GitHub, downloads this edition's installer in the background and
/// runs it when PCustom closes. The repository may be private: then only a signed-in GitHub CLI
/// (gh) on this PC can read it.
/// </summary>
internal sealed class Updater
{
    private const string Repo = "MM115926/PCustom";
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Every = TimeSpan.FromHours(12);
    private static readonly TimeSpan GhTimeout = TimeSpan.FromMinutes(5);
    private static readonly HttpClient Http = CreateClient();

    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly DispatcherTimer _timer = new();
    private bool _busy;

    public Updater(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        Current = this;
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = Every;
            if (_settings.Updates.Auto) await CheckAsync(manual: false);
        };
    }

    public static Updater? Current { get; private set; }

    public event Action? Changed;

    public UpdateState State { get; private set; }

    public string Message { get; private set; } = "";

    /// <summary>The downloaded installer waiting for PCustom to close.</summary>
    public string? ReadyInstaller { get; private set; }

    public static string InstalledText => Installed.ToString(3);

    private static Version Installed
    {
        get
        {
            try
            {
                var v = Windows.ApplicationModel.Package.Current.Id.Version;
                return new Version(v.Major, v.Minor, v.Build, v.Revision);
            }
            catch (InvalidOperationException)
            {
                return typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
            }
        }
    }

    private static string AssetName => Edition.Lite ? "PCustomSetup-Lite.exe" : "PCustomSetup.exe";

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCustom", "updates");

    public void Start()
    {
        _timer.Interval = FirstCheck;
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public async Task CheckAsync(bool manual)
    {
        if (_busy || State == UpdateState.Ready) return;
        _busy = true;
        try
        {
            Set(UpdateState.Checking, "Buscando actualizaciones…");
            var (release, viaGh) = await LatestAsync();
            _settings.Updates.LastCheck = DateTime.UtcNow;
            Save();
            if (release is null)
            {
                Set(UpdateState.Failed, "No se pudo consultar GitHub. El repositorio es privado: hace falta GitHub CLI (gh) con la sesión iniciada en este PC.");
                return;
            }
            if (!ReleaseVersion.IsNewer(release.Tag, Installed))
            {
                Set(UpdateState.UpToDate, $"Tienes la última versión ({InstalledText}).");
                return;
            }
            Log.Info($"update: {release.Tag} available (installed {InstalledText})");
            Set(UpdateState.Downloading, $"Descargando {release.Tag}…");
            var file = await DownloadAsync(release, viaGh);
            if (file is null)
            {
                Set(UpdateState.Failed, $"Hay una versión nueva ({release.Tag}) pero no se pudo descargar.");
                return;
            }
            ReadyInstaller = file;
            Set(UpdateState.Ready, $"{release.Tag} descargada. Se instalará al cerrar PCustom.");
            PCustom.App.Alarms.AlarmNotice.ShowToast("Actualización de PCustom lista",
                $"La versión {release.Tag} se instalará cuando cierres PCustom.", null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or TaskCanceledException)
        {
            Log.Error("update: check", ex);
            Set(UpdateState.Failed, "No se pudo buscar la actualización ahora; se reintentará más tarde.");
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Runs the downloaded installer, which updates PCustom and opens it again. Called on the way out.</summary>
    public void InstallOnExit()
    {
        if (ReadyInstaller is not { } file || !File.Exists(file)) return;
        try
        {
            Process.Start(new ProcessStartInfo(file, "--update") { UseShellExecute = true });
            Log.Info("update: installer started");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("update: installer", ex);
        }
    }

    private sealed record Release(string Tag, string? DownloadUrl);

    private async Task<(Release? Release, bool ViaGh)> LatestAsync()
    {
        using (var response = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest"))
        {
            if (response.IsSuccessStatusCode) return (Parse(await response.Content.ReadAsStringAsync()), false);
            if (response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
                response.EnsureSuccessStatusCode();
        }
        var json = await GhAsync($"api repos/{Repo}/releases/latest", null);
        return (json is null ? null : Parse(json), true);
    }

    private static Release? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("tag_name", out var tag) || tag.GetString() is not { } name) return null;
        string? url = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
                if (a.TryGetProperty("name", out var n) && n.GetString() == AssetName && a.TryGetProperty("browser_download_url", out var u))
                    url = u.GetString();
        return new Release(name, url);
    }

    private async Task<string?> DownloadAsync(Release release, bool viaGh)
    {
        var dir = Path.Combine(Folder, SafeName(release.Tag));
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, AssetName);
        if (File.Exists(target) && new FileInfo(target).Length > 0) return target;
        foreach (var old in Directory.GetDirectories(Folder).Where(d => !string.Equals(d, dir, StringComparison.OrdinalIgnoreCase)))
            TryDelete(old);

        if (!viaGh && release.DownloadUrl is { } url)
        {
            var part = target + ".part";
            using (var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync();
                await using var sink = File.Create(part);
                await source.CopyToAsync(sink);
            }
            File.Move(part, target, overwrite: true);
            return target;
        }
        await GhAsync($"release download {SafeName(release.Tag)} --repo {Repo} --pattern {AssetName} --dir \"{dir}\" --clobber", dir);
        return File.Exists(target) ? target : null;
    }

    // The GitHub CLI, if installed and signed in; null when it is missing or fails.
    private static async Task<string?> GhAsync(string arguments, string? workingDirectory)
    {
        var start = new ProcessStartInfo("gh", arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
        };
        try
        {
            using var process = Process.Start(start);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(GhTimeout);
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode == 0) return await output;
            Log.Info($"update: gh exit {process.ExitCode}: {(await error).Split('\n')[0]}");
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Log.Info("update: gh not installed");
            return null;
        }
        catch (OperationCanceledException)
        {
            Log.Info("update: gh timed out");
            return null;
        }
    }

    private void Set(UpdateState state, string message)
    {
        State = state;
        Message = message;
        Log.Info($"update: {state}");
        Changed?.Invoke();
    }

    private void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("update: settings save", ex);
        }
    }

    private static string SafeName(string tag) => string.Concat(tag.Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_'));

    private static void TryDelete(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PCustom-Updater");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
