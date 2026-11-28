using System.Security.Cryptography;
using System.Text;
using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Files;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Domain.Common;
using ByteOracle.Infrastructure.Files;
using ByteOracle.Infrastructure.Records;
using ByteOracle.Infrastructure.Storage;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace ByteOracle.Infrastructure.Tests;

public sealed class FileServiceTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private EncryptedBlobStore _blobs = null!;
    private FileService _files = null!;
    private SearchService _search = null!;
    private EntityService _entities = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Files", TestVault.Password);
        _blobs = new EncryptedBlobStore(_vault.Service);
        _files = new FileService(_vault.Service, _blobs, new SystemClock());
        _search = new SearchService(_vault.Service);
        _entities = new EntityService(_vault.Service, new SystemClock());
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    internal static byte[] MinimalPdf(string text)
    {
        // Small valid PDF with one page of Helvetica text. PDFium repairs approximate xref offsets.
        var content = $"BT /F1 18 Tf 72 720 Td ({text}) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var builder = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(builder.Length);
            builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = builder.Length;
        builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    private static byte[] Docx(string text)
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(new Paragraph(new Run(new Text(text)))));
        }

        return stream.ToArray();
    }

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private Task<FileImportResult> Import(byte[] data, string name, Guid? attachTo = null) =>
        _files.ImportAsync(new MemoryStream(data), name, attachTo);

    [Fact]
    public async Task Pdf_text_is_extracted_and_searchable()
    {
        var result = await Import(MinimalPdf("Pier 41 night manifest"), "manifest.pdf");
        Assert.False(result.WasDuplicate);
        Assert.Equal(FileCategory.Pdf, result.File.Category);
        Assert.StartsWith("FIL-", result.File.RefCode, StringComparison.Ordinal);
        Assert.True(result.File.HasText);
        Assert.Equal("manifest", result.File.Title);

        var hit = Assert.Single(await _search.SearchAsync("manifest pier"));
        Assert.Equal(result.File.Id, hit.Id);
    }

    [Fact]
    public async Task Word_and_text_files_are_extracted()
    {
        var docx = await Import(Docx("Shell company register: Northgate Holdings"), "register.docx");
        Assert.Equal(FileCategory.Document, docx.File.Category);
        var text = await Import(Encoding.UTF8.GetBytes("Grüße aus Köln – courier schedule"), "notes.txt");
        Assert.Equal(FileCategory.Text, text.File.Category);

        Assert.Equal(docx.File.Id, Assert.Single(await _search.SearchAsync("northgate")).Id);
        Assert.Equal(text.File.Id, Assert.Single(await _search.SearchAsync("koln courier")).Id);
    }

    [Fact]
    public async Task Type_comes_from_content_not_the_file_name()
    {
        var image = await Import(Png, "photo.png");
        Assert.Equal(FileCategory.Image, image.File.Category);
        Assert.Equal("image/png", image.File.MediaType);

        var fake = await Import([0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00], "invoice.pdf"); // EXE header
        Assert.Equal("application/octet-stream", fake.File.MediaType);
        Assert.Equal(FileCategory.Other, fake.File.Category);
    }

    [Fact]
    public async Task Export_returns_the_exact_bytes()
    {
        var data = RandomNumberGenerator.GetBytes(300_000);
        var result = await Import(data, "blob.bin");
        using var output = new MemoryStream();
        await _files.ExportAsync(result.File.Id, output);
        Assert.Equal(data, output.ToArray());
    }

    [Fact]
    public async Task Identical_content_is_stored_once()
    {
        var first = await Import(Encoding.UTF8.GetBytes("same content"), "a.txt");
        var second = await Import(Encoding.UTF8.GetBytes("same content"), "b.txt");
        Assert.True(second.WasDuplicate);
        Assert.Equal(first.File.Id, second.File.Id);
        Assert.Single(await _files.ListAsync(new FileQuery()));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(_vault.Folder, "files"), "*.bin", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Attach_detach_and_list_by_record()
    {
        var types = await _entities.ListTypesAsync();
        var person = await _entities.CreateAsync(new EntityInput("Viktor Hale", "", types[0].Id, Sensitivity.Internal, [], "", ""));
        var photo = await Import(Png, "hale.png", person.Id);
        Assert.Equal(1, photo.File.AttachmentCount);
        Assert.Single(await _files.ListAsync(new FileQuery(AttachedTo: person.Id)));
        Assert.Equal("Viktor Hale", Assert.Single((await _files.GetAsync(photo.File.Id))!.AttachedTo).Title);

        await Assert.ThrowsAsync<RecordValidationException>(() => _files.AttachAsync(photo.File.Id, photo.File.Id)); // not to files
        await _files.DetachAsync(photo.File.Id, person.Id);
        Assert.Empty(await _files.ListAsync(new FileQuery(AttachedTo: person.Id)));

        // Attachments are not ordinary connections.
        var links = new RelationshipService(_vault.Service);
        var attachType = (await links.ListTypesAsync()).Single(t => t.Key == RelationshipKeys.AttachedTo);
        await Assert.ThrowsAsync<RecordValidationException>(() =>
            links.CreateAsync(new RelationshipInput(photo.File.Id, person.Id, attachType.Id, "", 100, null, null)));
    }

    [Fact]
    public async Task Delete_removes_record_content_index_and_attachments()
    {
        var types = await _entities.ListTypesAsync();
        var person = await _entities.CreateAsync(new EntityInput("Hale", "", types[0].Id, Sensitivity.Internal, [], "", ""));
        var result = await Import(Encoding.UTF8.GetBytes("delete me please"), "x.txt", person.Id);
        await _files.DeleteAsync(result.File.Id);

        Assert.Null(await _files.GetAsync(result.File.Id));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_vault.Folder, "files"), "*.bin", SearchOption.AllDirectories));
        Assert.Empty(await _search.SearchAsync("delete"));
        Assert.Empty(await new RelationshipService(_vault.Service).ListForAsync(person.Id));
    }

    [Fact]
    public async Task Oversized_files_are_refused_without_leaving_content()
    {
        await Assert.ThrowsAsync<FileTooLargeException>(() => _files.ImportAsync(new HugeStream(), "huge.iso"));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_vault.Folder, "files"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Pdf_pages_render_natively()
    {
        var result = await Import(MinimalPdf("Rendered page"), "page.pdf");
        var preview = new FilePreviewService(_files);
        var page = await preview.RenderPdfPageAsync(result.File.Id, 0, 600);
        Assert.NotNull(page);
        Assert.Equal(1, page.PageCount);
        Assert.InRange(page.Width, 590, 610);
        Assert.Equal(page.Width * page.Height * 4, page.Bgra.Length);
        Assert.Null(await preview.RenderPdfPageAsync((await Import(Png, "p.png")).File.Id, 0, 600));
    }

    [Fact]
    public async Task Rename_and_tag_a_file()
    {
        var result = await Import(Encoding.UTF8.GetBytes("ledger"), "scan_0042.txt");
        Assert.Equal("scan 0042", result.File.Title);
        var updated = await _files.UpdateAsync(result.File.Id, "Ledger Q3", "Scanned ledger", ["finance"]);
        Assert.Equal("Ledger Q3", updated.Title);
        Assert.Equal(updated.Id, Assert.Single(await _search.SearchAsync("ledger finance")).Id);
    }

    /// <summary>Reports a length above the import limit.</summary>
    private sealed class HugeStream : MemoryStream
    {
        public override long Length => FileLimits.MaxImportBytes + 1;
    }
}

