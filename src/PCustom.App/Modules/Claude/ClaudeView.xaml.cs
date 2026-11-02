using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCustom.App.Launcher;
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

    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    public void ShowUsage(UsageSummary usage)
    {
        Show(TodayTokens, TodaySessions, usage.Today);
        Show(WeekTokens, WeekSessions, usage.Week);
        Show(TotalTokens, TotalSessions, usage.Total);
        TopProject.Visibility = usage.TopProjectToday is null ? Visibility.Collapsed : Visibility.Visible;
        TopProject.Text = $"Más usado hoy: {usage.TopProjectToday}";
    }

    public void ShowLimits(ClaudeLimits? limits, DateTimeOffset now)
    {
        Show(FiveHourBar, FiveHourText, FiveHourReset, limits?.FiveHour, now, weekly: false);
        Show(WeekLimitBar, WeekLimitText, WeekLimitReset, limits?.Week, now, weekly: true);
        LimitsNote.Text = limits switch
        {
            null => "Los límites aparecen cuando Claude Code responda (los pasa a su barra de estado).",
            { FiveHour: null, Week: null } => "Claude Code no ha pasado límites: solo existen con una suscripción de Claude.",
            _ when now - limits.Updated > TimeSpan.FromMinutes(10) =>
                $"Datos de la última respuesta de Claude Code, {RelativeTime.Format(limits.Updated, now)}.",
            _ => "",
        };
        LimitsNote.Visibility = LimitsNote.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void Show(TextBlock tokens, TextBlock sessions, UsagePeriod period)
    {
        tokens.Text = $"{ClaudeUsage.FormatTokens(period.Tokens, Es)} tokens";
        sessions.Text = period.Sessions == 1 ? "1 sesión" : $"{period.Sessions} sesiones";
    }

    private static void Show(ProgressBar bar, TextBlock text, TextBlock reset, LimitWindow? window, DateTimeOffset now,
        bool weekly)
    {
        if (window is null)
        {
            bar.Value = 0;
            text.Text = "—";
            reset.Visibility = Visibility.Collapsed;
            return;
        }
        var left = window.LeftPercent(now);
        bar.Value = left;
        bar.Foreground = ClaudeUsageReader.LeftBrush(left);
        text.Text = string.Format(Es, "queda {0:0} %", left);
        reset.Visibility = window.ResetsAt is { } r && r > now ? Visibility.Visible : Visibility.Collapsed;
        if (window.ResetsAt is { } at && at > now)
        {
            var local = at.ToLocalTime();
            reset.Text = weekly && local.Date != now.ToLocalTime().Date
                ? $"Se renueva el {local.ToString("dddd", Es)} a las {local:HH:mm}"
                : $"Se renueva a las {local:HH:mm}";
        }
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
