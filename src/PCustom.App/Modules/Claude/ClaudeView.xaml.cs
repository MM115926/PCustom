using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCustom.App.Shell;
using PCustom.Core.Launcher;

namespace PCustom.App.Modules.Claude;

public sealed record WaitingVm(string SessionId, int Pid, string Project, string Detail, string When);

public partial class ClaudeView : UserControl
{
    public ClaudeView(Brush accent)
    {
        InitializeComponent();
        Dot.Fill = accent;
        Section = new Collapsible("claude", HeaderBar, Body, Chevron);
    }

    public Collapsible Section { get; }

    public event Action<WaitingVm>? Open;
    public event Action<WaitingVm>? Dismiss;

    public void Render(IReadOnlyList<WaitingVm> waiting)
    {
        WaitingList.ItemsSource = waiting;
        EmptyText.Visibility = waiting.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Header.Text = waiting.Count == 0 ? "Claude Code" : $"Claude Code · {waiting.Count}";
    }

    private void OnRowClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is WaitingVm vm) Open?.Invoke(vm);
    }

    private void OnDismissClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is WaitingVm vm) Dismiss?.Invoke(vm);
    }
}
