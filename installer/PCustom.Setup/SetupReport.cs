using System.Diagnostics.Eventing.Reader;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;

namespace PCustom.Setup;

/// <summary>
/// When Windows refuses the package, writes what is needed to tell why to a text file on the
/// desktop: the error, whether the extracted package is intact, and the deployment service's own
/// errors from the event log (they name the real cause; the error text alone often does not).
/// </summary>
internal static class SetupReport
{
    private const string DeploymentLog = "Microsoft-Windows-AppXDeploymentServer/Operational";

    public static string? Write(string msix, int? code, string text, DateTime since)
    {
        var report = new StringBuilder();
        report.AppendLine($"PCustom setup {typeof(SetupReport).Assembly.GetName().Version} · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        report.AppendLine($"Windows {Environment.OSVersion.Version} · {RuntimeInformation.OSArchitecture}");
        report.AppendLine($"Error 0x{code ?? 0:X8}");
        report.AppendLine(text.Trim());
        report.AppendLine();
        report.AppendLine($"Package: {msix}");
        report.AppendLine(Integrity(msix));
        report.AppendLine();
        report.AppendLine("Deployment service errors:");
        report.AppendLine(DeploymentErrors(since));

        foreach (var folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.GetTempPath() })
        {
            try
            {
                var path = Path.Combine(folder, "PCustom-instalacion.txt");
                File.WriteAllText(path, report.ToString());
                return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }
        return null;
    }

    // The expected hash is the one of the package embedded at build time.
    private static string Integrity(string msix)
    {
        try
        {
            using var embedded = typeof(SetupReport).Assembly.GetManifestResourceStream("PCustom.msix");
            var expected = embedded is null ? "?" : Convert.ToHexString(SHA256.HashData(embedded));
            using var file = File.OpenRead(msix);
            var actual = Convert.ToHexString(SHA256.HashData(file));
            return $"Size {new FileInfo(msix).Length:N0} bytes · SHA-256 {(actual == expected ? "matches" : $"DIFFERS (file {actual}, embedded {expected})")}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not read it: {ex.Message}";
        }
    }

    private static string DeploymentErrors(DateTime since)
    {
        try
        {
            var ms = Math.Max(1000, (long)(DateTime.Now - since).TotalMilliseconds + 60_000);
            var query = new EventLogQuery(DeploymentLog, PathType.LogName,
                $"*[System[(Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= {ms}]]]")
            {
                ReverseDirection = true,
            };
            using var reader = new EventLogReader(query);
            var lines = new StringBuilder();
            for (var i = 0; i < 25 && reader.ReadEvent() is { } record; i++)
            {
                using (record)
                    lines.AppendLine($"[{record.TimeCreated:HH:mm:ss}] {record.Id}: {Describe(record)}");
            }
            return lines.Length == 0 ? "(none)" : lines.ToString();
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
        {
            return $"Could not read the event log: {ex.Message}";
        }
    }

    private static string Describe(EventRecord record)
    {
        try
        {
            return record.FormatDescription()?.Trim() ?? "(no description)";
        }
        catch (EventLogException)
        {
            return "(no description)";
        }
    }
}
