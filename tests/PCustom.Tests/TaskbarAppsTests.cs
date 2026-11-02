using PCustom.Core.Dock;

namespace PCustom.Tests;

public class TaskbarAppsTests
{
    [Theory]
    [InlineData(null, TaskbarAppsMode.AllTaskbars)]
    [InlineData(0, TaskbarAppsMode.AllTaskbars)]
    [InlineData(1, TaskbarAppsMode.MainAndWhereOpen)]
    [InlineData(2, TaskbarAppsMode.WhereOpen)]
    [InlineData(7, TaskbarAppsMode.AllTaskbars)]
    [InlineData("2", TaskbarAppsMode.AllTaskbars)]
    public void Registry_value_maps_to_mode(object? raw, TaskbarAppsMode expected) =>
        Assert.Equal(expected, TaskbarApps.FromRegistry(raw));

    [Theory]
    [InlineData(TaskbarAppsMode.AllTaskbars, false, false, true)]
    [InlineData(TaskbarAppsMode.MainAndWhereOpen, true, false, true)]
    [InlineData(TaskbarAppsMode.MainAndWhereOpen, false, false, false)]
    [InlineData(TaskbarAppsMode.MainAndWhereOpen, false, true, true)]
    [InlineData(TaskbarAppsMode.WhereOpen, true, false, false)]
    [InlineData(TaskbarAppsMode.WhereOpen, false, true, true)]
    public void Window_shows_on_dock_per_mode(TaskbarAppsMode mode, bool primary, bool onMonitor, bool expected) =>
        Assert.Equal(expected, TaskbarApps.ShowsOn(mode, primary, onMonitor));
}
