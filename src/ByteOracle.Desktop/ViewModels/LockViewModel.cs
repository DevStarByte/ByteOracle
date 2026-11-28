using System.Collections.ObjectModel;
using System.Globalization;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ByteOracle.Desktop.ViewModels;

public enum LockStep
{
    Welcome,
    Unlock,
    Create,
    RecoveryKey,
    Recover,
    Delete,
}

/// <summary>One line of the lock screen's start-up log. Every line states a real fact about this install.</summary>
public sealed record BootLine(string Text, string Status, bool IsHighlight);

public sealed record RecentVaultItem(string Name, string Path, DateTime LastOpenedUtc, bool Exists)
{
    public string LastOpenedDisplay => LastOpenedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}

/// <summary>Lock screen: choose, create, unlock or recover a vault.</summary>
public sealed partial class LockViewModel : ViewModelBase
{
    private readonly IVaultService _vault;
    private readonly AppSettings _settings;
    private readonly IPlatformServices _platform;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(IsUnlock), nameof(IsCreate), nameof(IsRecoveryKey), nameof(IsRecover), nameof(IsDelete))]
    private LockStep _step = LockStep.Welcome;

    [ObservableProperty]
    private RecentVaultItem? _selectedVault;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _confirmPassword = string.Empty;

    [ObservableProperty]
    private string _vaultName = string.Empty;

    [ObservableProperty]
    private string _parentFolder = AppPaths.DefaultVaultParent;

    [ObservableProperty]
    private string _recoveryKeyInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecoveryKeyDisplay))]
    private string _generatedRecoveryKey = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FinishCreationCommand))]
    private bool _recoveryKeyStored;

    [ObservableProperty]
    private bool _revealPassword;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UnlockCommand), nameof(CreateCommand), nameof(RecoverCommand), nameof(DeleteVaultCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _recoveryKeyCopied;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteVaultCommand))]
    private bool _deleteConfirmed;

    private readonly INotifier _notifier;

    public LockViewModel(IVaultService vault, AppSettings settings, IPlatformServices platform, INotifier notifier, LockScreenIntent intent)
    {
        _vault = vault;
        _settings = settings;
        _platform = platform;
        _notifier = notifier;
        ReloadRecent();
        _ = RunBootSequenceAsync();
        if (intent.TakeDeleteRequest() is { } deletePath && RecentVaults.FirstOrDefault(v => v.Path == deletePath) is { } toDelete)
        {
            SelectedVault = toDelete;
            Step = LockStep.Delete;
        }
        else if (RecentVaults.FirstOrDefault(v => v.Exists) is { } last)
        {
            SelectedVault = last;
            Step = LockStep.Unlock;
        }
    }

    /// <summary>Raised when the user leaves the lock screen after creating a vault.</summary>
    public event EventHandler? Completed;

    /// <summary>True while the freshly created vault's recovery key is on screen.</summary>
    public bool HoldOnUnlock { get; private set; }

    public ObservableCollection<RecentVaultItem> RecentVaults { get; } = [];

    public ObservableCollection<BootLine> BootLog { get; } = [];

    [ObservableProperty]
    private bool _bootComplete;

    public bool HasRecentVaults => RecentVaults.Count > 0;

    public bool IsWelcome => Step == LockStep.Welcome;

    public bool IsUnlock => Step == LockStep.Unlock;

    public bool IsCreate => Step == LockStep.Create;

    public bool IsRecoveryKey => Step == LockStep.RecoveryKey;

    public bool IsRecover => Step == LockStep.Recover;

    public bool IsDelete => Step == LockStep.Delete;

    public char PasswordChar => RevealPassword ? '\0' : '•';

    public string TargetFolder => Path.Combine(ParentFolder, SanitizeFolderName(VaultName));

    public PasswordStrength Strength => PasswordPolicy.Evaluate(Password);

    public string StrengthLabel => Loc.Get($"Strength.{Strength}");

    /// <summary>0–4 filled segments for the strength meter.</summary>
    public int StrengthLevel => (int)Strength;

    /// <summary>Recovery key laid out as three rows of three groups for easier transcription.</summary>
    public string RecoveryKeyDisplay => string.Join(
        Environment.NewLine,
        GeneratedRecoveryKey.Split('-').Chunk(3).Select(row => string.Join("  ", row)));

    public string AppVersion => typeof(LockViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    partial void OnPasswordChanged(string value)
    {
        ErrorMessage = null;
        OnPropertyChanged(nameof(Strength));
        OnPropertyChanged(nameof(StrengthLabel));
        OnPropertyChanged(nameof(StrengthLevel));
    }

    partial void OnRevealPasswordChanged(bool value) => OnPropertyChanged(nameof(PasswordChar));

    partial void OnVaultNameChanged(string value) => OnPropertyChanged(nameof(TargetFolder));

    partial void OnParentFolderChanged(string value) => OnPropertyChanged(nameof(TargetFolder));

    partial void OnStepChanged(LockStep value)
    {
        ErrorMessage = null;
        RevealPassword = false;
        Password = string.Empty;
        ConfirmPassword = string.Empty;
        RecoveryKeyInput = string.Empty;
        DeleteConfirmed = false;
    }

    [RelayCommand]
    private void ShowWelcome() => Step = LockStep.Welcome;

    [RelayCommand]
    private void ShowCreate()
    {
        VaultName = string.Empty;
        ParentFolder = AppPaths.DefaultVaultParent;
        Step = LockStep.Create;
    }

    [RelayCommand]
    private void ShowRecover() => Step = LockStep.Recover;

    [RelayCommand]
    private void BackToUnlock() => Step = SelectedVault is null ? LockStep.Welcome : LockStep.Unlock;

    [RelayCommand]
    private void SelectRecent(RecentVaultItem item)
    {
        if (!item.Exists)
        {
            ErrorMessage = Loc.Get("Lock.Error.Missing");
            return;
        }

        SelectedVault = item;
        Step = LockStep.Unlock;
    }

    /// <summary>Hides a vault from the recent list. Its files are not touched.</summary>
    [RelayCommand]
    private void ForgetRecent(RecentVaultItem item)
    {
        _settings.ForgetVault(item.Path);
        ReloadRecent();
        if (SelectedVault?.Path == item.Path)
        {
            SelectedVault = null;
            Step = LockStep.Welcome;
        }

        _notifier.Info(Loc.Get("Lock.Removed"), item.Name);
    }

    [RelayCommand]
    private void RequestDelete(RecentVaultItem item)
    {
        if (!item.Exists)
        {
            ForgetRecent(item);
            return;
        }

        SelectedVault = item;
        Step = LockStep.Delete;
    }

    private bool CanDelete() => DeleteConfirmed && !IsBusy;

    /// <summary>Permanently deletes the selected vault after password verification.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteVaultAsync()
    {
        if (SelectedVault is not { } target || string.IsNullOrEmpty(Password))
        {
            ErrorMessage = Loc.Get("Lock.Delete.PasswordRequired");
            return;
        }

        var folderRemoved = false;
        await RunAsync(async () =>
        {
            folderRemoved = await _vault.DeleteAsync(target.Path, Password);
            _settings.ForgetVault(target.Path);
            SelectedVault = null;
            ReloadRecent();
            Step = LockStep.Welcome;
            _notifier.Success(Loc.Get("Lock.Delete.Done"), folderRemoved ? target.Name : Loc.Format("Lock.Delete.DoneFolderKept", target.Path));
        });
    }

    [RelayCommand]
    private async Task OpenExistingAsync()
    {
        var folder = await _platform.PickFolderAsync(Loc.Get("Lock.OpenVault"), AppPaths.DefaultVaultParent);
        if (folder is null)
        {
            return;
        }

        if (!_vault.IsVault(folder))
        {
            ErrorMessage = Loc.Get("Lock.Error.NotAVault");
            return;
        }

        try
        {
            var info = _vault.Inspect(folder);
            SelectedVault = new RecentVaultItem(info.Name, info.FolderPath, DateTime.UtcNow, true);
            Step = LockStep.Unlock;
        }
        catch (VaultException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task BrowseParentAsync()
    {
        var folder = await _platform.PickFolderAsync(Loc.Get("Lock.Create.Location"), ParentFolder);
        if (folder is not null)
        {
            ParentFolder = folder;
        }
    }

    private bool CanSubmit() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task UnlockAsync()
    {
        if (SelectedVault is null || string.IsNullOrEmpty(Password))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _vault.UnlockAsync(SelectedVault.Path, Password);
            _settings.RememberVault(SelectedVault.Path, _vault.Current?.Name ?? SelectedVault.Name);
        });
    }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task CreateAsync()
    {
        if (string.IsNullOrWhiteSpace(VaultName))
        {
            ErrorMessage = Loc.Get("Lock.Create.NameRequired");
            return;
        }

        if (!PasswordPolicy.IsAcceptable(Password))
        {
            ErrorMessage = Loc.Get("Lock.Create.TooShort");
            return;
        }

        if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
        {
            ErrorMessage = Loc.Get("Lock.Create.Mismatch");
            return;
        }

        await RunAsync(async () =>
        {
            HoldOnUnlock = true;
            try
            {
                var result = await _vault.CreateAsync(TargetFolder, VaultName, Password);
                _settings.RememberVault(result.Vault.FolderPath, result.Vault.Name);
                Step = LockStep.RecoveryKey;
                GeneratedRecoveryKey = result.RecoveryKey;
                RecoveryKeyStored = false;
            }
            catch
            {
                HoldOnUnlock = false;
                throw;
            }
        });
    }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task RecoverAsync()
    {
        if (SelectedVault is null)
        {
            return;
        }

        if (!PasswordPolicy.IsAcceptable(Password))
        {
            ErrorMessage = Loc.Get("Lock.Create.TooShort");
            return;
        }

        if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
        {
            ErrorMessage = Loc.Get("Lock.Create.Mismatch");
            return;
        }

        await RunAsync(() => _vault.RecoverAsync(SelectedVault.Path, RecoveryKeyInput, Password));
    }

    [RelayCommand]
    private async Task CopyRecoveryKeyAsync()
    {
        await _platform.CopySensitiveAsync(GeneratedRecoveryKey, TimeSpan.FromSeconds(60));
        RecoveryKeyCopied = true;
        _notifier.Info(Loc.Get("Notify.CopiedTitle"), Loc.Get("Notify.CopiedBody"));
    }

    [RelayCommand(CanExecute = nameof(RecoveryKeyStored))]
    private void FinishCreation()
    {
        GeneratedRecoveryKey = string.Empty;
        HoldOnUnlock = false;
        Completed?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunAsync(Func<Task> action)
    {
        ErrorMessage = null;
        IsBusy = true;
        try
        {
            await action();
            Password = string.Empty;
            ConfirmPassword = string.Empty;
        }
        catch (InvalidCredentialsException)
        {
            ErrorMessage = Loc.Get("Lock.Error.Credentials");
        }
        catch (VaultNotFoundException)
        {
            ErrorMessage = Loc.Get("Lock.Error.Missing");
        }
        catch (VaultInUseException)
        {
            ErrorMessage = Loc.Get("Lock.Error.InUse");
        }
        catch (VaultException ex)
        {
            ErrorMessage = ex.Message;
        }
        catch (IOException ex)
        {
            ErrorMessage = ex.Message;
        }
        catch (UnauthorizedAccessException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Prints the start-up log line by line (instantly when motion is reduced).</summary>
    private async Task RunBootSequenceAsync()
    {
        var lines = new[]
        {
            new BootLine("argon2id key derivation", "ready", false),
            new BootLine("aes-256-gcm key wrapping", "ready", false),
            new BootLine("sqlcipher 4 storage engine", "ready", false),
            new BootLine("network access", "none", true),
            new BootLine("known vaults", RecentVaults.Count(v => v.Exists).ToString(CultureInfo.InvariantCulture), false),
        };

        foreach (var line in lines)
        {
            if (!MotionPreference.Reduced)
            {
                await Task.Delay(140);
            }

            BootLog.Add(line);
        }

        BootComplete = true;
    }

    private void ReloadRecent()
    {
        RecentVaults.Clear();
        foreach (var v in _settings.Data.RecentVaults)
        {
            RecentVaults.Add(new RecentVaultItem(v.Name, v.Path, v.LastOpenedUtc, _vault.IsVault(v.Path)));
        }

        OnPropertyChanged(nameof(HasRecentVaults));
    }

    private static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Select(c => invalid.Contains(c) ? '-' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "Vault" : cleaned;
    }
}
