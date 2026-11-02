using PCustom.Core.Modules;

namespace PCustom.Tests;

public class ModuleSignalAggregatorTests
{
    private sealed class FakeModule : IModuleSignals
    {
        public FakeModule(string id) => Id = id;
        public string Id { get; }
        public bool HasPending { get; private set; }
        public event EventHandler? PendingChanged;
        public event EventHandler? Pulse;
        public void SetPending(bool v) { HasPending = v; PendingChanged?.Invoke(this, EventArgs.Empty); }
        public void DoPulse() => Pulse?.Invoke(this, EventArgs.Empty);
    }

    [Fact]
    public void Pending_ids_list_enabled_pending_modules_in_order()
    {
        var agg = new ModuleSignalAggregator();
        var wa = new FakeModule("whatsapp");
        var ig = new FakeModule("instagram");
        var off = new FakeModule("off");
        agg.Add(wa);
        agg.Add(ig);
        agg.Add(off);
        agg.SetEnabled("whatsapp", true);
        agg.SetEnabled("instagram", true);
        Assert.Empty(agg.PendingIds);
        ig.SetPending(true);
        off.SetPending(true);
        wa.SetPending(true);
        Assert.Equal(new[] { "whatsapp", "instagram" }, agg.PendingIds);
    }

    [Fact]
    public void Pending_only_counts_enabled_modules()
    {
        var agg = new ModuleSignalAggregator();
        var a = new FakeModule("a");
        agg.Add(a);
        a.SetPending(true);
        Assert.False(agg.HasPending);
        agg.SetEnabled("a", true);
        Assert.True(agg.HasPending);
    }

    [Fact]
    public void Pulse_forwarded_only_when_enabled()
    {
        var agg = new ModuleSignalAggregator();
        var a = new FakeModule("a");
        agg.Add(a);
        var pulses = 0;
        agg.Pulse += (_, _) => pulses++;
        a.DoPulse();
        agg.SetEnabled("a", true);
        a.DoPulse();
        Assert.Equal(1, pulses);
    }

    [Fact]
    public void Disabling_raises_pending_changed()
    {
        var agg = new ModuleSignalAggregator();
        var a = new FakeModule("a");
        agg.Add(a);
        agg.SetEnabled("a", true);
        var raised = 0;
        agg.PendingChanged += (_, _) => raised++;
        agg.SetEnabled("a", false);
        agg.SetEnabled("a", false);
        Assert.Equal(1, raised);
    }
}
