using Avalonia.Threading;
using ByteOracle.Application.Settings;
using ByteOracle.Application.Vault;

namespace ByteOracle.Desktop.Services;

/// <summary>
/// Locks the vault after a period without keyboard or pointer input. The timeout is a vault
/// setting (encrypted), read on every unlock.
/// </summary>
public sealed class AutoLockService : IDisposable
{
    private readonly IVaultService _vault;
    private readonly IVaultSettings _settings;
    private readonly EditSessions _sessions;
    private readonly DispatcherTimer _timer;
    private DateTime _lastInputUtc = DateTime.UtcNow;

    public AutoLockService(IVaultService vault, IVaultSettings settings, EditSessions sessions)
    {
        _vault = vault;
        _settings = settings;
        _sessions = sessions;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += (_, _) => Check();
        _vault.StateChanged += OnVaultStateChanged;
    }

    /// <summary>Minutes of inactivity before locking; 0 = disabled.</summary>
    public int TimeoutMinutes { get; private set; }

    /// <summary>Time left before auto-lock, or <c>null</c> when auto-lock is off.</summary>
    public TimeSpan? Remaining => TimeoutMinutes > 0
        ? TimeSpan.FromMinutes(TimeoutMinutes) - (DateTime.UtcNow - _lastInputUtc)
        : null;

    public void RegisterActivity() => _lastInputUtc = DateTime.UtcNow;

    public async Task SetTimeoutAsync(int minutes)
    {
        TimeoutMinutes = Math.Max(0, minutes);
        await _settings.SetAsync(VaultSettingKeys.AutoLockMinutes, TimeoutMinutes);
        RegisterActivity();
    }

    private async Task LockAsync()
    {
        try
        {
            await _sessions.FlushAllAsync();
        }
        finally
        {
            _vault.Lock();
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _vault.StateChanged -= OnVaultStateChanged;
    }

    private void OnVaultStateChanged(object? sender, VaultState state) =>
        Dispatcher.UIThread.Post(async () =>
        {
            if (state == VaultState.Unlocked)
            {
                TimeoutMinutes = await _settings.GetAsync(VaultSettingKeys.AutoLockMinutes);
                RegisterActivity();
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        });

    private void Check()
    {
        if (TimeoutMinutes > 0 && _vault.State == VaultState.Unlocked &&
            DateTime.UtcNow - _lastInputUtc >= TimeSpan.FromMinutes(TimeoutMinutes))
        {
            _timer.Stop();
            _ = LockAsync();
        }
    }
}
