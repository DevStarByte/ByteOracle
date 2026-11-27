using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.Views;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;

namespace ByteOracle.Desktop.Tests;

/// <summary>Removing vaults from the list and deleting them permanently, from the lock screen and from Settings.</summary>
public sealed class VaultManagementTests
{
    private const string Password = "correct horse battery staple";

    private static readonly string ShotDir =
        Environment.GetEnvironmentVariable("BYTEORACLE_SCREENSHOTS") is { Length: > 0 } dir ? dir : Path.Combine(TestEnvironment.Home, "screenshots");

    [AvaloniaFact]
    public async Task Remove_from_list_and_delete_vaults()
    {
        using var services = App.ConfigureServices(new NullPlatform(), new NullNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        settings.Data.RecentVaults.Clear();
        var vault = services.GetRequiredService<IVaultService>();
        var root = Path.Combine(TestEnvironment.Home, "manage-" + Guid.NewGuid().ToString("N"));

        // Three vaults in the recent list.
        foreach (var name in new[] { "Keep", "Forget", "Delete me" })
        {
            var created = await vault.CreateAsync(Path.Combine(root, name), name, Password);
            settings.RememberVault(created.Vault.FolderPath, name);
            vault.Lock();
        }

        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main,
            Width = 1440,
            Height = 900,
        };
        window.Show();
        Pump();
        var lockVm = Assert.IsType<LockViewModel>(main.Content);
        Assert.Equal(3, lockVm.RecentVaults.Count);

        // Remove from list: gone from the list, files untouched.
        var forget = lockVm.RecentVaults.Single(v => v.Name == "Forget");
        lockVm.ForgetRecentCommand.Execute(forget);
        Assert.DoesNotContain(lockVm.RecentVaults, v => v.Name == "Forget");
        Assert.True(vault.IsVault(forget.Path));

        // Delete: needs confirmation and the right password.
        var target = lockVm.RecentVaults.Single(v => v.Name == "Delete me");
        lockVm.RequestDeleteCommand.Execute(target);
        Pump();
        Assert.True(lockVm.IsDelete);
        Assert.False(lockVm.DeleteVaultCommand.CanExecute(null));
        lockVm.DeleteConfirmed = true;
        lockVm.Password = "not the password";
        await lockVm.DeleteVaultCommand.ExecuteAsync(null);
        Pump();
        Assert.Equal(Loc.Get("Lock.Error.Credentials"), lockVm.ErrorMessage);
        Assert.True(vault.IsVault(target.Path));
        Snap(window, "16-delete-vault");

        lockVm.Password = Password;
        await lockVm.DeleteVaultCommand.ExecuteAsync(null);
        Pump();
        Assert.True(lockVm.IsWelcome);
        Assert.False(Directory.Exists(target.Path));
        Assert.Equal(["Keep"], lockVm.RecentVaults.Select(v => v.Name));
        Assert.DoesNotContain(settings.Data.RecentVaults, v => v.Path == target.Path);
        Snap(window, "17-after-delete");

        // From Settings: locks the open vault and lands on the delete step for it.
        var keep = lockVm.RecentVaults.Single();
        lockVm.SelectRecentCommand.Execute(keep);
        lockVm.Password = Password;
        await lockVm.UnlockCommand.ExecuteAsync(null);
        Pump();
        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Settings");
        var settingsPage = Assert.IsType<SettingsViewModel>(shell.CurrentPage);
        await settingsPage.DeleteVaultCommand.ExecuteAsync(null);
        Pump();
        Assert.Equal(VaultState.Locked, vault.State);
        var next = Assert.IsType<LockViewModel>(main.Content);
        Assert.True(next.IsDelete);
        Assert.Equal(keep.Path, next.SelectedVault?.Path);
        Assert.True(vault.IsVault(keep.Path)); // nothing deleted without the password

        window.Close();
    }

    private static void Pump()
    {
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Snap(MainWindow window, string name)
    {
        Pump();
        Directory.CreateDirectory(ShotDir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(ShotDir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    private sealed class NullPlatform : IPlatformServices
    {
        public Task<string?> PickFolderAsync(string title, string? startFolder = null) => Task.FromResult<string?>(null);

        public Task CopySensitiveAsync(string text, TimeSpan clearAfter) => Task.CompletedTask;
    }

    private sealed class NullNotifier : INotifier
    {
        public void Success(string title, string message)
        {
        }

        public void Info(string title, string message)
        {
        }

        public void Error(string title, string message)
        {
        }
    }
}
