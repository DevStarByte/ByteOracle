using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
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

/// <summary>Connections panel: add, read from both sides, edit, remove, and automatic mention links.</summary>
public sealed class ConnectionsTests
{
    private static readonly string ShotDir =
        Environment.GetEnvironmentVariable("BYTEORACLE_SCREENSHOTS") is { Length: > 0 } dir ? dir : Path.Combine(TestEnvironment.Home, "screenshots");

    [AvaloniaFact]
    public async Task Connections_can_be_added_read_both_ways_edited_and_removed()
    {
        using var services = App.ConfigureServices(new TestPlatform(), new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        settings.Data.RecentVaults.Clear();
        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main, Width = 1440, Height = 900,
        };
        window.Show();
        await services.GetRequiredService<IVaultService>().CreateAsync(Path.Combine(TestEnvironment.Home, "links-" + Guid.NewGuid().ToString("N")), "Links", "correct horse battery staple");
        Pump();

        var entities = services.GetRequiredService<IEntityService>();
        var types = (await entities.ListTypesAsync()).ToDictionary(t => t.Key);
        async Task<Guid> Make(string name, string type) =>
            (await entities.CreateAsync(new EntityInput(name, "", types[type].Id, Sensitivity.Internal, [], "", ""))).Id;
        var hale = await Make("Viktor Hale", "person");
        var lindqvist = await Make("Mara Lindqvist", "person");
        var helix = await Make("Helix Logistics", "company");

        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(lindqvist);
        Pump();
        var panel = Assert.IsType<ConnectionsViewModel>(page.Detail!.Connections);
        Assert.True(panel.IsEmpty);

        // "Mara Lindqvist works for Helix Logistics"
        panel.BeginAddCommand.Execute(null);
        panel.Phrase = panel.Phrases.Single(p => p.Type.Key == "works_for" && p.Outgoing);
        panel.TargetQuery = "helix";
        await Task.Delay(300);
        Pump();
        panel.ChooseTargetCommand.Execute(Assert.Single(panel.Candidates));
        panel.Confidence = 85;
        panel.Note = "Employment register";
        await panel.SaveCommand.ExecuteAsync(null);
        Pump();
        Assert.False(panel.IsEditing);
        var row = Assert.Single(Assert.Single(panel.Groups).Rows);
        Assert.Equal("works for", row.Verb);
        Assert.Equal("Helix Logistics", row.View.Other.Title);

        // "Hale employs Lindqvist" written from Hale's side, read from Lindqvist's side
        await page.OpenAsync(hale);
        Pump();
        var halePanel = page.Detail!.Connections!;
        halePanel.BeginAddCommand.Execute(null);
        halePanel.Phrase = halePanel.Phrases.Single(p => p.Type.Key == "works_for" && !p.Outgoing);
        Assert.Equal("employs", halePanel.Phrase.Label);
        halePanel.TargetQuery = "lindq";
        await Task.Delay(300);
        Pump();
        halePanel.ChooseTargetCommand.Execute(halePanel.Candidates.Single());
        await halePanel.SaveCommand.ExecuteAsync(null);

        // Duplicate is refused with a readable message.
        halePanel.BeginAddCommand.Execute(null);
        halePanel.Phrase = halePanel.Phrases.Single(p => p.Type.Key == "works_for" && !p.Outgoing);
        halePanel.TargetQuery = "lindq";
        await Task.Delay(300);
        Pump();
        halePanel.ChooseTargetCommand.Execute(halePanel.Candidates.Single());
        await halePanel.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(halePanel.FormError);
        halePanel.CancelEditCommand.Execute(null);

        await page.OpenAsync(lindqvist);
        Pump();
        var verbs = page.Detail!.Connections!.Groups.Select(g => g.Verb).ToList();
        Assert.Contains("works for", verbs);
        Assert.Equal(2, page.Detail.Connections.Count);

        // Mentioning Hale in the notes creates an automatic link on save.
        page.Detail.Document = new EditorDocument([Block.Create(BlockType.Paragraph, new TextRun("Reports to ", []), new Mention(hale, "Viktor Hale"))]);
        await page.FlushAsync();
        Pump();
        Assert.Contains(page.Detail.Connections.Groups.SelectMany(g => g.Rows), r => r.IsAutomatic && r.View.Other.Id == hale);
        Snap(window, "18-connections");

        // Edit and remove a manual link.
        var manual = page.Detail.Connections.Groups.SelectMany(g => g.Rows).First(r => r.View.Other.Id == helix);
        page.Detail.Connections.BeginEditCommand.Execute(manual);
        page.Detail.Connections.Confidence = 40;
        await page.Detail.Connections.SaveCommand.ExecuteAsync(null);
        Assert.Equal(40, page.Detail.Connections.Groups.SelectMany(g => g.Rows).First(r => r.View.Other.Id == helix).View.Confidence);
        await page.Detail.Connections.RemoveCommand.ExecuteAsync(page.Detail.Connections.Groups.SelectMany(g => g.Rows).First(r => r.View.Other.Id == helix));
        Assert.DoesNotContain(page.Detail.Connections.Groups.SelectMany(g => g.Rows), r => r.View.Other.Id == helix);

        // Removing the mention removes the automatic link.
        page.Detail.Document = new EditorDocument([Block.Paragraph("No mention any more")]);
        await page.FlushAsync();
        Assert.DoesNotContain(page.Detail.Connections.Groups.SelectMany(g => g.Rows), r => r.IsAutomatic);

        window.Close();
        services.GetRequiredService<IVaultService>().Lock();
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
}

internal sealed class TestPlatform : IPlatformServices
{
    public Task<string?> PickFolderAsync(string title, string? startFolder = null) => Task.FromResult<string?>(null);

    public Task CopySensitiveAsync(string text, TimeSpan clearAfter) => Task.CompletedTask;
}

internal sealed class TestNotifier : INotifier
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
