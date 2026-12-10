using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using PDFtoImage;
using SkiaSharp;

namespace DetectionStatuts.Core.Services;

/// <summary>Rendu PDF via Pdfium (PDFtoImage). Ne rend QUE la page demandée.</summary>
public sealed class PdfProcessingService : IPdfProcessingService
{
    private readonly ILogger<PdfProcessingService> _logger;
    public PdfProcessingService(ILogger<PdfProcessingService> logger) => _logger = logger;

    public int GetPageCount(byte[] pdfBytes)
    {
        EnsurePdf(pdfBytes);
        var count = Conversion.GetPageCount(pdfBytes);
        if (count <= 0) throw new InvalidOperationException("PDF sans page.");
        return count;
    }

    public RenderedPage RenderPageToPng(byte[] pdfBytes, int pageIndexZeroBased, int dpi)
    {
        EnsurePdf(pdfBytes);
        if (dpi <= 0) throw new ArgumentOutOfRangeException(nameof(dpi));
        using var bitmap = Conversion.ToImage(pdfBytes, new Index(pageIndexZeroBased), options: new RenderOptions(Dpi: dpi));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Échec d'encodage PNG de la page rendue.");
        _logger.LogDebug("Page {Page} rendue à {Dpi} DPI : {W}x{H}", pageIndexZeroBased + 1, dpi, bitmap.Width, bitmap.Height);
        return new RenderedPage { PngBytes = data.ToArray(), Width = bitmap.Width, Height = bitmap.Height };
    }

    private static void EnsurePdf(byte[] pdfBytes)
    {
        if (pdfBytes is null || pdfBytes.Length < 5 || pdfBytes[0] != (byte)'%' || pdfBytes[1] != (byte)'P' || pdfBytes[2] != (byte)'D' || pdfBytes[3] != (byte)'F' || pdfBytes[4] != (byte)'-')
            throw new ArgumentException("Le fichier n'est pas un PDF valide (en-tête %PDF- absent).", nameof(pdfBytes));
    }
}
