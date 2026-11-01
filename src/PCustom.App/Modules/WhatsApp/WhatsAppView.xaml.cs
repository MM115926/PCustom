using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCustom.App.Modules.WhatsApp;

public sealed record MessageVm(string Title, string Body, string TimeText, string Initial, Brush AvatarBrush);

public partial class WhatsAppView : UserControl
{
    public WhatsAppView() => InitializeComponent();

    public event EventHandler? MessageClicked;

    public void ShowAccessError()
    {
        AccessPanel.Visibility = Visibility.Visible;
        EmptyPanel.Visibility = Visibility.Collapsed;
        MessageList.ItemsSource = null;
        Header.Text = "WhatsApp";
    }

    public void Render(IReadOnlyList<MessageVm> messages)
    {
        AccessPanel.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = messages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MessageList.ItemsSource = messages;
        Header.Text = messages.Count == 0 ? "WhatsApp" : $"WhatsApp · {messages.Count}";
    }

    private void OnMessageClick(object sender, RoutedEventArgs e) => MessageClicked?.Invoke(this, EventArgs.Empty);

    private void OnOpenPrivacySettings(object sender, RoutedEventArgs e) => Open("ms-settings:privacy-notifications");

    private void OnOpenNotificationSettings(object sender, RoutedEventArgs e) => Open("ms-settings:notifications");

    private static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
}
