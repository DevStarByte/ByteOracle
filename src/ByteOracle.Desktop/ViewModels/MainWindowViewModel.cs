using Avalonia.Threading;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace ByteOracle.Desktop.ViewModels;

/// <summary>Switches between the lock screen and the application shell as the vault locks and unlocks.</summary>
public sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly IServiceProvider _services;
    private readonly IVaultService _vault;
    private readonly INotifier _notifier;
    private bool _disposed;

    [ObservableProperty]
    private ViewModelBase _content;

    public MainWindowViewModel(IServiceProvider services, IVaultService vault, INotifier notifier)
    {
        _services = services;
        _vault = vault;
        _notifier = notifier;
        _content = CreateLock();
        _vault.StateChanged += OnVaultStateChangedAnyThread;
    }

    /// <summary>
    /// Locks the vault as the app goes away: keys are wiped, decrypted copies deleted, playback stopped.
    /// Safe to call more than once and from any exit path.
    /// </summary>
    public void LockForExit()
    {
        if (_vault.State == VaultState.Unlocked)
        {
            _vault.Lock();
        }
    }

    /// <summary>Called by the container on shutdown; state changes queued after this are ignored.</summary>
    public void Dispose()
    {
        _disposed = true;
        _vault.StateChanged -= OnVaultStateChangedAnyThread;
        (Content as IDisposable)?.Dispose();
    }

    private void OnVaultStateChangedAnyThread(object? sender, VaultState state) =>
        Dispatcher.UIThread.Post(() => OnVaultStateChanged(state));

    private void OnVaultStateChanged(VaultState state)
    {
        if (_disposed)
        {
            return;
        }

        if (state == VaultState.Locked)
        {
            (Content as IDisposable)?.Dispose();
            Content = CreateLock();
        }
        else if (Content is LockViewModel { HoldOnUnlock: false })
        {
            ShowShell();
        }
    }

    private LockViewModel CreateLock()
    {
        var vm = _services.GetRequiredService<LockViewModel>();
        vm.Completed += (_, _) => ShowShell();
        return vm;
    }

    private void ShowShell()
    {
        if (Content is ShellViewModel || _vault.State != VaultState.Unlocked)
        {
            return;
        }

        var shell = _services.GetRequiredService<ShellViewModel>();
        Content = shell;
        _ = shell.InitializeAsync();
        _notifier.Info(Localization.Loc.Get("Notify.UnlockedTitle"), _vault.Current?.Name ?? string.Empty);
    }
}
