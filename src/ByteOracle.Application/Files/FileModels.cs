using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;

namespace ByteOracle.Application.Files;

public enum FileCategory
{
    Image,
    Video,
    Pdf,
    Document,
    Text,
    Other,
}

public sealed record FileListItem(
    Guid Id,
    string RefCode,
    string Title,
    string OriginalName,
    string MediaType,
    FileCategory Category,
    long SizeBytes,
    IReadOnlyList<TagInfo> Tags,
    int AttachmentCount,
    bool HasText,
    bool IsArchived,
    DateTime CreatedAtUtc);

public sealed record FileDetail(
    Guid Id,
    string RefCode,
    string Title,
    string Summary,
    string OriginalName,
    string MediaType,
    FileCategory Category,
    long SizeBytes,
    string Sha256,
    IReadOnlyList<TagInfo> Tags,
    IReadOnlyList<RecordRef> AttachedTo,
    string TextPreview,
    int TextLength,
    bool IsArchived,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

/// <summary>Outcome of an import. <see cref="WasDuplicate"/> means identical content was already in the vault and was reused.</summary>
public sealed record FileImportResult(FileListItem File, bool WasDuplicate);

public sealed record FileQuery(
    string? Text = null,
    FileCategory? Category = null,
    Guid? AttachedTo = null,
    bool IncludeArchived = false);

/// <summary>A rendered PDF page as 32-bit BGRA pixels.</summary>
public sealed record PdfPageImage(byte[] Bgra, int Width, int Height, int PageIndex, int PageCount);

public sealed class FileTooLargeException : Exception
{
    public FileTooLargeException(long limit)
        : base($"Files can be at most {limit / (1024 * 1024)} MB.")
    {
        Limit = limit;
    }

    public FileTooLargeException()
    {
    }

    public FileTooLargeException(string message)
        : base(message)
    {
    }

    public FileTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public long Limit { get; }
}

public static class FileLimits
{
    /// <summary>Largest file accepted for import.</summary>
    public const long MaxImportBytes = 512L * 1024 * 1024;

    /// <summary>Larger files are stored but their text is not extracted.</summary>
    public const long MaxExtractBytes = 64L * 1024 * 1024;

    /// <summary>Extracted text kept for search, in characters.</summary>
    public const int MaxExtractChars = 2_000_000;
}
