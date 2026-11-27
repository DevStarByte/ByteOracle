namespace ByteOracle.Domain.Objects;

/// <summary>An uploaded document. The encrypted payload lives in the vault's blob store.</summary>
public sealed class StoredFile : IntelObject
{
    public StoredFile(string title, string originalName, string mediaType, long sizeBytes, string sha256, string blobId)
        : base(title)
    {
        OriginalName = originalName;
        MediaType = mediaType;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        BlobId = blobId;
    }

    public override ObjectKind Kind => ObjectKind.File;

    public string OriginalName { get; private set; }

    public string MediaType { get; private set; }

    public long SizeBytes { get; private set; }

    /// <summary>Hex SHA-256 of the plaintext, used for de-duplication and integrity checks.</summary>
    public string Sha256 { get; private set; }

    public string BlobId { get; private set; }

    public string ExtractedText { get; set; } = string.Empty;

    public string? ThumbnailBlobId { get; set; }
}
