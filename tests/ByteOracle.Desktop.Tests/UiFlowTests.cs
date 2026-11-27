using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using ByteOracle.Domain.Relationships;
using ByteOracle.Infrastructure.Crypto;
using ByteOracle.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ByteOracle.Desktop.Tests;

/// <summary>
/// Drives the real views headlessly through create → recovery key → shell → lock → unlock,
/// and saves a screenshot of each screen (set BYTEORACLE_SCREENSHOTS to choose the folder).
/// </summary>
public sealed class UiFlowTests
{
    private const string Password = "correct horse battery staple";

    private static readonly string ShotDir =
        Environment.GetEnvironmentVariable("BYTEORACLE_SCREENSHOTS") is { Length: > 0 } dir ? dir : Path.Combine(TestEnvironment.Home, "screenshots");

    [AvaloniaFact]
    public async Task Full_vault_lifecycle_through_the_ui()
    {
        var platform = new FakePlatform();
        using var services = App.ConfigureServices(platform, new FakeNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        Loc.Instance.Culture = CultureInfo.GetCultureInfo("en");

        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>())
        {
            DataContext = main,
            Width = 1440,
            Height = 900,
        };
        window.Show();

        // Welcome
        var lockVm = Assert.IsType<LockViewModel>(main.Content);
        Assert.True(lockVm.IsWelcome);
        Snap(window, "01-welcome");

        // Create
        lockVm.ShowCreateCommand.Execute(null);
        lockVm.VaultName = "Operation Nightfall";
        lockVm.ParentFolder = Path.Combine(TestEnvironment.Home, "vaults");
        lockVm.Password = Password;
        lockVm.ConfirmPassword = Password;
        Assert.True(lockVm.IsCreate);
        Assert.True(lockVm.Strength >= PasswordStrength.Fair);
        Snap(window, "02-create");

        await lockVm.CreateCommand.ExecuteAsync(null);
        Pump();
        Assert.Null(lockVm.ErrorMessage);
        Assert.True(lockVm.IsRecoveryKey);
        Assert.IsType<LockViewModel>(main.Content); // shell must wait until the key is acknowledged
        Assert.False(lockVm.FinishCreationCommand.CanExecute(null));
        Snap(window, "03-recovery-key");

        lockVm.RecoveryKeyStored = true;
        lockVm.FinishCreationCommand.Execute(null);
        Pump();

        // Shell + dashboard
        var shell = Assert.IsType<ShellViewModel>(main.Content);
        var dashboard = Assert.IsType<DashboardViewModel>(shell.CurrentPage);
        await dashboard.ActivateAsync();
        Pump();
        Assert.Equal(4, dashboard.Stats.Count);
        Assert.Contains(dashboard.Activity, a => a.Action == Loc.Get("Activity.VaultCreated"));
        Assert.Equal(6, dashboard.EntityTypes.Count);
        Assert.Equal(6, dashboard.CoreTypes.Count);
        Assert.Equal(14, dashboard.ActivityBars.Count);
        Assert.True(dashboard.ActivityTotal >= 1);
        Snap(window, "04-dashboard");

        // Populate the vault and confirm the core reflects real records.
        await SeedAsync(services.GetRequiredService<IVaultDatabase>());
        await dashboard.ActivateAsync();
        Pump();
        Assert.Equal(9, dashboard.Stats[1].Value);
        Assert.Equal(9, dashboard.CoreSatellites.Count);
        Assert.Equal(4, dashboard.CoreTypes.Single(t => t.Key == "person").Count);
        Snap(window, "04b-dashboard-populated");

        // Command palette
        shell.Palette.Open();
        shell.Palette.Query = "set";
        Pump();
        Assert.Single(shell.Palette.Results);
        shell.Palette.Query = string.Empty;
        Pump();
        Snap(window, "05-palette");
        shell.Palette.RunCommand.Execute(shell.Palette.Results.First(r => r.Icon == "settings"));
        Pump();

        // Settings, English and German
        Assert.IsType<SettingsViewModel>(shell.CurrentPage);
        Snap(window, "06-settings");
        Loc.Instance.Culture = CultureInfo.GetCultureInfo("de");
        Pump();
        Assert.Equal("Einstellungen", shell.SelectedNav!.Title);
        Snap(window, "07-settings-de");
        Loc.Instance.Culture = CultureInfo.GetCultureInfo("en");

        shell.Navigate("Graph");
        Pump();
        Snap(window, "08-placeholder");

        // Lock → unlock screen for the remembered vault
        shell.LockCommand.Execute(null);
        Pump();
        var unlockVm = Assert.IsType<LockViewModel>(main.Content);
        Assert.True(unlockVm.IsUnlock);
        Assert.Equal("Operation Nightfall", unlockVm.SelectedVault?.Name);

        unlockVm.Password = "definitely wrong";
        await unlockVm.UnlockCommand.ExecuteAsync(null);
        Pump();
        Assert.Equal(Loc.Get("Lock.Error.Credentials"), unlockVm.ErrorMessage);
        Snap(window, "09-unlock-error");

        unlockVm.Password = Password;
        await unlockVm.UnlockCommand.ExecuteAsync(null);
        Pump();
        Assert.IsType<ShellViewModel>(main.Content);

        window.Close();
        services.GetRequiredService<IVaultService>().Lock();
    }

    private static async Task SeedAsync(IVaultDatabase database)
    {
        await using var db = database.CreateContext();
        var types = await db.EntityTypes.ToDictionaryAsync(t => t.Key);
        var seed = new (string Title, string Type)[]
        {
            ("Jane Doe", "person"), ("Viktor Hale", "person"), ("Mara Lindqvist", "person"), ("Unknown courier", "person"),
            ("Helix Logistics", "company"), ("Northgate Holdings", "company"),
            ("Pier 41 warehouse", "location"), ("Blue Lantern", "group"), ("Operation Nightfall", "project"),
        };
        var number = 1;
        var created = new List<Entity>();
        foreach (var (title, type) in seed)
        {
            var entity = new Entity(title, types[type].Id);
            entity.AssignRefCode(new RefCode(RefCode.EntityPrefix, 2026, number++));
            created.Add(entity);
            db.Entities.Add(entity);
        }

        var worksFor = await db.RelationshipTypes.SingleAsync(t => t.Key == "works_for");
        db.Relationships.Add(new Relationship(created[0].Id, created[4].Id, worksFor.Id));
        await db.SaveChangesAsync();
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Snap(MainWindow window, string name)
    {
        Pump();
        Directory.CreateDirectory(ShotDir);
        using var frame = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
        frame?.Save(Path.Combine(ShotDir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    private sealed class FakeNotifier : INotifier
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

    private sealed class FakePlatform : IPlatformServices
    {
        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

        public Task CopySensitiveAsync(string text, TimeSpan clearAfter) => Task.CompletedTask;
    }
}
