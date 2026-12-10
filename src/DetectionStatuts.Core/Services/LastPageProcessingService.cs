using DetectionStatuts.Core.Models;
using DetectionStatuts.Core.Options;
using DetectionStatuts.Core.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DetectionStatuts.Core.Services;

/// <summary>
/// Garantit la règle métier fondamentale : التحليل يدور فقط حول الصفحة الأخيرة.
/// - TotalPages lu via IPdfProcessingService
/// - AnalyzedPageNumber = TotalPages
/// - Un seul rendu : l'index (TotalPages - 1), 0-based
/// Aucune autre page n'est jamais rendue ni transmise aux services suivants.
/// </summary>
public sealed class LastPageProcessingService : ILastPageProcessingService
{
    private readonly IPdfProcessingService _pdf;
    private readonly PdfOptions _options;
    private readonly ILogger<LastPageProcessingService> _logger;

    public LastPageProcessingService(IPdfProcessingService pdf, IOptions<PdfOptions> options, ILogger<LastPageProcessingService> logger)
    {
        _pdf = pdf; _options = options.Value; _logger = logger;
    }

    public Task<LastPageImage> ProcessAsync(byte[] pdfBytes, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var totalPages = _pdf.GetPageCount(pdfBytes);
        var lastPageNumber = totalPages;                 // 1-based
        var lastPageIndex = totalPages - 1;               // 0-based, SEULE page rendue
        var rendered = _pdf.RenderPageToPng(pdfBytes, lastPageIndex, _options.Dpi);
        _logger.LogInformation("Dernière page {Page}/{Total} rendue ({W}x{H} px, {Dpi} DPI).",
            lastPageNumber, totalPages, rendered.Width, rendered.Height, _options.Dpi);
        return Task.FromResult(new LastPageImage
        {
            PngBytes = rendered.PngBytes,
            Width = rendered.Width,
            Height = rendered.Height,
            TotalPages = totalPages,
            PageNumber = lastPageNumber,
        });
    }
}
