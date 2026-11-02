using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCustom.App.Modules.Chat;

public sealed record MessageVm(uint Id, string Title, string Body, string TimeText, string Initial, Brush AvatarBrush);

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
        EmptyPanel.Visibility = Visibility.Collapsed;
        MessageList.ItemsSource = null;
        Header.Text = _name;
    }

    public void Render(IReadOnlyList<MessageVm> messages)
    {
        AccessPanel.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = messages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MessageList.ItemsSource = messages;
        Header.Text = messages.Count == 0 ? _name : $"{_name} · {messages.Count}";
    }

    public event EventHandler<uint>? MessageDismissed;

    private void OnMessageClick(object sender, RoutedEventArgs e) => MessageClicked?.Invoke(this, EventArgs.Empty);

    // Sits inside the row button: handled, so the row does not open the app too.
    private void OnDismissClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is MessageVm vm) MessageDismissed?.Invoke(this, vm.Id);
    }

    private void OnOpenPrivacySettings(object sender, RoutedEventArgs e) => Open("ms-settings:privacy-notifications");

    private void OnOpenNotificationSettings(object sender, RoutedEventArgs e) => Open(_settingsUri);

    private static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
}
