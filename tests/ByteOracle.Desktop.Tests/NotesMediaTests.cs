using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ByteOracle.Application.Records;
using ByteOracle.Application.Search;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Controls;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Editor.Model;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;
using static ByteOracle.Desktop.Tests.DocumentsTests;

namespace ByteOracle.Desktop.Tests;

/// <summary>Editor v3 in the app: attached images and tables inside notes.</summary>
public sealed class NotesMediaTests
{
    [AvaloniaFact]
    public async Task Notes_show_attached_images_and_editable_tables()
    {
        using var services = App.ConfigureServices(new FilePlatform(), new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        settings.Data.RecentVaults.Clear();
        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main, Width = 1440, Height = 1000,
        };
        window.Show();
        var vault = services.GetRequiredService<IVaultService>();
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "notes-" + Guid.NewGuid().ToString("N")), "Notes", "correct horse battery staple");
        Pump();

        var entities = services.GetRequiredService<IEntityService>();
        var hale = await entities.CreateAsync(new EntityInput("Viktor Hale", "", (await entities.ListTypesAsync())[0].Id, Sensitivity.Internal, [], "", ""));
        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(hale.Id);
        await page.Detail!.Attachments!.AttachAsync([Picked("cctv_0312.png", RenderPng())]);
        Pump();

        var notes = window.GetVisualDescendants().OfType<NotesEditor>().Single();
        var editor = notes.EditorControl;
        var images = page.Detail.Attachments;
        var photo = Assert.Single(images.NoteImageChoices);

        // Insert the attached photo and a table.
        editor.InsertImage(photo.Id, photo.Title);
        editor.InsertTable(2, 3);
        Pump();
        var table = page.Detail.Document.Blocks.Single(b => b.Type == BlockType.Table);
        Assert.Equal(photo.Id, ImageBlock.FileOf(page.Detail.Document.Blocks.Single(b => b.Type == BlockType.Image)));

        // Fill the header row through the cell editor (Tab would move on; here each cell is opened directly).
        string[] header = ["Date", "Who", "Where"];
        for (var c = 0; c < header.Length; c++)
        {
            editor.OpenCellEditor(table.Id, 0, c);
            Pump();
            Assert.True(editor.IsEditingCell);
            editor.SetEditingCellText(header[c]);
            editor.CloseCellEditor();
        }

        editor.OpenCellEditor(table.Id, 1, 2);
        editor.SetEditingCellText("Pier 41");
        editor.CloseCellEditor();
        Pump();
        var cells = TableBlock.CellsOf(page.Detail.Document.Blocks.Single(b => b.Type == BlockType.Table));
        Assert.Equal(["Date", "Who", "Where"], cells[0]);
        Assert.Equal("Pier 41", cells[1][2]);

        // The image is decoded for display; then everything is saved and the cells are searchable.
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(25);
            Pump();
        }

        Snap(window, "37-notes-image-table");
        await page.Detail.FlushAsync();
        var saved = EditorDocumentSerializer.Deserialize((await entities.GetAsync(hale.Id))!.ContentJson);
        Assert.Contains(saved.Blocks, b => b.Type == BlockType.Image);
        Assert.Equal(hale.Id, Assert.Single(await services.GetRequiredService<ISearchService>().SearchAsync("pier 41")).Id);

        // Undo removes the last cell edit.
        editor.Undo();
        Pump();
        Assert.Equal(string.Empty, TableBlock.CellsOf(page.Detail.Document.Blocks.Single(b => b.Type == BlockType.Table))[1][2]);

        vault.Lock();
        Pump();
        window.Close();
    }
}
