using Avalonia.Headless.XUnit;
using ByteOracle.Application.Records;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;
using static ByteOracle.Desktop.Tests.DocumentsTests;

namespace ByteOracle.Desktop.Tests;

/// <summary>Closing the window saves pending edits, then locks the vault and wipes decrypted copies.</summary>
public sealed class CloseLocksTests
{
    [AvaloniaFact]
    public async Task Closing_the_window_saves_then_locks_and_wipes()
    {
        var platform = new FilePlatform();
        using var services = App.ConfigureServices(platform, new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        settings.Data.RecentVaults.Clear();
        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main, Width = 1280, Height = 800,
        };
        window.Show();
        var vault = services.GetRequiredService<IVaultService>();
        var folder = Path.Combine(TestEnvironment.Home, "close-" + Guid.NewGuid().ToString("N"));
        await vault.CreateAsync(folder, "Close", "correct horse battery staple");
        Pump();

        // A decrypted copy for "open with system app", and an edit still waiting for autosave.
        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Files");
        var docs = Assert.IsType<DocumentsViewModel>(shell.CurrentPage);
        await docs.ActivateAsync();
        await docs.ImportFilesAsync([Picked("note.txt", "secret note"u8.ToArray())]);
        await docs.OpenExternallyCommand.ExecuteAsync(null);
        var temp = services.GetRequiredService<TempFiles>();
        Assert.Equal(1, temp.Count);

        var entities = services.GetRequiredService<IEntityService>();
        var hale = await entities.CreateAsync(new EntityInput("Viktor Hale", "", (await entities.ListTypesAsync())[0].Id, Sensitivity.Internal, [], "", ""));
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(hale.Id);
        page.Detail!.Summary = "typed just before closing";
        Assert.Equal(SaveState.Pending, page.Detail.SaveState);

        window.Close();
        for (var i = 0; i < 50 && vault.State == VaultState.Unlocked; i++)
        {
            await Task.Delay(20);
            Pump();
        }

        Assert.Equal(VaultState.Locked, vault.State);
        Assert.Equal(0, temp.Count);
        Assert.False(File.Exists(platform.Opened!));
        Assert.False(vault.IsInUse(folder));

        // The edit made it to disk before the lock.
        using var reader = App.ConfigureServices(platform, new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var readerVault = reader.GetRequiredService<IVaultService>();
        await readerVault.UnlockAsync(folder, "correct horse battery staple");
        Assert.Equal("typed just before closing", (await reader.GetRequiredService<IEntityService>().GetAsync(hale.Id))!.Summary);
        readerVault.Lock();
    }
}
