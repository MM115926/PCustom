using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCustom.App.Modules.Chat;

public sealed record MessageVm(uint Id, string Body, string TimeText);

/// <summary>One chat's pending messages, newest first.</summary>
public sealed record ChatGroupVm(string Title, string Initial, Brush AvatarBrush, IReadOnlyList<MessageVm> Messages)
{
    public int Count => Messages.Count;
    public bool IsStack => Count > 1;
    public Visibility StackVisibility => IsStack ? Visibility.Visible : Visibility.Collapsed;
    public string TimeText => Messages[0].TimeText;
    public string Preview => Messages[0].Body;
    public string DismissTip => IsStack ? $"Quitar los {Count} mensajes" : "Quitar mensaje";
}

public partial class ChatView : UserControl
{
    private readonly string _name;
    private readonly string _settingsUri;

    /// <param name="hint">Link shown with an empty list, for when the app's toasts never arrive.</param>
    /// <param name="settingsUri">What that link opens.</param>
    public ChatView(string name, Brush dot, string hint, string settingsUri)
    {
        InitializeComponent();
        _name = name;
        _settingsUri = settingsUri;
        Header.Text = name;
        Dot.Fill = dot;
        HintButton.Content = hint;
    }

    public event EventHandler? MessageClicked;

    public void ShowAccessError()
    {
        AccessPanel.Visibility = Visibility.Visible;
        if (!PCustom.App.Shell.AppPackage.IsPackaged)
        {
            AccessText.Text = "Esta instalación (sin administrador) no puede leer las notificaciones de Windows.";
            AccessButton.Visibility = Visibility.Collapsed;
        }
        EmptyPanel.Visibility = Visibility.Collapsed;
        MessageList.ItemsSource = null;
        Header.Text = _name;
    }

    public void Render(IReadOnlyList<ChatGroupVm> chats)
    {
        AccessPanel.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = chats.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MessageList.ItemsSource = chats;
        var total = chats.Sum(c => c.Count);
        Header.Text = total == 0 ? _name : $"{_name} · {total}";
    }

    public event EventHandler<IReadOnlyList<uint>>? MessagesDismissed;

    private void OnMessageClick(object sender, RoutedEventArgs e) => MessageClicked?.Invoke(this, EventArgs.Empty);

    // Sits inside the row button: handled, so the row does not open the app too.
    private void OnDismissClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is MessageVm vm) MessagesDismissed?.Invoke(this, new[] { vm.Id });
    }

    private void OnDismissGroupClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is ChatGroupVm chat)
            MessagesDismissed?.Invoke(this, chat.Messages.Select(m => m.Id).ToList());
    }

    private void OnOpenPrivacySettings(object sender, RoutedEventArgs e) => Open("ms-settings:privacy-notifications");

    private void OnOpenNotificationSettings(object sender, RoutedEventArgs e) => Open(_settingsUri);

    private static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
}
