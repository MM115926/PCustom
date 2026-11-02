namespace PCustom.Core.Modules;

public interface IModuleSignals
{
    string Id { get; }
    bool HasPending { get; }
    event EventHandler? PendingChanged;
    event EventHandler? Pulse;
}

public sealed class ModuleSignalAggregator
{
    private readonly List<IModuleSignals> _modules = new();
    private readonly HashSet<string> _enabled = new();

    public event EventHandler? PendingChanged;
    public event EventHandler? Pulse;

    public bool HasPending => _modules.Any(m => _enabled.Contains(m.Id) && m.HasPending);

    /// <summary>Enabled modules with pending items, in the order they were added.</summary>
    public IReadOnlyList<string> PendingIds =>
        _modules.Where(m => _enabled.Contains(m.Id) && m.HasPending).Select(m => m.Id).ToList();

    public void Add(IModuleSignals module)
    {
        _modules.Add(module);
        module.PendingChanged += (_, _) =>
        {
            if (_enabled.Contains(module.Id)) PendingChanged?.Invoke(this, EventArgs.Empty);
        };
        module.Pulse += (_, _) =>
        {
            if (_enabled.Contains(module.Id)) Pulse?.Invoke(this, EventArgs.Empty);
        };
    }

    public void SetEnabled(string id, bool enabled)
    {
        var changed = enabled ? _enabled.Add(id) : _enabled.Remove(id);
        if (changed) PendingChanged?.Invoke(this, EventArgs.Empty);
    }
}