public sealed class MediaTests : IAsyncLifetime
{
    private readonly TestVault _vault = new();
    private FileService _files = null!;
    private EntityService _entities = null!;

    public async ValueTask InitializeAsync()
    {
        await _vault.Service.CreateAsync(_vault.Folder, "Media", TestVault.Password);
        _files = new FileService(_vault.Service, new EncryptedBlobStore(_vault.Service), new SystemClock());
        _entities = new EntityService(_vault.Service, new SystemClock());
    }

    public ValueTask DisposeAsync()
    {
        _vault.Dispose();
        return ValueTask.CompletedTask;
    }

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0x20, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D, 0, 0, 2, 0 }, "clip.bin", "video/mp4")]
    [InlineData(new byte[] { 0, 0, 0, 0x14, 0x66, 0x74, 0x79, 0x70, 0x71, 0x74, 0x20, 0x20, 0, 0, 0, 0 }, "clip.bin", "video/quicktime")]
    [InlineData(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01, 0x42, 0x82, 0x84, 0x77, 0x65, 0x62, 0x6D }, "clip.bin", "video/webm")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0x24, 0, 0, 0, 0x41, 0x56, 0x49, 0x20, 0x4C, 0x49, 0x53, 0x54 }, "clip.bin", "video/x-msvideo")]
    public async Task Videos_are_recognised_by_content(byte[] head, string name, string expected)
    {
        var result = await _files.ImportAsync(new MemoryStream([.. head, .. new byte[64]]), name);
        Assert.Equal(expected, result.File.MediaType);
        Assert.Equal(Application.Files.FileCategory.Video, result.File.Category);
    }

    [Fact]
    public async Task Profile_photo_attaches_validates_and_clears_on_delete()
    {
        var types = await _entities.ListTypesAsync();
        var hale = await _entities.CreateAsync(new EntityInput("Viktor Hale", "", types[0].Id, Sensitivity.Internal, [], "", ""));
        var photo = await _files.ImportAsync(new MemoryStream(Png), "hale.png");
        var text = await _files.ImportAsync(new MemoryStream(Encoding.UTF8.GetBytes("not an image")), "note.txt");

        await _entities.SetProfileImageAsync(hale.Id, photo.File.Id);
        Assert.Equal(photo.File.Id, (await _entities.GetAsync(hale.Id))!.ProfileImageId);
        Assert.Single(await _files.ListAsync(new Application.Files.FileQuery(AttachedTo: hale.Id))); // attached automatically
        Assert.Equal(photo.File.Id, (await _entities.ListAsync(new EntityQuery())).Single().ProfileImageId);

        await Assert.ThrowsAsync<RecordValidationException>(() => _entities.SetProfileImageAsync(hale.Id, text.File.Id));

        await _files.DeleteAsync(photo.File.Id);
        Assert.Null((await _entities.GetAsync(hale.Id))!.ProfileImageId);
    }

    [Fact]
    public async Task Detaching_the_profile_photo_clears_it()
    {
        var types = await _entities.ListTypesAsync();
        var hale = await _entities.CreateAsync(new EntityInput("Viktor Hale", "", types[0].Id, Sensitivity.Internal, [], "", ""));
        var photo = await _files.ImportAsync(new MemoryStream(Png), "hale.png", hale.Id);
        await _entities.SetProfileImageAsync(hale.Id, photo.File.Id);

        await _files.DetachAsync(photo.File.Id, hale.Id);

        Assert.Null((await _entities.GetAsync(hale.Id))!.ProfileImageId);
        Assert.NotNull(await _files.GetAsync(photo.File.Id)); // the file itself stays in the vault
    }
}
