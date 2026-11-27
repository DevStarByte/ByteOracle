namespace ByteOracle.Desktop.Services;

/// <summary>Transient in-app notifications (bottom-right toasts).</summary>
public interface INotifier
{
    void Success(string title, string message);

    void Info(string title, string message);

    void Error(string title, string message);
}
