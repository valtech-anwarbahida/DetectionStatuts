using DetectionStatuts.Core.Models;

namespace DetectionStatuts.Core.Services.Interfaces;

/// <summary>Comptage de pages et rendu PDF→image (Pdfium via PDFtoImage).</summary>
public interface IPdfProcessingService
{
    int GetPageCount(byte[] pdfBytes);
    RenderedPage RenderPageToPng(byte[] pdfBytes, int pageIndexZeroBased, int dpi);
}
