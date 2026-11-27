using System.Globalization;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels;

public sealed record LanguageOption(string Code, string Name);

public sealed record AutoLockOption(int Minutes)
{
    public string Label => Minutes == 0 ? Loc.Get("Settings.AutoLock.Off") : Loc.Format("Settings.AutoLock.Minutes", Minutes);
}

public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly IVaultService _vault;
    private readonly AppSettings _appSettings;
    private readonly AutoLockService _autoLock;
    private readonly INotifier _notifications;
    private readonly EditSessions _sessions;
    private readonly LockScreenIntent _lockIntent;
    private bool _loading;

    [ObservableProperty]
    private LanguageOption? _selectedLanguage;

    [ObservableProperty]
    private AutoLockOption? _selectedAutoLock;

    [ObservableProperty]
    private bool _reduceMotion;

    [ObservableProperty]
    private string _currentPassword = string.Empty;

    [ObservableProperty]
    private string _newPassword = string.Empty;

    [ObservableProperty]
    private string _confirmPassword = string.Empty;

    [ObservableProperty]
    private string? _passwordMessage;

    [ObservableProperty]
    private bool _passwordMessageIsError;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangePasswordCommand))]
    private bool _isBusy;

    public SettingsViewModel(IVaultService vault, AppSettings appSettings, AutoLockService autoLock, INotifier notifications, EditSessions sessions, LockScreenIntent lockIntent)
    {
        _vault = vault;
        _appSettings = appSettings;
        _autoLock = autoLock;
        _notifications = notifications;
        _sessions = sessions;
        _lockIntent = lockIntent;
    }

    public IReadOnlyList<LanguageOption> Languages { get; } = [new("en", "English"), new("de", "Deutsch")];

    public IReadOnlyList<AutoLockOption> AutoLockOptions { get; private set; } = CreateAutoLockOptions();

    public string VaultName => _vault.Current?.Name ?? string.Empty;

    public string VaultId => _vault.Current?.VaultId.ToString("D").ToUpperInvariant() ?? string.Empty;

    public string VaultPath => _vault.Current?.FolderPath ?? string.Empty;

    public string VersionLabel => Loc.Format("Settings.Version", typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3));

    public override Task ActivateAsync()
    {
        _loading = true;
        AutoLockOptions = CreateAutoLockOptions();
        OnPropertyChanged(nameof(AutoLockOptions));
        SelectedLanguage = Languages.First(l => l.Code == Loc.Instance.Culture.TwoLetterISOLanguageName);
        SelectedAutoLock = AutoLockOptions.FirstOrDefault(o => o.Minutes == _autoLock.TimeoutMinutes) ?? AutoLockOptions[2];
        ReduceMotion = MotionPreference.Reduced;
        OnPropertyChanged(nameof(VersionLabel));
        _loading = false;
        return Task.CompletedTask;
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        Loc.Instance.Culture = CultureInfo.GetCultureInfo(value.Code);
        _appSettings.Data.Language = value.Code;
        _appSettings.Save();
    }

    partial void OnReduceMotionChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        MotionPreference.Reduced = value;
        _appSettings.Data.ReduceMotion = value;
        _appSettings.Save();
    }

    partial void OnSelectedAutoLockChanged(AutoLockOption? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        _ = _autoLock.SetTimeoutAsync(value.Minutes);
    }

    private bool CanChangePassword() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanChangePassword))]
    private async Task ChangePasswordAsync()
    {
        PasswordMessage = null;
        if (!PasswordPolicy.IsAcceptable(NewPassword))
        {
            ShowPasswordError(Loc.Get("Lock.Create.TooShort"));
            return;
        }

        if (!string.Equals(NewPassword, ConfirmPassword, StringComparison.Ordinal))
        {
            ShowPasswordError(Loc.Get("Lock.Create.Mismatch"));
            return;
        }

        IsBusy = true;
        try
        {
            await _vault.ChangePasswordAsync(CurrentPassword, NewPassword);
            CurrentPassword = NewPassword = ConfirmPassword = string.Empty;
            PasswordMessageIsError = false;
            PasswordMessage = Loc.Get("Settings.PasswordChanged");
            _notifications.Success(Loc.Get("Settings.PasswordChanged"), Loc.Get("Notify.PasswordChangedBody"));
        }
        catch (InvalidCredentialsException)
        {
            ShowPasswordError(Loc.Get("Lock.Error.Credentials"));
        }
        catch (VaultException ex)
        {
            ShowPasswordError(ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Saves pending edits, locks the vault and opens the lock screen's delete step for it.
    /// Deleting still requires the password there, so nothing is removed by this click alone.
    /// </summary>
    [RelayCommand]
    private async Task DeleteVaultAsync()
    {
        if (_vault.Current is not { } current)
        {
            return;
        }

        await _sessions.FlushAllAsync();
        _appSettings.RememberVault(current.FolderPath, current.Name);
        _lockIntent.DeleteVaultPath = current.FolderPath;
        _vault.Lock();
    }

    private void ShowPasswordError(string message)
    {
        PasswordMessageIsError = true;
        PasswordMessage = message;
    }

    private static List<AutoLockOption> CreateAutoLockOptions() => [new(0), new(5), new(10), new(15), new(30), new(60)];
}
