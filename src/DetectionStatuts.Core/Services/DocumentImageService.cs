using System.Collections.Concurrent;
using System.Drawing;
using System.Security.Cryptography;
using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using PDFtoImage;
using SkiaSharp;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Rendu haute résolution de la dernière page (400 DPI par défaut pour la date) et
/// recadrage des zones détectées à 300 DPI vers cette résolution (facteur d'échelle).
/// La détection du tampon reste à 300 DPI ; seule l'extraction de date bénéficie du 400 DPI.
/// </summary>
public sealed class DocumentImageService : IDocumentImageService
{
    // Cache des régions rendues : même PDF + même rectangle + même DPI => même image.
    // Une relance du document réutilise le rendu haute résolution déjà produit.
    private static readonly ConcurrentDictionary<string, byte[]> RegionCache = new(StringComparer.Ordinal);
    private const int RegionCacheCapacity = 8;

    private readonly IPdfProcessingService _pdf;
    private readonly IImageProcessingService _images;
    private readonly ILogger<DocumentImageService> _logger;

    public DocumentImageService(IPdfProcessingService pdf, IImageProcessingService images, ILogger<DocumentImageService> logger)
    {
        _pdf = pdf; _images = images; _logger = logger;
    }

    public LastPageImage RenderLastPage(byte[] pdfBytes, int dpi)
    {
        var totalPages = _pdf.GetPageCount(pdfBytes);
        var rendered = _pdf.RenderPageToPng(pdfBytes, totalPages - 1, dpi);
        _logger.LogDebug("Dernière page rendue à {Dpi} DPI pour extraction de date ({W}x{H}).", dpi, rendered.Width, rendered.Height);
        return new LastPageImage
        {
            PngBytes = rendered.PngBytes,
            Width = rendered.Width,
            Height = rendered.Height,
            TotalPages = totalPages,
            PageNumber = totalPages,
        };
    }

    public byte[] RenderRegion(byte[] pdfBytes, ImageRect rectInSourceDpiCoords, int sourceDpi, int targetDpi)
    {
        var cacheKey = $"{Convert.ToHexString(SHA256.HashData(pdfBytes))}|" +
                       $"{rectInSourceDpiCoords.X},{rectInSourceDpiCoords.Y},{rectInSourceDpiCoords.Width},{rectInSourceDpiCoords.Height}|{sourceDpi}|{targetDpi}";
        if (RegionCache.TryGetValue(cacheKey, out var cached)) return cached;
        var totalPages = _pdf.GetPageCount(pdfBytes);
        var scale = 72.0 / Math.Max(1, sourceDpi);
        var bounds = new RectangleF(
            rectInSourceDpiCoords.X * (float)scale,
            rectInSourceDpiCoords.Y * (float)scale,
            Math.Max(1f, rectInSourceDpiCoords.Width * (float)scale),
            Math.Max(1f, rectInSourceDpiCoords.Height * (float)scale));
        using var bitmap = Conversion.ToImage(pdfBytes, new Index(totalPages - 1),
            options: new RenderOptions(Dpi: targetDpi, Bounds: bounds, DpiRelativeToBounds: true));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Échec d'encodage PNG de la région haute résolution.");
        _logger.LogDebug("Région tampon rendue à {Dpi} DPI : {W}x{H}.", targetDpi, bitmap.Width, bitmap.Height);
        var png = data.ToArray();
        if (RegionCache.Count < RegionCacheCapacity) RegionCache.TryAdd(cacheKey, png);
        return png;
    }

    public byte[] CropRegion(byte[] pageBytes, ImageRect rect)
        => _images.CropWithMargin(pageBytes, rect, 0);

    public ImageRect ScaleRect(ImageRect rect, double factor)
        => new(
            (int)Math.Round(rect.X * factor),
            (int)Math.Round(rect.Y * factor),
            Math.Max(1, (int)Math.Round(rect.Width * factor)),
            Math.Max(1, (int)Math.Round(rect.Height * factor)));
}
