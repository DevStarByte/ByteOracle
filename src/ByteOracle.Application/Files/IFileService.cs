namespace ByteOracle.Application.Files;

public interface IFileService
{
    /// <summary>
    /// Encrypts and stores a file, extracts its text for search, and optionally attaches it to a record.
    /// Identical content already in the vault is reused instead of stored twice.
    /// </summary>
    Task<FileImportResult> ImportAsync(Stream content, string fileName, Guid? attachTo = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FileListItem>> ListAsync(FileQuery query, CancellationToken cancellationToken = default);

    Task<FileDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<FileDetail> UpdateAsync(Guid id, string title, string summary, IReadOnlyList<string> tags, CancellationToken cancellationToken = default);

    Task AttachAsync(Guid fileId, Guid recordId, CancellationToken cancellationToken = default);

    Task DetachAsync(Guid fileId, Guid recordId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens the file as a read-only, seekable stream that decrypts on the fly (for video playback).
    /// Nothing is written to disk. Dispose it before the vault locks.
    /// </summary>
    Task<Stream> OpenReadAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Writes the decrypted file to <paramref name="destination"/>.</summary>
    Task ExportAsync(Guid id, Stream destination, CancellationToken cancellationToken = default);

    Task SetArchivedAsync(Guid id, bool archived, CancellationToken cancellationToken = default);

    /// <summary>Deletes the file record, its attachments and its encrypted content.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public interface IFilePreviewService
{
    /// <summary>Renders one PDF page at <paramref name="targetWidth"/> pixels wide, or null if the file is not a readable PDF.</summary>
    Task<PdfPageImage?> RenderPdfPageAsync(Guid fileId, int pageIndex, int targetWidth, CancellationToken cancellationToken = default);
}
