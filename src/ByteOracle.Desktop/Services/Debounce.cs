using Avalonia.Threading;
using ByteOracle.Application.Records;

namespace ByteOracle.Desktop.Services;

/// <summary>
/// Type-ahead and autosave timers. The action runs once after input pauses for the interval.
/// Background refreshes can race with the vault locking or a record being deleted; those
/// outcomes are expected and must never crash the app from inside a timer callback.
/// </summary>
public static class Debounce
{
    public static DispatcherTimer Create(TimeSpan interval, Func<Task> action)
    {
        var timer = new DispatcherTimer { Interval = interval };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                await action();
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                // Vault locked meanwhile, record deleted, or the view went away.
            }
        };
        return timer;
    }

    public static DispatcherTimer Create(int milliseconds, Func<Task> action) => Create(TimeSpan.FromMilliseconds(milliseconds), action);

    /// <summary>
    /// Also storage errors (database replaced, removed or unreadable): a background search or refresh
    /// then simply shows nothing new. Autosave reports these itself, so no edit is lost silently.
    /// </summary>
    private static bool IsExpected(Exception ex) =>
        ex is InvalidOperationException or ObjectDisposedException or OperationCanceledException or RecordNotFoundException
            or System.Data.Common.DbException or IOException;
}
