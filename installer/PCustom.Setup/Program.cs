using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Windows.Management.Deployment;

namespace PCustom.Setup;

/// <summary>
/// Installs (or updates) PCustom from the package carried inside this exe: trusts its signing
/// certificate (one administrator prompt, only the first time), installs the package for the
/// current user, then starts it. Settings survive an update: the package identity stays the same.
/// </summary>
internal static class Program
{
    private const int MinBuild = 19041;
    private const string PackageName = "PCustom";

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new SetupForm(update: args.Contains("--update")));
    }

    /// <summary>Runs the steps, reporting each one; the message is shown to the user on failure.</summary>
    public static async Task InstallAsync(IProgress<(string Step, int Percent)> progress)
    {
        if (Environment.OSVersion.Version.Build < MinBuild)
            throw new SetupException("PCustom necesita Windows 10 (versión 2004) o Windows 11.");

        progress.Report(("Comprobando la firma…", 5));
        var cer = Extract("PCustom.cer");
        using (var certificate = X509CertificateLoader.LoadCertificateFromFile(cer))
        {
            if (!IsTrusted(certificate))
            {
                progress.Report(("Confiando en la firma de PCustom (pide permiso)…", 10));
                TrustAsAdministrator(cer);
                if (!IsTrusted(certificate))
                    throw new SetupException("No se pudo confiar en la firma de PCustom, así que Windows no dejaría instalarlo.");
            }
        }

        progress.Report(("Preparando PCustom…", 20));
        var msix = Extract("PCustom.msix");
        var manager = new PackageManager();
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
        TryDelete(msix);
        TryDelete(cer);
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

    // Only the certificate step needs an administrator; the package itself installs for the user.
    private static void TrustAsAdministrator(string cer)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("certutil.exe", $"-addstore TrustedPeople \"{cer}\"")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            });
            process?.WaitForExit();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new SetupException("Hace falta aceptar el permiso de administrador para instalar PCustom.");
        }
    }

    private static void Stop(string process)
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

    private static void TryDelete(string path)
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
