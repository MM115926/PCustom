using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using PCustom.App.Diagnostics;
using Windows.ApplicationModel;

namespace PCustom.App.Shell;

/// <summary>
/// Starts PCustom with Windows. The package's startup task alone runs a minute or two after
/// logon (Windows launches those last); a Task Scheduler logon task starts it a few seconds
/// after logon instead. The startup task stays on as a fallback: a second copy exits at once.
/// </summary>
internal static class StartupRegistration
{
    private const string TaskId = "PCustomStartup";
    private const string ScheduledTaskName = "PCustom";

    public static async Task ApplyAsync(bool enabled)
    {
        if (AppPackage.IsPackaged)
        {
            try
            {
                var task = await StartupTask.GetAsync(TaskId);
                if (enabled && task.State == StartupTaskState.Disabled) await task.RequestEnableAsync();
                else if (!enabled && task.State == StartupTaskState.Enabled) task.Disable();
                Log.Info($"startup task state={task.State}");
            }
            catch (Exception ex)
            {
                Log.Error("startup task", ex);
            }
        }
        await Task.Run(() => SetLogonTask(enabled));
    }

    private static void SetLogonTask(bool enabled)
    {
        // Packaged, the app alias is the way in; a per-user install is started from its own exe.
        var alias = AppPackage.IsPackaged
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "PCustom.exe")
            : Environment.ProcessPath ?? "";
        if (!enabled)
        {
            Schtasks($"/Delete /TN \"{ScheduledTaskName}\" /F", quietFailure: true);
            return;
        }
        if (!File.Exists(alias))
        {
            Log.Info("startup: no app alias, logon task not created");
            return;
        }
        var file = Path.Combine(Path.GetTempPath(), "pcustom-logon-task.xml");
        try
        {
            // Task Scheduler wants the definition as UTF-16.
            File.WriteAllText(file, TaskXml(WindowsIdentity.GetCurrent().Name, alias), Encoding.Unicode);
            Schtasks($"/Create /TN \"{ScheduledTaskName}\" /XML \"{file}\" /F", quietFailure: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("startup: logon task file", ex);
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
            }
        }
    }

    private static void Schtasks(string arguments, bool quietFailure)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            if (process is null) return;
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit(10_000);
            if (process.ExitCode == 0) Log.Info($"startup: logon task {(arguments.StartsWith("/Delete") ? "removed" : "set")}");
            else if (!quietFailure) Log.Info($"startup: schtasks failed ({process.ExitCode})");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("startup: schtasks", ex);
        }
    }

    // At logon of this user only, 3 s after it (the shell is up by then), no time limit, also on battery.
    private static string TaskXml(string user, string exe)
    {
        var u = SecurityElement.Escape(user);
        var x = SecurityElement.Escape(exe);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Starts PCustom when you sign in.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{u}</UserId><Delay>PT3S</Delay></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{u}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author"><Exec><Command>{x}</Command></Exec></Actions>
            </Task>
            """;
    }
}
