using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using ByteOracle.Application.Vault;

namespace ByteOracle.Desktop.Services;

/// <summary>
/// Ctrl+C in a terminal, <c>kill</c>, logout or a closed terminal (SIGINT, SIGTERM, SIGHUP, SIGQUIT) close the
/// window the normal way, so pending autosaves are written and the vault is locked. If the UI does not finish
/// within a few seconds, the vault is locked directly and the process exits. (A hard kill, SIGKILL, cannot be
/// intercepted; keys then vanish with the process and leftover decrypted copies are wiped on the next start.)
/// </summary>
public sealed class ExitSignals : IDisposable
{
    private static readonly TimeSpan GracePeriod = TimeSpan.FromSeconds(5);
    private readonly List<PosixSignalRegistration> _registrations = [];

    private ExitSignals()
    {
    }

    public static ExitSignals Register(Window window, IVaultService vault)
    {
        var signals = new ExitSignals();
        foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT })
        {
            try
            {
                signals._registrations.Add(PosixSignalRegistration.Create(signal, context =>
                {
                    context.Cancel = true; // we exit ourselves, after locking
                    Dispatcher.UIThread.Post(window.Close);
                    _ = Task.Delay(GracePeriod).ContinueWith(_ =>
                    {
                        vault.Lock();
                        Environment.Exit(0);
                    }, TaskScheduler.Default);
                }));
            }
            catch (PlatformNotSupportedException)
            {
                // Not every signal exists on every OS (e.g. SIGQUIT on Windows).
            }
        }

        return signals;
    }

    public void Dispose()
    {
        foreach (var registration in _registrations)
        {
            registration.Dispose();
        }

        _registrations.Clear();
    }
}
