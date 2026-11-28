using System.Text;
using ByteOracle.Application.Files;

namespace ByteOracle.Infrastructure.Files;

/// <summary>
/// Determines a file's media type from its first bytes (and the extension only where the content
/// is ambiguous, e.g. ZIP-based Office files or plain text), so a renamed file is not trusted blindly.
/// </summary>
internal static class MediaTypes
{
    public const int SniffLength = 8192;

    public static string Detect(ReadOnlySpan<byte> head, string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (head.StartsWith("%PDF-"u8))
        {
            return "application/pdf";
        }

        if (head.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "image/png";
        }

        if (head.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
        {
            return "image/jpeg";
        }

        if (head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8))
        {
            return "image/gif";
        }

        if (head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        // ISO base media (MP4, MOV, M4V): "ftyp" box at offset 4, brand tells QuickTime apart.
        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = head[8..12];
            if (brand.SequenceEqual("qt  "u8))
            {
                return "video/quicktime";
            }

            return brand.StartsWith("M4A"u8) ? "audio/mp4" : "video/mp4";
        }

        // Matroska / WebM (EBML header)
        if (head.StartsWith(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }))
        {
            return head.IndexOf("webm"u8) >= 0 ? "video/webm" : "video/x-matroska";
        }

        if (head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..12].SequenceEqual("AVI "u8))
        {
            return "video/x-msvideo";
        }

        if (head.StartsWith("BM"u8) && head.Length > 14)
        {
            return "image/bmp";
        }

        if (head.StartsWith(new byte[] { 0x50, 0x4B, 0x03, 0x04 }))
        {
            return extension switch
            {
                ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
                ".odt" => "application/vnd.oasis.opendocument.text",
                _ => "application/zip",
            };
        }

        if (LooksLikeText(head))
        {
            return extension switch
            {
                ".md" or ".markdown" => "text/markdown",
                ".csv" => "text/csv",
                ".json" => "application/json",
                ".xml" => "application/xml",
                ".html" or ".htm" => "text/html",
                _ => "text/plain",
            };
        }

        return "application/octet-stream";
    }

    public static FileCategory Categorize(string mediaType) => mediaType switch
    {
        _ when mediaType.StartsWith("image/", StringComparison.Ordinal) => FileCategory.Image,
        _ when mediaType.StartsWith("video/", StringComparison.Ordinal) => FileCategory.Video,
        "application/pdf" => FileCategory.Pdf,
        _ when mediaType.Contains("officedocument", StringComparison.Ordinal) || mediaType.Contains("opendocument", StringComparison.Ordinal) => FileCategory.Document,
        _ when mediaType.StartsWith("text/", StringComparison.Ordinal) || mediaType is "application/json" or "application/xml" => FileCategory.Text,
        _ => FileCategory.Other,
    };

    /// <summary>No NUL bytes and valid UTF-8 (a cut-off multi-byte character at the end is fine).</summary>
    private static bool LooksLikeText(ReadOnlySpan<byte> head)
    {
        if (head.IndexOf((byte)0) >= 0)
        {
            return false;
        }

        var decoder = new UTF8Encoding(false, true).GetDecoder();
        try
        {
            var chars = new char[head.Length];
            decoder.Convert(head, chars, flush: false, out _, out _, out _);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
