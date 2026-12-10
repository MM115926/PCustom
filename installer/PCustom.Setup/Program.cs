using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Windows.Management.Deployment;

namespace PCustom.Setup;

/// <summary>
/// Installs (or updates) PCustom from the package carried inside this exe, never asking for
/// administrator rights. If Windows already trusts the package's signing certificate (it can only
/// be trusted by an administrator, e.g. through an earlier install) the package is installed for
/// the current user; otherwise PCustom is copied into the user's own folder instead. Settings
/// survive an update either way.
/// </summary>
internal static class Program
{
    private const int MinBuild = 19041;
    private const string PackageName = "PCustom";

    /// <summary>--per-user: copy into the user's folder even when the package could be installed.</summary>
    private static bool ForceFolder;

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        ForceFolder = args.Contains("--per-user");
        if (args.Contains("--uninstall"))
        {
            Uninstall();
            return;
        }
        Application.Run(new SetupForm(update: args.Contains("--update")));
    }

    private static void Uninstall()
    {
        if (MessageBox.Show("¿Quitar PCustom de este PC? Tus ajustes se conservan.", "Quitar PCustom",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            var pending = PerUserInstall.Remove();
            MessageBox.Show("PCustom se ha quitado.", "Quitar PCustom");
            if (pending) PerUserInstall.DeleteFolderAfterExit();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"No se pudo quitar PCustom: {ex.Message}", "Quitar PCustom", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Runs the steps, reporting each one; the message is shown to the user on failure.</summary>
    /// <returns>True when installed as a package (full features), false for the per-user folder.</returns>
    public static async Task<bool> InstallAsync(IProgress<(string Step, int Percent)> progress)
    {
        if (Environment.OSVersion.Version.Build < MinBuild)
            throw new SetupException("PCustom necesita Windows 10 (versión 2004) o Windows 11.");

        progress.Report(("Comprobando la firma…", 5));
        var cer = Extract("PCustom.cer");
        bool trusted;
        using (var certificate = X509CertificateLoader.LoadCertificateFromFile(cer))
            trusted = IsTrusted(certificate);
        TryDelete(cer);

        progress.Report(("Preparando PCustom…", 20));
        var msix = Extract("PCustom.msix");
        var manager = new PackageManager();
        try
        {
            var packaged = manager.FindPackagesForUser(string.Empty).Any(p => p.Id.Name == PackageName);
            if (!trusted || ForceFolder)
            {
                if (packaged && !ForceFolder)
                    throw new SetupException("PCustom ya está instalado como paquete y Windows no confía en esta versión. Quita PCustom desde Configuración › Aplicaciones y vuelve a ejecutar el instalador.");
                await Task.Run(() => PerUserInstall.Install(msix, (step, percent) => progress.Report((step, percent))));
                progress.Report(("Abriendo PCustom…", 95));
                PerUserInstall.Start();
                progress.Report(("PCustom está instalado.", 100));
                return false;
            }

            // A per-user copy left from before would start a second PCustom with Windows.
            if (PerUserInstall.IsInstalled) PerUserInstall.Remove();
            await InstallPackageAsync(manager, msix, progress);
            return true;
        }
        finally
        {
            TryDelete(msix);
        }
    }

    private static async Task InstallPackageAsync(PackageManager manager, string msix, IProgress<(string Step, int Percent)> progress)
    {
        Stop("PCustom.App");
        progress.Report(("Instalando PCustom…", 30));
        var started = DateTime.Now;
        int? code = null;
        string? text = null;
        try
        {
            var operation = manager.AddPackageAsync(new Uri(msix), null, DeploymentOptions.ForceApplicationShutdown);
            operation.Progress = (_, p) => progress.Report(("Instalando PCustom…", 30 + (int)(p.percentage * 0.6)));
            var result = await operation;
            if (!result.IsRegistered) (code, text) = (result.ExtendedErrorCode?.HResult, result.ErrorText);
        }
        catch (COMException ex)
        {
            (code, text) = (ex.HResult, ex.Message);
        }
        if (text is not null)
        {
            var report = SetupReport.Write(msix, code, text, started);
            throw new SetupException($"Windows no pudo instalar PCustom (0x{code ?? 0:X8}): {FirstLine(text)}"
                                     + (report is null ? "" : $"\nDetalles en el Escritorio: {Path.GetFileName(report)}"));
        }

        progress.Report(("Abriendo PCustom…", 95));
        var installed = manager.FindPackagesForUser(string.Empty).FirstOrDefault(p => p.Id.Name == PackageName);
        if (installed is not null)
            Process.Start(new ProcessStartInfo($"shell:AppsFolder\\{installed.Id.FamilyName}!App") { UseShellExecute = true });
        progress.Report(("PCustom está instalado.", 100));
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? text;

    private static bool IsTrusted(X509Certificate2 certificate)
    {
        using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly);
        return store.Certificates.Find(X509FindType.FindByThumbprint, certificate.Thumbprint, false).Count > 0;
    }

    internal static void Stop(string process)
    {
        foreach (var p in Process.GetProcessesByName(process))
        {
            try
            {
                p.Kill();
                p.WaitForExit(5000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        }
    }

    private static string Extract(string resource)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pcustom-setup-{Environment.ProcessId}-{resource}");
        using var input = typeof(Program).Assembly.GetManifestResourceStream(resource)
            ?? throw new SetupException("El instalador está incompleto; vuelve a descargarlo.");
        using var output = File.Create(path);
        input.CopyTo(output);
        return path;
    }

    internal static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}

internal sealed class SetupException(string message) : Exception(message);
