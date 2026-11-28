using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ByteOracle.Application.Files;
using ByteOracle.Application.Records;
using ByteOracle.Application.Search;
using ByteOracle.Application.Vault;
using ByteOracle.Desktop.Services;
using ByteOracle.Desktop.ViewModels;
using ByteOracle.Desktop.ViewModels.Records;
using ByteOracle.Desktop.Views;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Crypto;
using Microsoft.Extensions.DependencyInjection;

namespace ByteOracle.Desktop.Tests;

/// <summary>Documents page and attachments: import, previews, edit, attach, export, open externally, search, delete.</summary>
public sealed class DocumentsTests
{
    private const string Password = "correct horse battery staple";

    private static readonly string ShotDir =
        Environment.GetEnvironmentVariable("BYTEORACLE_SCREENSHOTS") is { Length: > 0 } dir ? dir : Path.Combine(TestEnvironment.Home, "screenshots");

    [AvaloniaFact]
    public async Task Documents_can_be_added_previewed_attached_exported_and_deleted()
    {
        var platform = new FilePlatform();
        using var services = App.ConfigureServices(platform, new TestNotifier(), o => o.FixedParameters = KdfParameters.Testing);
        var settings = services.GetRequiredService<AppSettings>();
        settings.Load();
        settings.Data.RecentVaults.Clear();
        var main = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow(settings, services.GetRequiredService<AutoLockService>(), services.GetRequiredService<EditSessions>())
        {
            DataContext = main, Width = 1440, Height = 900,
        };
        window.Show();
        var vault = services.GetRequiredService<IVaultService>();
        await vault.CreateAsync(Path.Combine(TestEnvironment.Home, "docs-" + Guid.NewGuid().ToString("N")), "Documents", Password);
        Pump();

        var shell = Assert.IsType<ShellViewModel>(main.Content);
        shell.Navigate("Files");
        var docs = Assert.IsType<DocumentsViewModel>(shell.CurrentPage);
        await docs.ActivateAsync();
        Assert.True(docs.IsEmpty);

        // Import a PDF, an image and a text file in one go.
        await docs.ImportFilesAsync(
        [
            Picked("night-manifest.pdf", Pdf("PIER 41 NIGHT MANIFEST - container MSKU 7741 relabelled")),
            Picked("cctv_0312.png", RenderPng()),
            Picked("courier-notes.txt", Encoding.UTF8.GetBytes("Courier arrives 22:40 from the tram stop.\nHands envelope to night supervisor.")),
        ]);
        Pump();
        Assert.Equal(3, docs.Rows.Count);
        Assert.Equal(1, docs.Filters.Single(f => f.Category == FileCategory.Pdf).Count);

        // PDF: rendered natively, one page.
        await docs.OpenAsync(docs.Rows.Single(r => r.Item.Category == FileCategory.Pdf).Id);
        Pump();
        var pdf = docs.Detail!;
        Assert.True(pdf.IsPdf);
        Assert.Equal(1, pdf.PageCount);
        Assert.NotNull(pdf.PreviewImage);
        Snap(window, "21-documents-pdf");

        // Image preview and text preview.
        await docs.OpenAsync(docs.Rows.Single(r => r.Item.Category == FileCategory.Image).Id);
        Pump();
        Assert.True(docs.Detail!.IsImage);
        Snap(window, "22-documents-image");
        await docs.OpenAsync(docs.Rows.Single(r => r.Item.Category == FileCategory.Text).Id);
        Assert.True(docs.Detail!.IsText);

        // Rename (autosave) and find by content.
        await docs.OpenAsync(pdf.Detail.Id);
        docs.Detail!.Title = "Night manifest MV Aurora";
        await docs.FlushAsync();
        var search = services.GetRequiredService<ISearchService>();
        var hit = Assert.Single(await search.SearchAsync("msku relabelled"));
        Assert.Equal("Night manifest MV Aurora", hit.Title);

        // Attach the image to an entity; it shows under attachments, not connections.
        var entities = services.GetRequiredService<IEntityService>();
        var types = await entities.ListTypesAsync();
        var hale = await entities.CreateAsync(new EntityInput("Viktor Hale", "", types[0].Id, Sensitivity.Restricted, [], "", ""));
        await docs.OpenAsync(docs.Rows.Single(r => r.Item.Category == FileCategory.Image).Id);
        docs.Detail!.AttachQuery = "hale";
        await Task.Delay(300);
        Pump();
        await docs.Detail.AttachCommand.ExecuteAsync(docs.Detail.AttachCandidates.Single());
        Assert.Single(docs.Detail.AttachedTo);

        shell.Navigate("Entities");
        var page = Assert.IsType<EntitiesViewModel>(shell.CurrentPage);
        await page.ActivateAsync();
        await page.OpenAsync(hale.Id);
        Pump();
        Assert.Single(page.Detail!.Attachments!.Media); // images appear in the gallery
        Assert.True(page.Detail.Connections!.IsEmpty);
        await page.Detail.Attachments.AttachAsync([Picked("alias-list.txt", Encoding.UTF8.GetBytes("Known aliases: V. Hale, 'the broker'"))]);
        Assert.Single(page.Detail.Attachments.Files);
        Assert.Equal(2, page.Detail.Attachments.Count);
        Snap(window, "23-entity-attachments");

        // Open the attachment: lands on the documents page.
        await page.Detail.Attachments.OpenCommand.ExecuteAsync(page.Detail.Attachments.Files.First());
        Pump();
        Assert.IsType<DocumentsViewModel>(shell.CurrentPage);

        // Export writes the exact decrypted bytes.
        await docs.OpenAsync(pdf.Detail.Id);
        await docs.ExportCommand.ExecuteAsync(null);
        Assert.Equal(Pdf("PIER 41 NIGHT MANIFEST - container MSKU 7741 relabelled"), platform.Saved.ToArray());

        // Open externally: private decrypted copy, wiped when the vault locks.
        await docs.OpenExternallyCommand.ExecuteAsync(null);
        var temp = services.GetRequiredService<TempFiles>();
        Assert.Equal(1, temp.Count);
        Assert.NotNull(platform.Opened);
        Assert.Equal(Pdf("PIER 41 NIGHT MANIFEST - container MSKU 7741 relabelled"), await File.ReadAllBytesAsync(platform.Opened!));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(platform.Opened!));
        }

        // Delete asks first.
        var dialogs = services.GetRequiredService<DialogService>();
        var deleting = docs.DeleteCommand.ExecuteAsync(null);
        Pump();
        dialogs.Current!.ConfirmCommand.Execute(null);
        await deleting;
        Assert.Equal(3, docs.Rows.Count); // pdf gone, alias-list added
        Assert.Empty(await search.SearchAsync("msku"));

        vault.Lock();
        Pump();
        Assert.Equal(0, temp.Count);
        Assert.False(File.Exists(platform.Opened!));
        window.Close();
    }

    internal static PickedFile Picked(string name, byte[] data) => new(name, () => Task.FromResult<Stream>(new MemoryStream(data)));

    private static byte[] Pdf(string text)
    {
        var content = $"BT /F1 20 Tf 60 720 Td ({text}) Tj ET 0.1 0.6 0.8 RG 4 w 60 690 m 550 690 l S";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>",
        };
        var b = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(b.Length);
            b.Append(System.Globalization.CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = b.Length;
        b.Append(System.Globalization.CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets)
        {
            b.Append(System.Globalization.CultureInfo.InvariantCulture, $"{o:D10} 00000 n \n");
        }

        b.Append(System.Globalization.CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(b.ToString());
    }

    /// <summary>A synthetic "camera still" drawn with Avalonia, encoded as PNG.</summary>
    internal static byte[] RenderPng()
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(640, 400));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#1B2A33"), 0), new GradientStop(Color.Parse("#0A1015"), 1) },
            }, new Rect(0, 0, 640, 400));
            ctx.FillRectangle(new SolidColorBrush(Color.Parse("#2C3E48")), new Rect(60, 220, 260, 120));
            ctx.FillRectangle(new SolidColorBrush(Color.Parse("#3A515E")), new Rect(360, 180, 200, 160));
            ctx.DrawRectangle(new Pen(new SolidColorBrush(Color.Parse("#00E5FF")), 2), new Rect(380, 200, 90, 120));
            var text = new FormattedText("CAM 03  2026-11-14 03:12:44", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface((FontFamily)Avalonia.Application.Current!.FindResource("MonoFont")!), 16, new SolidColorBrush(Color.Parse("#E6EEF5")));
            ctx.DrawText(text, new Point(20, 16));
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }

    internal static void Pump()
    {
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    internal static void Snap(MainWindow window, string name)
    {
        Pump();
        Directory.CreateDirectory(ShotDir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(ShotDir, name + ".png"), new PngBitmapEncoderOptions());
    }

    internal sealed class FilePlatform : IPlatformServices
    {
        public MemoryStream Saved { get; } = new();

        public string? Opened { get; private set; }

        public Task<string?> PickFolderAsync(string title, string? startFolder = null) => Task.FromResult<string?>(null);

        public Task CopySensitiveAsync(string text, TimeSpan clearAfter) => Task.CompletedTask;

        public Task<Stream?> SaveFileAsync(string title, string suggestedName) => Task.FromResult<Stream?>(new NonClosingStream(Saved));

        public Task<bool> OpenWithSystemAsync(string path)
        {
            Opened = path;
            return Task.FromResult(true);
        }
    }

    private sealed class NonClosingStream(MemoryStream inner) : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => inner.WriteAsync(buffer, cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.WriteAsync(buffer, offset, count, cancellationToken);
    }
}
