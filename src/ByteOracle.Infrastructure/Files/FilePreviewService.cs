using ByteOracle.Application.Files;
using Docnet.Core;
using Docnet.Core.Models;

namespace ByteOracle.Infrastructure.Files;

/// <summary>Renders PDF pages natively with PDFium (no browser, no external viewer).</summary>
internal sealed class FilePreviewService(IFileService files) : IFilePreviewService
{
    public async Task<PdfPageImage?> RenderPdfPageAsync(Guid fileId, int pageIndex, int targetWidth, CancellationToken cancellationToken = default)
    {
        var detail = await files.GetAsync(fileId, cancellationToken);
        if (detail?.Category != FileCategory.Pdf)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        await files.ExportAsync(fileId, buffer, cancellationToken);
        var bytes = buffer.ToArray();
        try
        {
            return await Task.Run(() => Render(bytes, pageIndex, Math.Clamp(targetWidth, 64, 2400)), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null; // damaged or encrypted PDF
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    private static PdfPageImage? Render(byte[] pdf, int pageIndex, int targetWidth)
    {
        lock (TextExtractor.PdfiumLock)
        {
            int pageCount;
            double pageWidth;
            using (var probe = DocLib.Instance.GetDocReader(pdf, new PageDimensions(1.0)))
            {
                pageCount = probe.GetPageCount();
                if (pageCount == 0)
                {
                    return null;
                }

                pageIndex = Math.Clamp(pageIndex, 0, pageCount - 1);
                using var page = probe.GetPageReader(pageIndex);
                pageWidth = page.GetPageWidth();
            }

            var scale = targetWidth / Math.Max(1, pageWidth);
            using var reader = DocLib.Instance.GetDocReader(pdf, new PageDimensions(scale));
            using var rendered = reader.GetPageReader(pageIndex);
            var width = rendered.GetPageWidth();
            var height = rendered.GetPageHeight();
            var bgra = rendered.GetImage();
            return new PdfPageImage(bgra, width, height, pageIndex, pageCount);
        }
    }
}
