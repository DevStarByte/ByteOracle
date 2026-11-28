using System.Security.Cryptography;
using Avalonia.Headless.XUnit;
using ByteOracle.Application.Records;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;
using static ByteOracle.Desktop.Tests.DocumentsTests;

namespace ByteOracle.Desktop.Tests;

/// <summary>If the vault's database is replaced or damaged underneath the app, autosave reports it instead of crashing.</summary>
public sealed class SaveFailureTests
{
    [AvaloniaFact]
    public async Task A_database_replaced_on_disk_fails_the_save_without_crashing()
    {
        using var services = App.ConfigureServices(new FilePlatform(), new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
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
        var folder = Path.Combine(TestEnvironment.Home, "replaced-" + Guid.NewGuid().ToString("N"));
        await vault.CreateAsync(folder, "Replaced", "correct horse battery staple");
        Pump();

        var entities = services.GetRequiredService<IEntityService>();
        var type = (await entities.ListTypesAsync())[0];
        var hale = await entities.CreateAsync(new EntityInput("Viktor Hale", "", type.Id, Sensitivity.Internal, [], "", ""));
        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(hale.Id);
        Pump();

        // Something else overwrites the database file (as a regenerated demo vault did).
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        await File.WriteAllBytesAsync(Path.Combine(folder, "byteoracle.db"), RandomNumberGenerator.GetBytes(64 * 1024));

        page.Detail!.Summary = "Edited after the file was replaced";
        await page.Detail.FlushAsync();

        Assert.Equal(SaveState.Failed, page.Detail.SaveState);
        Assert.Equal(Loc.Get("Record.StorageError"), page.Detail.ErrorMessage);
        Assert.Equal("Edited after the file was replaced", page.Detail.Summary); // the edit is still there

        vault.Lock(); // locking still works
        Pump();
        Assert.IsType<LockViewModel>(main.Content);
        window.Close();
    }
}
