using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ByteOracle.Application.Records;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Domain.Objects;
using ByteOracle.Editor.Model;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;
using TextRun = ByteOracle.Editor.Model.TextRun;

namespace ByteOracle.Desktop.Tests;

/// <summary>Opening a record in the real views must not write anything back (no phantom edits).</summary>
public sealed class RecordBindingTests
{
    [AvaloniaFact]
    public async Task Opening_a_dossier_in_the_view_does_not_change_it()
    {
        using var services = App.ConfigureServices(new NullPlatform(), new NullNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        services.GetRequiredService<AppSettings>().Load();
        var vault = services.GetRequiredService<IVaultService>();
        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(services.GetRequiredService<AppSettings>(), services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main,
            Width = 1440,
            Height = 900,
        };
        window.Show();
        for (var i = 0; i < 5; i++) Dispatcher.UIThread.RunJobs();

        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "binding-" + Guid.NewGuid().ToString("N")), "Binding", "correct horse battery staple");

        var dossiersService = services.GetRequiredService<IDossierService>();
        var doc = new EditorDocument([Block.Create(BlockType.Paragraph, new TextRun("Keep me", []))]);
        var created = await dossiersService.CreateAsync(new DossierInput("Original", "Sum", DossierStatus.Dormant, Sensitivity.Restricted, null, ["x"],
            EditorDocumentSerializer.Serialize(doc), "Keep me"));

        for (var i = 0; i < 5; i++) Dispatcher.UIThread.RunJobs();
        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Dossiers");
        var page = Assert.IsType<DossiersViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(created.Id);

        var detail = page.Detail!;
        for (var i = 0; i < 8; i++) Dispatcher.UIThread.RunJobs();
        await Task.Delay(1000); // longer than the autosave debounce
        for (var i = 0; i < 8; i++) Dispatcher.UIThread.RunJobs();

        Assert.Equal(SaveState.Saved, detail.SaveState);
        var reloaded = await dossiersService.GetAsync(created.Id);
        Assert.Equal(DossierStatus.Dormant, reloaded!.Status);
        Assert.Equal(Sensitivity.Restricted, reloaded.Sensitivity);
        Assert.Contains("Keep me", reloaded.ContentJson, StringComparison.Ordinal);
        Assert.Equal(created.UpdatedAtUtc, reloaded.UpdatedAtUtc); // nothing was written at all

        // Switching between records (template reuse) must not leak values either.
        var second = await dossiersService.CreateAsync(new DossierInput("Second", "", DossierStatus.Closed, Sensitivity.Unrestricted, null, [], "", ""));
        await page.ActivateAsync();
        await page.OpenAsync(second.Id);
        for (var i = 0; i < 8; i++) Dispatcher.UIThread.RunJobs();
        await page.OpenAsync(created.Id);
        for (var i = 0; i < 8; i++) Dispatcher.UIThread.RunJobs();
        await page.FlushAsync();
        Assert.Equal(DossierStatus.Closed, (await dossiersService.GetAsync(second.Id))!.Status);
        Assert.Equal(DossierStatus.Dormant, (await dossiersService.GetAsync(created.Id))!.Status);
        Assert.Equal(SaveState.Saved, page.Detail!.SaveState);
        window.Close();
        vault.Lock();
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
