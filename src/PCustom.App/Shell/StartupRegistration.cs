using PCustom.App.Diagnostics;
using Windows.ApplicationModel;

namespace PCustom.App.Shell;

internal static class StartupRegistration
{
    private const string TaskId = "PCustomStartup";

    public static async Task ApplyAsync(bool enabled)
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
}
