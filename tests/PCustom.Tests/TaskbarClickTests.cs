using PCustom.Core.Dock;

namespace PCustom.Tests;

public class TaskbarClickTests
{
    private static WindowInfo W(nint h, bool minimized = false) => new(h, null, @"C:\app.exe", minimized);

    [Fact]
    public void No_windows_launches() =>
        Assert.Equal(ClickActionKind.Launch, TaskbarClick.Decide(Array.Empty<WindowInfo>(), 5).Kind);

    [Fact]
    public void Single_background_window_is_activated() =>
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1), TaskbarClick.Decide(new[] { W(1) }, 99));

    [Fact]
    public void Single_foreground_window_is_minimized() =>
        Assert.Equal(new ClickAction(ClickActionKind.Minimize, 1), TaskbarClick.Decide(new[] { W(1) }, 1));

    [Fact]
    public void Minimized_window_is_activated_even_if_reported_foreground() =>
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1),
            TaskbarClick.Decide(new[] { W(1, minimized: true) }, 1));

    [Fact]
    public void Several_windows_cycle_from_the_foreground_one()
    {
        var ws = new[] { W(1), W(2), W(3) };
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 3), TaskbarClick.Decide(ws, 2));
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1), TaskbarClick.Decide(ws, 3));
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1), TaskbarClick.Decide(ws, 42));
    }
}
