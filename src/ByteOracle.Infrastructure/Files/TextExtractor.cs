using System.Text;
using System.Text.RegularExpressions;
using ByteOracle.Application.Files;
using Docnet.Core;
using Docnet.Core.Models;
using DocumentFormat.OpenXml.Packaging;

namespace ByteOracle.Infrastructure.Files;

/// <summary>
/// Pulls searchable text out of stored files. Failures never block an import: a file that cannot
/// be read simply has no extracted text. Runs with a time limit and a character cap.
/// </summary>
internal static partial class TextExtractor
{
    /// <summary>PDFium is not thread-safe; all native calls go through this lock.</summary>
    internal static readonly Lock PdfiumLock = new();

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public static async Task<string> ExtractAsync(byte[] content, string mediaType, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(Timeout);
        try
        {
            var text = await Task.Run(() => Extract(content, mediaType, cts.Token), cts.Token);
            return text.Length > FileLimits.MaxExtractChars ? text[..FileLimits.MaxExtractChars] : text;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return string.Empty; // took too long
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return string.Empty; // unreadable or damaged file
        }
    }

    private static string Extract(byte[] content, string mediaType, CancellationToken cancellationToken) => MediaTypes.Categorize(mediaType) switch
    {
        FileCategory.Pdf => Pdf(content, cancellationToken),
        FileCategory.Document when mediaType.Contains("wordprocessingml", StringComparison.Ordinal) => Docx(content),
        FileCategory.Text => mediaType == "text/html" ? StripHtml(Decode(content)) : Decode(content),
        _ => string.Empty,
    };

    private static string Pdf(byte[] content, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        lock (PdfiumLock)
        {
            using var reader = DocLib.Instance.GetDocReader(content, new PageDimensions(1, 1));
            var pages = Math.Min(reader.GetPageCount(), 1000);
            for (var i = 0; i < pages && builder.Length < FileLimits.MaxExtractChars; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var page = reader.GetPageReader(i);
                builder.AppendLine(page.GetText());
            }
        }

        return builder.ToString();
    }

    private static string Docx(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        using var document = WordprocessingDocument.Open(stream, false);
        var body = document.MainDocumentPart?.Document?.Body;
        if (body is null)
        {
            return string.Empty;
        }

        return string.Join('\n', body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().Select(p => p.InnerText));
    }

    private static string Decode(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string StripHtml(string html) =>
        System.Net.WebUtility.HtmlDecode(Tags().Replace(ScriptOrStyle().Replace(html, " "), " "));

    [GeneratedRegex("<(script|style)[^>]*>.*?</\\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptOrStyle();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();
}
