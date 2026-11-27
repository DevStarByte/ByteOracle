using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.Views;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Application.Records;
using ByteOracle.Editor.Model;
using TextRun = ByteOracle.Editor.Model.TextRun;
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
        settings.Data.RecentVaults.Clear(); // other tests share this test-only settings folder
        Loc.Instance.Culture = CultureInfo.GetCultureInfo("en");

        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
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

        await Phase1RecordsAsync(window, shell, services);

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

    /// <summary>Dossiers, entities, search, palette, quick access and delete-with-confirmation.</summary>
    private static async Task Phase1RecordsAsync(MainWindow window, ShellViewModel shell, IServiceProvider services)
    {
        // --- Dossier: create, edit, autosave
        shell.Navigate("Dossiers");
        var dossiers = Assert.IsType<DossiersViewModel>(shell.CurrentPage);
        await dossiers.ActivateAsync();
        await dossiers.CreateCommand.ExecuteAsync(null);
        Pump();
        var detail = Assert.IsType<DossierDetailViewModel>(dossiers.Detail);
        detail.Title = "Harbour smuggling network";
        detail.Summary = "Container fraud through Pier 41, linked to Northgate Holdings.";
        detail.Status = detail.Statuses.Single(s => s.Value == DossierStatus.Active);
        detail.Sensitivity = detail.Sensitivities.Single(s => s.Value == Sensitivity.Confidential);
        detail.NewTag = "smuggling";
        detail.AddTagCommand.Execute(null);
        detail.NewTag = "Köln";
        detail.AddTagCommand.Execute(null);
        detail.NewCategoryName = "Organised crime";
        await detail.CreateCategoryCommand.ExecuteAsync(null);
        detail.Document = new EditorDocument(
        [
            Block.Create(BlockType.Heading2, new TextRun("Findings", [])),
            Block.Create(BlockType.Paragraph, new TextRun("Shipments are relabelled at the ", []), new TextRun("customs warehouse", [new Mark(Mark.Bold)]), new TextRun(" before dawn.", [])),
            Block.Create(BlockType.CheckItem, new TextRun("Obtain manifest copies", [])),
            Block.Create(BlockType.BulletItem, new TextRun("Vessel: MV Aurora", [])),
        ]);
        Assert.Equal(SaveState.Pending, detail.SaveState);
        await dossiers.FlushAsync();
        Pump();
        Assert.Equal(SaveState.Saved, detail.SaveState);

        var stored = await services.GetRequiredService<IDossierService>().GetAsync(detail.Id);
        Assert.Equal("Harbour smuggling network", stored!.Title);
        Assert.Equal(DossierStatus.Active, stored.Status);
        Assert.Equal(["Köln", "smuggling"], stored.Tags.Select(t => t.Name));
        Assert.Contains("customs warehouse", EditorDocumentSerializer.ToPlainText(EditorDocumentSerializer.Deserialize(stored.ContentJson)), StringComparison.Ordinal);
        Assert.Equal("Harbour smuggling network", dossiers.Rows.Single(r => r.Id == detail.Id).Item.Title);

        await dossiers.TogglePinCommand.ExecuteAsync(null);
        await dossiers.CreateCommand.ExecuteAsync(null);
        dossiers.Detail!.Title = "Payment trail";
        await dossiers.FlushAsync();
        await dossiers.OpenAsync(detail.Id);
        var reopened = dossiers.Detail!;
        var phantom = new List<string>();
        reopened.PropertyChanged += (_, e) => phantom.Add(e.PropertyName ?? "?");
        Pump();
        Snap(window, "10-dossiers");
        Assert.True(!phantom.Contains(nameof(RecordDetailViewModel.SaveState)), "Phantom edit: " + string.Join(", ", phantom));
        var header = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<ByteOracle.Desktop.Views.Records.RecordHeader>().Single();
        var saveText = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(header).OfType<Avalonia.Controls.TextBlock>().Single(t => t.Name == "SaveText").Text;
        Assert.True(ReferenceEquals(header.Record, reopened), $"Header shows another record: {header.Record?.Title} / {header.Record?.SaveState}");
        Assert.Equal(reopened.SaveLabel, saveText);
        Assert.Equal(SaveState.Saved, reopened.SaveState);

        // --- Entity
        shell.Navigate("Entities");
        var entities = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await entities.ActivateAsync();
        Pump();
        var dossierCount = entities.Filters[0].Count;
        await entities.CreateCommand.ExecuteAsync(null);
        var person = Assert.IsType<EntityDetailViewModel>(entities.Detail);
        person.Title = "Mara Lindqvist";
        person.Summary = "Logistics manager at Helix; signs the night manifests.";
        await entities.FlushAsync();
        Pump();
        Assert.Equal(dossierCount + 1, entities.Filters[0].Count);
        Snap(window, "11-entities");

        // --- Full-text search (accent-insensitive, prefix) and opening a result
        shell.Navigate("Search");
        var search = Assert.IsType<SearchViewModel>(shell.CurrentPage);
        search.Query = "koln warehou";
        await search.ActivateAsync();
        Pump();
        var hit = Assert.Single(search.Results);
        Assert.Equal(detail.Id, hit.Hit.Id);
        search.Query = "manifest";
        await search.ActivateAsync();
        Pump();
        Assert.Equal(2, search.Results.Count);
        Snap(window, "12-search");

        await search.OpenCommand.ExecuteAsync(search.Results.First(r => r.Hit.Kind == Domain.Objects.ObjectKind.Entity));
        Pump();
        Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        Assert.Equal("Mara Lindqvist", entities.Detail?.Title);

        // --- Command palette finds records
        shell.Palette.Open();
        shell.Palette.Query = "harbour";
        await Task.Delay(250);
        Pump();
        Assert.Contains(shell.Palette.Results, r => r.Title == "Harbour smuggling network" && r.Hint == detail.RefCode);
        Snap(window, "13-palette-records");
        shell.Palette.CloseCommand.Execute(null);

        // --- Dashboard quick access opens the pinned dossier
        shell.Navigate("Dashboard");
        var dashboard = Assert.IsType<DashboardViewModel>(shell.CurrentPage);
        await dashboard.ActivateAsync();
        Pump();
        Assert.True(dashboard.QuickAccess[0].IsPinned);
        Snap(window, "14-dashboard-quick");
        await dashboard.OpenDossierCommand.ExecuteAsync(dashboard.QuickAccess[0]);
        Pump();
        Assert.Equal(detail.Id, dossiers.Detail?.Id);

        // --- Delete asks first; cancel keeps the record, confirm removes it
        var dialogs = services.GetRequiredService<DialogService>();
        var cancelled = dossiers.DeleteCommand.ExecuteAsync(null);
        Pump();
        Snap(window, "15-delete-confirm");
        Assert.NotNull(dialogs.Current);
        dialogs.Current!.CancelCommand.Execute(null);
        await cancelled;
        Assert.NotNull(await services.GetRequiredService<IDossierService>().GetAsync(detail.Id));

        var confirmed = dossiers.DeleteCommand.ExecuteAsync(null);
        Pump();
        dialogs.Current!.ConfirmCommand.Execute(null);
        await confirmed;
        Pump();
        Assert.Null(await services.GetRequiredService<IDossierService>().GetAsync(detail.Id));
        Assert.Null(dossiers.Detail);
        Assert.DoesNotContain(dossiers.Rows, r => r.Id == detail.Id);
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
        public Task<string?> PickFolderAsync(string title, string? startFolder = null) => Task.FromResult<string?>(null);

        public Task CopySensitiveAsync(string text, TimeSpan clearAfter) => Task.CompletedTask;
    }
}
