using System.Windows;
using PCustom.App.Diagnostics;
using PCustom.Core.Modules;
using PCustom.Core.Settings;

namespace PCustom.App.Modules;

public sealed class ModuleHost
{
    private readonly List<IWidgetModule> _modules;
    private readonly HashSet<string> _running = new();

    public ModuleHost(IEnumerable<IWidgetModule> modules)
    {
        _modules = modules.ToList();
        foreach (var m in _modules) Signals.Add(m);
    }

    public ModuleSignalAggregator Signals { get; } = new();
    public IReadOnlyList<IWidgetModule> Modules => _modules;

    /// <summary>Starts/stops modules to match settings; returns enabled views in display order.</summary>
    public IReadOnlyList<FrameworkElement> Apply(AppSettings settings)
    {
        var views = new List<FrameworkElement>();
        foreach (var m in _modules)
        {
            var on = settings.IsModuleEnabled(m.Id);
            if (on && _running.Add(m.Id)) Guard(m, "start", m.Start);
            if (!on && _running.Remove(m.Id)) Guard(m, "stop", m.Stop);
            Signals.SetEnabled(m.Id, on);
            if (on) views.Add(m.View);
        }
        return views;
    }

    public void StopAll()
    {
        foreach (var m in _modules.Where(m => _running.Contains(m.Id))) Guard(m, "stop", m.Stop);
        _running.Clear();
    }

    private static void Guard(IWidgetModule m, string action, Action call)
    {
        try { call(); }
        catch (Exception ex) { Log.Error($"module {m.Id} {action}", ex); }
    }
}
