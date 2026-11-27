using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Threading;

namespace ByteOracle.Desktop.Services;

/// <summary>Bottom-right toasts using Avalonia's notification manager (styled in Themes/Controls.axaml).</summary>
internal sealed class WindowNotifier : INotifier
{
    private WindowNotificationManager? _manager;

    public void Attach(TopLevel topLevel) =>
        _manager = new WindowNotificationManager(topLevel)
        {
            Position = NotificationPosition.BottomRight,
            MaxItems = 3,
        };

    public void Success(string title, string message) => Show(title, message, NotificationType.Success);

    public void Info(string title, string message) => Show(title, message, NotificationType.Information);

    public void Error(string title, string message) => Show(title, message, NotificationType.Error);

    private void Show(string title, string message, NotificationType type) =>
        Dispatcher.UIThread.Post(() => _manager?.Show(new Notification(title, message, type, TimeSpan.FromSeconds(4))));
}
