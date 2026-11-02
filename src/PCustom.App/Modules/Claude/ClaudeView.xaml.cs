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
    public event Action? LimitDismissed;

    public void ShowLimit(LimitAlert? alert, Color color, DateTimeOffset now)
    {
        LimitBanner.Visibility = alert is null ? Visibility.Collapsed : Visibility.Visible;
        if (alert is null) return;
        LimitBanner.BorderBrush = new SolidColorBrush(color);
        LimitBanner.Background = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B));
        var name = alert.Window == "Semana" ? "Límite semanal" : "Límite de 5 horas";
        LimitTitle.Text = $"{name}: {alert.UsedPercent:0} % gastado";
        LimitDetail.Text = alert.ResetsAt is { } at && at > now
            ? (at.ToLocalTime().Date == now.ToLocalTime().Date
                ? $"Se renueva a las {at.ToLocalTime():HH:mm}"
                : $"Se renueva el {at.ToLocalTime().ToString("dddd", Es)} a las {at.ToLocalTime():HH:mm}")
            : "";
        LimitDetail.Visibility = LimitDetail.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static readonly System.Globalization.CultureInfo Es = System.Globalization.CultureInfo.GetCultureInfo("es-ES");

    private void OnLimitDismissClick(object sender, RoutedEventArgs e) => LimitDismissed?.Invoke();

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
