using System.Diagnostics;
using System.IO.Compression;
using System.Xml.Linq;
using Microsoft.Win32;

namespace PCustom.Setup;

/// <summary>
/// PCustom installed as plain files in the user's own folder: nothing here needs administrator
/// rights. It is what the setup does when Windows does not yet trust the package's signature
/// (trusting it is the one step that needs an administrator). The package is a zip, so its files
/// are taken from it; it has no package identity, so it cannot read other apps' notifications.
/// </summary>
internal static class PerUserInstall
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PCustom";
    private const string SetupCopy = "PCustomSetup.exe";
    private static readonly string[] PackageOnly = ["AppxManifest.xml", "AppxBlockMap.xml", "AppxSignature.p7x", "[Content_Types].xml"];

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PCustom");

    private static string ExePath => Path.Combine(Folder, "PCustom.App.exe");

    private static string StartMenuLink => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "PCustom.lnk");

    public static bool IsInstalled => File.Exists(ExePath);

    public static void Install(string msix, Action<string, int> report)
    {
        report("Copiando PCustom…", 35);
        StopRunning();
        string version;
        using (var zip = ZipFile.OpenRead(msix))
        {
            version = ReadVersion(zip);
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
            Directory.CreateDirectory(Folder);
            var root = Path.GetFullPath(Folder) + Path.DirectorySeparatorChar;
            var done = 0;
            var files = zip.Entries.Where(e => e.Name.Length > 0 && !PackageOnly.Contains(e.FullName)).ToList();
            foreach (var entry in files)
            {
                // Package entry names are URL-encoded; the path check keeps a hostile name inside the folder.
                var target = Path.GetFullPath(Path.Combine(Folder, Uri.UnescapeDataString(entry.FullName)));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
                report("Copiando PCustom…", 35 + ++done * 50 / files.Count);
            }
        }

        report("Creando accesos…", 88);
        File.Copy(Environment.ProcessPath!, Path.Combine(Folder, SetupCopy), overwrite: true);
        CreateShortcut();
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "PCustom");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "PCustom");
        key.SetValue("InstallLocation", Folder);
        key.SetValue("DisplayIcon", ExePath);
        key.SetValue("UninstallString", $"\"{Path.Combine(Folder, SetupCopy)}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    // Only the copy in this folder: a packaged PCustom running elsewhere is not ours to close.
    private static void StopRunning()
    {
        foreach (var p in Process.GetProcessesByName("PCustom.App"))
        {
            try
            {
                if (p.MainModule?.FileName is { } path && path.StartsWith(Folder, StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        }
    }

    public static void Start() => Process.Start(new ProcessStartInfo(ExePath) { UseShellExecute = true, WorkingDirectory = Folder });

    /// <summary>Takes this install away: the files, the shortcut, the uninstall entry and the logon task. Settings stay.</summary>
    /// <returns>True when the folder still holds this very exe: call <see cref="DeleteFolderAfterExit"/> as the last step.</returns>
    public static bool Remove()
    {
        StopRunning();
        // The packaged PCustom keeps a logon task of the same name; only delete the one that starts this folder's exe.
        if (RunSchtasks("/Query /TN PCustom /XML") is { } xml && xml.Contains(Folder, StringComparison.OrdinalIgnoreCase))
            RunSchtasks("/Delete /TN PCustom /F");
        Program.TryDelete(StartMenuLink);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        if (!Directory.Exists(Folder)) return false;

        var self = Environment.ProcessPath;
        if (self is null || !self.StartsWith(Folder, StringComparison.OrdinalIgnoreCase))
        {
            Directory.Delete(Folder, recursive: true);
            return false;
        }
        // This exe is the copy inside the folder and cannot delete itself: everything else goes now.
        foreach (var file in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories))
            if (!string.Equals(file, self, StringComparison.OrdinalIgnoreCase)) Program.TryDelete(file);
        foreach (var dir in Directory.GetDirectories(Folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try
            {
                Directory.Delete(dir);
            }
            catch (IOException)
            {
            }
        }
        return true;
    }

    public static void DeleteFolderAfterExit() =>
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{Folder}\"")
        {
            UseShellExecute = false, CreateNoWindow = true,
        });

    private static string? RunSchtasks(string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            process.StandardError.ReadToEnd();
            process.WaitForExit(10_000);
            return process.ExitCode == 0 ? output.Result : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string ReadVersion(ZipArchive zip)
    {
        var entry = zip.GetEntry("AppxManifest.xml");
        if (entry is null) return "";
        using var stream = entry.Open();
        var identity = XDocument.Load(stream).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Identity");
        return identity?.Attribute("Version")?.Value ?? "";
    }

    private static void CreateShortcut()
    {
        var shell = Type.GetTypeFromProgID("WScript.Shell");
        if (shell is null) return;
        dynamic wsh = Activator.CreateInstance(shell)!;
        dynamic link = wsh.CreateShortcut(StartMenuLink);
        link.TargetPath = ExePath;
        link.WorkingDirectory = Folder;
        link.Description = "PCustom";
        link.Save();
    }
}
